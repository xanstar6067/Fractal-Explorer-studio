using System.Numerics;
using FractalExplorerWPF.Models;

namespace FractalExplorerWPF.Core.Graphs;

/// <summary>Fixed-step damped spring simulation. No WPF or renderer dependency.</summary>
public static class ForceGraphSimulation
{
    internal const int StepsPerSecond = 120;
    public const float TimeStep = 1f / StepsPerSecond;
    public static ForceGraphSettings Initialize(ForceGraphSettings settings)
    {
        var graph = KnownGraphs.Get(settings); int count = graph.Count;
        if (settings.InitialLayout != GraphInitialLayout.Random)
            return settings with { Particles=GraphLayouts.Create(settings,graph), Step=0, Checkpoint=[], CheckpointStep=0 };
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
        // Спектральное и круговое расположение показываются как есть: подготовительная укладка их бы стёрла.
        return settings.Particles.Length > 0 ? settings : KnownGraphs.Get(settings).Count>256 || settings.InitialLayout!=GraphInitialLayout.Random ? Initialize(settings) : Advance(Initialize(settings), 360, token);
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
        // ForceAtlas2: масса вершины deg+1, отталкивание ~ (deg_i+1)(deg_j+1)/d, притяжение ~ d, постоянная гравитация к центру.
        bool atlas = s.Algorithm==GraphLayoutAlgorithm.ForceAtlas2;
        float[]? mass = atlas ? graph.Neighbors.Select(n=>n.Length+1f).ToArray() : null;
        float centering = atlas ? 0 : (float)s.Centering;
        // Силы ForceAtlas2 нормированы на размер сети: Repulsion = 1 даёт масштаб рёбер около 4·L, гравитация — доля силы,
        // удерживающей облако радиуса ≈ L·√n (плоскость) или L·∛n (пространство). Так масштаб не зависит от числа вершин.
        float repulsion = (float)s.Repulsion, gravity = (float)s.Centering;
        if (atlas)
        {
            double totalMass = mass!.Sum(), length = s.Length;
            repulsion = (float)(s.Repulsion*4*length*length/totalMass);
            double radius = length*1.2*(s.Flat ? Math.Sqrt(particles.Length) : Math.Cbrt(particles.Length)*1.5);
            gravity = (float)(s.Centering*(double)repulsion*totalMass/Math.Max(radius,.1));
        }
        for (int step=0; step<steps; step++)
        {
            token.ThrowIfCancellationRequested(); Array.Clear(forces);
            bool approximate=s.Solver==GraphForceSolver.BarnesHut || s.Solver==GraphForceSolver.Auto && particles.Length>256;
            if(approximate && s.Repulsion>0)
            {
                var tree=new GraphRepulsion(particles,token,mass,atlas);
                if(particles.Length>=2048 && Environment.ProcessorCount>2)
                    Parallel.For(0,particles.Length,new ParallelOptions { CancellationToken=token,MaxDegreeOfParallelism=Math.Min(4,Math.Max(1,(Environment.ProcessorCount-1)/2)) },
                        i=>forces[i]=tree.Force(i,repulsion,(float)s.Theta));
                else for(int i=0;i<particles.Length;i++)
                {
                    if((i&127)==0) token.ThrowIfCancellationRequested();
                    forces[i]=tree.Force(i,repulsion,(float)s.Theta);
                }
            }
            else if(atlas && s.Repulsion>0) for (int i=0; i<particles.Length; i++)
            {
                if((i&31)==0) token.ThrowIfCancellationRequested();
                for (int j=i+1; j<particles.Length; j++)
                {
                    // Сила на i несёт массу j и делится на массу i, поэтому ускорение i не содержит его собственной массы.
                    Vector3 direction = GraphRepulsion.Pair(particles[i].Position,particles[j].Position,i,j,1,true);
                    forces[i] += direction * (repulsion * mass![j]);
                    forces[j] -= direction * (repulsion * mass[i]);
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
                if (atlas)
                {
                    // Линейное притяжение A·d или логарифмическое A·ln(1+d); ускорение — делением на массу, при «рассредоточении хабов» — ещё раз.
                    Vector3 direction = delta / Math.Max(length,1e-6f);
                    Vector3 pull = direction * ((float)s.Attraction * (s.LinLog ? MathF.Log(1+length) : length));
                    float a = mass![e.A], b = mass[e.B];
                    forces[e.A] += pull / (s.DissuadeHubs ? a*a : a); forces[e.B] -= pull / (s.DissuadeHubs ? b*b : b);
                    continue;
                }
                Vector3 force = delta * ((float)s.Attraction * (length-(float)s.Length) / Math.Max(length,1e-6f));
                forces[e.A] += force; forces[e.B] -= force;
            }
            for (int i=0; i<particles.Length; i++)
            {
                var p = particles[i]; if (p.Pinned) continue;
                // Гравитация ForceAtlas2 — постоянная по модулю сила к центру; её ускорение (сила / масса) равно kg.
                if (atlas) forces[i] -= p.Position/Math.Max(p.Position.Length(),.1f)*gravity;
                Vector3 v = (p.Velocity + (forces[i]-p.Position*centering)*TimeStep)*damping;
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
