using System.Numerics;
using FractalExplorerWPF.Models;

namespace FractalExplorerWPF.Core.Graphs;

/// <summary>Navigation probe for rasterized graphs; no GPU readback or BVH construction.</summary>
internal static class GraphPicking
{
    public static double Distance(ForceGraphSettings s,Vector3 origin,Vector3 ray,double fieldOfView,int height,CancellationToken token)
    {
        float best=float.PositiveInfinity;
        var scales=GraphAnalysis.SizeScales(s,KnownGraphs.Get(s),token);
        for(int i=0;i<s.Particles.Length;i++)
        {
            if((i&255)==0) token.ThrowIfCancellationRequested();
            best=Math.Min(best,Sphere(origin,ray,s.Particles[i].Position,(float)s.VertexRadius*(s.Selected==i ? 1.3f : 1)*(scales is null ? 1 : scales[i])));
        }
        if(s.EdgeOpacity>0) foreach(var e in KnownGraphs.Get(s).Edges)
        {
            Vector3 a=s.Particles[e.A].Position,b=s.Particles[e.B].Position;
            float depth=Math.Max(.001f,Vector3.Dot((a+b)*.5f-origin,ray));
            float radius=(float)(depth*Math.Tan(fieldOfView*Math.PI/360)*s.LineWidth/Math.Max(height,1));
            best=Math.Min(best,Capsule(origin,ray,a,b,radius));
        }
        return float.IsFinite(best) ? best : double.NaN;
    }
    private static float Sphere(Vector3 origin,Vector3 ray,Vector3 center,float radius)
    {
        Vector3 offset=origin-center; float projection=Vector3.Dot(offset,ray);
        float discriminant=radius*radius-(offset-ray*projection).LengthSquared();
        if(discriminant<0) return float.PositiveInfinity;
        float root=MathF.Sqrt(discriminant),near=-projection-root,far=-projection+root;
        return near>0 ? near : far>0 ? far : float.PositiveInfinity;
    }
    private static float Capsule(Vector3 origin,Vector3 ray,Vector3 a,Vector3 b,float radius)
    {
        float best=Math.Min(Sphere(origin,ray,a,radius),Sphere(origin,ray,b,radius));
        Vector3 axis=b-a,offset=origin-a;
        float length=axis.LengthSquared(),direction=Vector3.Dot(axis,ray),along=Vector3.Dot(axis,offset);
        float aa=length-direction*direction,bb=length*Vector3.Dot(offset,ray)-along*direction;
        float cc=length*(offset.LengthSquared()-radius*radius)-along*along,disc=bb*bb-aa*cc;
        if(aa>1e-12 && disc>=0)
        {
            float t=(-bb-MathF.Sqrt(disc))/aa,y=along+t*direction;
            if(t>0 && y>=0 && y<=length) best=Math.Min(best,t);
        }
        return best;
    }
}
