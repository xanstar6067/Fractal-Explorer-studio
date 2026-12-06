using System.Numerics;
using FractalExplorerWPF.Core.Graphs;
using FractalExplorerWPF.Models;

namespace FractalExplorerWPF.Core.Rendering3D;

/// <summary>Sphere vertices and capsule edges in the shared L-system shader format.</summary>
internal sealed record ForceGraphGeometry(Vector4[] Nodes, Vector4[] Capsules)
{
    public static ForceGraphGeometry Build(ForceGraphSettings s, CancellationToken token)
    {
        KnownGraph graph = KnownGraphs.Get(s);
        int[] distances=graph.Distances(s.Selected), path=graph.ShortestPath(s.Selected,s.PathTarget);
        var pathVertices=path.ToHashSet();
        var pathEdges=new HashSet<GraphEdge>();
        for(int i=1;i<path.Length;i++) pathEdges.Add(new(Math.Min(path[i-1],path[i]),Math.Max(path[i-1],path[i])));
        const int pinSegments=16;
        const int barbs=3;
        int arrows=Enumerable.Range(0,graph.Edges.Length).Sum(i=>(graph.Direction(i)&1)+(graph.Direction(i)>>1&1));
        var capsules=new Vector4[(graph.Count+graph.Edges.Length+s.Particles.Count(p=>p.Pinned)*pinSegments+arrows*barbs)*3];
        int maxDegree=graph.Neighbors.Max(n=>n.Length);
        int maxGroup=graph.Groups.Length==0 ? 1 : Math.Max(1,graph.Groups.Max());
        var procedure=GraphProcedures.View(s,graph,token); var marks=GraphMarking.Mask(s);
        var channel=procedure?.Channel ?? GraphAnalysis.ColorChannel(s,graph,token); var scales=GraphAnalysis.SizeScales(s,graph,token);
        float Degree(int i)=>channel is null ? graph.Neighbors[i].Length/(float)Math.Max(maxDegree,1) : channel[i];
        float Group(int i)=>graph.Groups.Length==0 ? 0 : graph.Groups[i]/(float)maxGroup;
        float Id(int i)=>i/(float)Math.Max(graph.Count-1,1);
        float Emphasis(int i)=>procedure is not null ? procedure.VertexEmphasis[i] : GraphMarking.Vertex(s,marks,i,s.Selected<0 ? 1 : i==s.Selected || pathVertices.Contains(i) ? 1.5f : distances[i]>=0 && distances[i]<=s.Neighborhood ? 1 : .16f);
float EdgeEmphasis(int i)
        {
            var e=graph.Edges[i];
            return procedure is not null ? procedure.EdgeEmphasis[i] : GraphMarking.Edge(s,marks,e,s.Selected<0 ? 1 : pathEdges.Contains(e) ? 1.5f :
                distances[e.A]>=0 && distances[e.B]>=0 && Math.Max(distances[e.A],distances[e.B])<=s.Neighborhood ? 1 : .16f);
        }
                void Set(int i, Vector3 a, Vector3 b, float radius, float degree, float id, float emphasis,float group=0)
        { capsules[i*3]=new(a,radius); capsules[i*3+1]=new(b,0); capsules[i*3+2]=new(degree,id,group,emphasis); }
        for(int i=0;i<graph.Count;i++)
            Set(i,s.Particles[i].Position,s.Particles[i].Position,ForceGraphVisualData.Radius(s,i,scales),Degree(i),Id(i),Emphasis(i),Group(i));
        for(int i=0;i<graph.Edges.Length;i++)
        {
            var e=graph.Edges[i]; float highlight=EdgeEmphasis(i);
            Set(graph.Count+i,s.Particles[e.A].Position,s.Particles[e.B].Position,(float)s.EdgeRadius*GraphEdgeStyle.WidthScale(graph,i),
                (Degree(e.A)+Degree(e.B))*.5f,(Id(e.A)+Id(e.B))*.5f,highlight,(Group(e.A)+Group(e.B))*.5f);
        }
        int marker=graph.Count+graph.Edges.Length;
        for(int i=0;i<graph.Count;i++) if(s.Particles[i].Pinned)
        {
            Vector3 center=s.Particles[i].Position;
            for(int j=0;j<pinSegments;j++)
            {
                float a=j*MathF.Tau/pinSegments,b=(j+1)*MathF.Tau/pinSegments;
                Vector3 start=center+new Vector3(MathF.Cos(a),MathF.Sin(a),0)*ForceGraphVisualData.Radius(s,i,scales)*1.6f;
                Vector3 end=center+new Vector3(MathF.Cos(b),MathF.Sin(b),0)*ForceGraphVisualData.Radius(s,i,scales)*1.6f;
                Set(marker++,start,end,(float)s.EdgeRadius*.65f,Degree(i),Id(i),Math.Max(.6f,Emphasis(i)),Group(i));
            }
        }
        // Стрелки: три тонких «усика» от острия к кольцу позади него. Острие стоит на поверхности вершины-приёмника.
        for(int i=0;i<graph.Edges.Length;i++) if(graph.Direction(i)!=0)
        {
            var e=graph.Edges[i];
            for(int end=0;end<2;end++) if((graph.Direction(i)>>end&1)!=0)
            {
                int head=end==0 ? e.B : e.A, tail=end==0 ? e.A : e.B;
                Vector3 direction=s.Particles[head].Position-s.Particles[tail].Position;
                if(direction.LengthSquared()<1e-12f) { marker+=barbs; continue; }
                direction=Vector3.Normalize(direction);
                float nodeRadius=ForceGraphVisualData.Radius(s,head,scales),length=Math.Max(nodeRadius*1.7f,(float)s.EdgeRadius*8),spread=length*.38f;
                Vector3 tip=s.Particles[head].Position-direction*(nodeRadius*1.05f),center=tip-direction*length;
                Vector3 reference=MathF.Abs(direction.Y)<.9f ? Vector3.UnitY : Vector3.UnitX;
                Vector3 u=Vector3.Normalize(Vector3.Cross(direction,reference)),v=Vector3.Cross(direction,u);
                for(int j=0;j<barbs;j++)
                {
                    float angle=j*MathF.Tau/barbs;
                    Vector3 rim=center+(u*MathF.Cos(angle)+v*MathF.Sin(angle))*spread;
                    Set(marker++,tip,rim,(float)s.EdgeRadius*1.3f*GraphEdgeStyle.WidthScale(graph,i),
                        (Degree(e.A)+Degree(e.B))*.5f,(Id(e.A)+Id(e.B))*.5f,Math.Max(.5f,EdgeEmphasis(i)),(Group(e.A)+Group(e.B))*.5f);
                }
            }
        }
        int[] indices=Enumerable.Range(0,capsules.Length/3).ToArray();
        var nodes=new List<Vector4>();
        BuildNode(0,indices.Length);
        return new(nodes.ToArray(),capsules);
        void BuildNode(int start,int count)
        {
            token.ThrowIfCancellationRequested();
            Vector3 lo=new(float.MaxValue),hi=new(float.MinValue);
            for(int j=start;j<start+count;j++)
            {
                int id=indices[j]*3; var a=capsules[id]; var b=capsules[id+1];
                Vector3 p=new(a.X,a.Y,a.Z),q=new(b.X,b.Y,b.Z),r=new(a.W);
                lo=Vector3.Min(lo,Vector3.Min(p,q)-r); hi=Vector3.Max(hi,Vector3.Max(p,q)+r);
            }
            int node=nodes.Count; nodes.Add(default); nodes.Add(new(hi,count==1 ? indices[start] : -1));
            if(count>1)
            {
                Vector3 size=hi-lo; int axis=size.X>=size.Y && size.X>=size.Z ? 0 : size.Y>=size.Z ? 1 : 2;
                Array.Sort(indices,start,count,Comparer<int>.Create((a,b)=>
                    (capsules[a*3][axis]+capsules[a*3+1][axis]).CompareTo(capsules[b*3][axis]+capsules[b*3+1][axis])));
                int half=count/2; BuildNode(start,half); BuildNode(start+half,count-half);
            }
            nodes[node]=new(lo,nodes.Count/2);
        }
    }
}
