using System.Numerics;
using FractalExplorerWPF.Models;

namespace FractalExplorerWPF.Core.Graphs;

/// <summary>Fixed-step damped spring simulation. No WPF or renderer dependency.</summary>
public static class ForceGraphSimulation
{
    public const float TimeStep = 1f / 120;
    public static ForceGraphSettings Initialize(ForceGraphSettings settings)
    {
        int count = KnownGraphs.Get(settings).Count;
        var random = new Random(settings.Seed);
        var particles = new GraphParticle[count];
        float spread=count<=64 ? 1 : MathF.Pow(count/64f,1f/3);
        for (int i=0; i<count; i++) particles[i] = GraphParticle.At(new Vector3(
            (float)(random.NextDouble()*2-1), (float)(random.NextDouble()*2-1), settings.Flat ? 0 : (float)(random.NextDouble()*2-1))*spread);
        if(settings.Graph==KnownGraphKind.Communities)
        {
            Vector3[] centers=settings.Flat ? [new(-1,-1,0),new(1,-1,0),new(-1,1,0),new(1,1,0)] :
                [new(1,1,1),new(1,-1,-1),new(-1,1,-1),new(-1,-1,1)];
            for(int i=0;i<count;i++) particles[i]=GraphParticle.At(particles[i].Position*.4f+centers[i%4]*spread*1.5f);
        }
        return settings with { Particles=particles, Step=0, Checkpoint=[], CheckpointStep=0 };
    }
    public static ForceGraphSettings Ready(ForceGraphSettings settings, CancellationToken token = default)
    {
        settings.Validate();
        return settings.Particles.Length > 0 ? settings : KnownGraphs.Get(settings).Count>256 ? Initialize(settings) : Advance(Initialize(settings), 360, token);
    }
    public static ForceGraphSettings Advance(ForceGraphSettings settings, int steps, CancellationToken token = default)
    {
        settings.Validate();
        if (steps < 0 || steps > 10000) throw new ArgumentOutOfRangeException(nameof(steps));
        var s = settings.Particles.Length == 0 ? Initialize(settings) : settings;
        KnownGraph graph = KnownGraphs.Get(s);
        GraphParticle[] particles = [.. s.Particles];
        var forces = new Vector3[particles.Length];
        float damping = MathF.Exp(-(float)s.Damping * TimeStep);
        for (int step=0; step<steps; step++)
        {
            token.ThrowIfCancellationRequested(); Array.Clear(forces);
            bool approximate=s.Solver==GraphForceSolver.BarnesHut || s.Solver==GraphForceSolver.Auto && particles.Length>256;
            if(approximate && s.Repulsion>0)
            {
                var tree=new GraphRepulsion(particles,token);
                if(particles.Length>=2048 && Environment.ProcessorCount>2)
                    Parallel.For(0,particles.Length,new ParallelOptions { CancellationToken=token,MaxDegreeOfParallelism=Math.Min(4,Math.Max(1,(Environment.ProcessorCount-1)/2)) },
                        i=>forces[i]=tree.Force(i,(float)s.Repulsion,(float)s.Theta));
                else for(int i=0;i<particles.Length;i++)
                {
                    if((i&127)==0) token.ThrowIfCancellationRequested();
                    forces[i]=tree.Force(i,(float)s.Repulsion,(float)s.Theta);
                }
            }
            else if(s.Repulsion>0) for (int i=0; i<particles.Length; i++)
            {
                if((i&31)==0) token.ThrowIfCancellationRequested();
                for (int j=i+1; j<particles.Length; j++)
                {
                Vector3 delta = particles[i].Position - particles[j].Position;
                // Deterministic separation of coincident particles, including flat mode.
                if (delta.LengthSquared() < 1e-12f) delta = new(.0001f, (i%2==0 ? 1 : -1)*.0001f, 0);
                float d2 = Math.Max(delta.LengthSquared(), .0025f);
                Vector3 force = Vector3.Normalize(delta) * ((float)s.Repulsion / d2);
                forces[i] += force; forces[j] -= force;
                }
            }
            foreach (var e in graph.Edges)
            {
                Vector3 delta = particles[e.B].Position - particles[e.A].Position;
                float length = delta.Length();
                Vector3 force = delta * ((float)s.Attraction * (length-(float)s.Length) / Math.Max(length,1e-6f));
                forces[e.A] += force; forces[e.B] -= force;
            }
            for (int i=0; i<particles.Length; i++)
            {
                var p = particles[i]; if (p.Pinned) continue;
                Vector3 v = (p.Velocity + (forces[i]-p.Position*(float)s.Centering)*TimeStep)*damping;
                float speed = v.Length(); if (speed>4) v *= 4/speed;
                Vector3 position = p.Position+v*TimeStep;
                if (s.Flat) { position.Z=0; v.Z=0; }
                if (!float.IsFinite(position.LengthSquared()) || position.Length()>900)
                    throw new InvalidOperationException("Укладка вышла за рабочую область. Усильте притяжение к центру или вернитесь к контрольной точке.");
                particles[i]=GraphParticle.At(position,v);
            }
        }
        return s with { Particles=particles, Step=checked(s.Step+steps) };
    }
    public static double MaximumSpeed(ForceGraphSettings s) => s.Particles.Length==0 ? 0 : s.Particles.Max(p=>p.Velocity.Length());
    public static ForceGraphSettings Project(ForceGraphSettings s) => s with {
        Flat=true, Particles=s.Particles.Select(Flatten).ToArray(), Checkpoint=s.Checkpoint.Select(Flatten).ToArray() };
    private static GraphParticle Flatten(GraphParticle p) => p with { Z=0, VZ=0 };
}
