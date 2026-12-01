using System.Numerics;
using FractalExplorerWPF.Core.Graphs;
using FractalExplorerWPF.Models;

namespace FractalExplorerWPF.Core.Rendering3D;

/// <summary>Camera-independent cubic routes. Linear work/storage; never compares all edge pairs.</summary>
internal static class ForceGraphRouting
{
    public static Vector4[] Build(ForceGraphSettings s, CancellationToken token)
    {
        var graph=KnownGraphs.Get(s);
        var result=new Vector4[graph.Edges.Length*2];
        var tangents=new Vector3[graph.Count];
        Vector3 lo=new(float.MaxValue), hi=new(float.MinValue);
        foreach(var p in s.Particles) { lo=Vector3.Min(lo,p.Position); hi=Vector3.Max(hi,p.Position); }
        float cell=Math.Max((hi-lo).Length()/8,.001f);
        if(s.EdgeRouting==GraphEdgeRouting.HubBundles)
            for(int i=0;i<graph.Count;i++)
            {
                if((i&255)==0) token.ThrowIfCancellationRequested();
                var p=s.Particles[i].Position; Vector3 sum=default; float length=0;
                foreach(int j in graph.Neighbors[i]) { var d=s.Particles[j].Position-p; sum+=d; length+=d.Length(); }
                // A shared exit direction creates a fan at a hub, while its endpoints remain exact.
                if(sum.LengthSquared()>1e-12f)
                    tangents[i]=Vector3.Normalize(sum)*(length/Math.Max(1,graph.Neighbors[i].Length))*.45f;
            }
        var bins=new Dictionary<RouteBin,(Vector3 First,Vector3 Last,int Count)>();
        var keys=s.EdgeRouting==GraphEdgeRouting.SpatialBundles ? new RouteBin[graph.Edges.Length] : [];
        var reversed=new bool[keys.Length];
        for(int i=0;i<graph.Edges.Length;i++)
        {
            if((i&511)==0) token.ThrowIfCancellationRequested();
            var e=graph.Edges[i]; var a=s.Particles[e.A].Position; var b=s.Particles[e.B].Position;
            var d=b-a; float length=d.Length();
            // A stable world-space bow, also exactly planar in 2D; no camera-dependent rerouting.
            Vector3 axis=s.Flat ? Vector3.UnitZ : Math.Abs(d.Y)<length*.85f ? Vector3.UnitY : Vector3.UnitX;
            Vector3 normal=Vector3.Cross(d,axis);
            if(normal.LengthSquared()>1e-12f) normal=Vector3.Normalize(normal);
            var bow=normal*(length*.24f*(float)s.CurveStrength);
            Vector3 first=a+d/3, last=b-d/3;
            if(s.EdgeRouting!=GraphEdgeRouting.Straight) { first+=bow; last+=bow; }
            if(s.EdgeRouting==GraphEdgeRouting.HubBundles)
            {
                float strength=(float)s.BundleStrength;
                first=Vector3.Lerp(first,a+tangents[e.A]+bow*.35f,strength);
                last=Vector3.Lerp(last,b+tangents[e.B]+bow*.35f,strength);
            }
            result[i*2]=new(first,0); result[i*2+1]=new(last,0);
            if(keys.Length==0) continue;
            // Orient each edge by its dominant direction, so reversed endpoints share a bin.
            Vector3 abs=Vector3.Abs(d);
            float dominant=abs.X>=abs.Y && abs.X>=abs.Z ? d.X : abs.Y>=abs.Z ? d.Y : d.Z;
            bool reverse=dominant<0; reversed[i]=reverse;
            Vector3 direction=length>1e-8f ? d/length*(reverse ? -1 : 1) : Vector3.Zero;
            Vector3 midpoint=((a+b)*.5f-lo)/cell;
            var key=new RouteBin((int)MathF.Floor(midpoint.X),(int)MathF.Floor(midpoint.Y),(int)MathF.Floor(midpoint.Z),
                (int)MathF.Round(direction.X*3),(int)MathF.Round(direction.Y*3),(int)MathF.Round(direction.Z*3),
                (int)MathF.Floor(MathF.Log2(Math.Max(length/cell,.001f))));
            keys[i]=key; bins.TryGetValue(key,out var bin);
            bins[key]=(bin.First+(reverse ? last : first),bin.Last+(reverse ? first : last),bin.Count+1);
        }
        for(int i=0;i<keys.Length;i++)
        {
            if((i&511)==0) token.ThrowIfCancellationRequested();
            var bin=bins[keys[i]]; if(bin.Count<2) continue;
            Vector3 first=(reversed[i] ? bin.Last : bin.First)/bin.Count, last=(reversed[i] ? bin.First : bin.Last)/bin.Count;
            // Retain a little separation even at full strength, so overlapping strands stay legible.
            result[i*2]=new(Vector3.Lerp(ToPoint(result[i*2]),first,(float)s.BundleStrength*.9f),0);
            result[i*2+1]=new(Vector3.Lerp(ToPoint(result[i*2+1]),last,(float)s.BundleStrength*.9f),0);
        }
        return result;
    }
    internal static Vector3 ToPoint(Vector4 p) => new(p.X,p.Y,p.Z);
    internal static Vector3 Evaluate(Vector3 a,Vector3 first,Vector3 last,Vector3 b,float t)
    { float u=1-t; return u*u*u*a+3*u*u*t*first+3*u*t*t*last+t*t*t*b; }
    private readonly record struct RouteBin(int X,int Y,int Z,int DX,int DY,int DZ,int Length);
}
