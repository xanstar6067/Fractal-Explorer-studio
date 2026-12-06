using System.Numerics;
using FractalExplorerWPF.Core.Graphs;
using FractalExplorerWPF.Models;

namespace FractalExplorerWPF.Core.Rendering3D;

internal sealed record ForceGraphVisualData(Vector4[] Vertices,Vector4[] Edges,bool HasArrows=false)
{
    public static ForceGraphVisualData Build(ForceGraphSettings s,CancellationToken token)
    {
        var graph=KnownGraphs.Get(s); int[] distance=graph.Distances(s.Selected),path=graph.ShortestPath(s.Selected,s.PathTarget);
        var pathVertices=path.ToHashSet(); var pathEdges=new HashSet<GraphEdge>();
        for(int i=1;i<path.Length;i++) pathEdges.Add(new(Math.Min(path[i-1],path[i]),Math.Max(path[i-1],path[i])));
        int maxDegree=graph.Neighbors.Max(n=>n.Length),maxGroup=graph.Groups.Length==0 ? 1 : Math.Max(1,graph.Groups.Max());
        var procedure=GraphProcedures.View(s,graph,token); var marks=GraphMarking.Mask(s);
        var channel=procedure?.Channel ?? GraphAnalysis.ColorChannel(s,graph,token); var scales=GraphAnalysis.SizeScales(s,graph,token);
        var vertices=new Vector4[graph.Count*2];
        for(int i=0;i<graph.Count;i++)
        {
            if((i&255)==0) token.ThrowIfCancellationRequested();
            float emphasis=procedure is not null ? procedure.VertexEmphasis[i] : s.Selected<0 ? 1 : i==s.Selected || pathVertices.Contains(i) ? 1.5f : distance[i]>=0 && distance[i]<=s.Neighborhood ? 1 : .16f;
            if(procedure is null) emphasis=GraphMarking.Vertex(s,marks,i,emphasis);
            vertices[i*2]=new(s.Particles[i].Position,Radius(s,i,scales));
            vertices[i*2+1]=new(channel is null ? graph.Neighbors[i].Length/(float)Math.Max(1,maxDegree) : channel[i],i/(float)Math.Max(1,graph.Count-1),
                graph.Groups.Length==0 ? 0 : graph.Groups[i]/(float)maxGroup,s.Particles[i].Pinned ? -emphasis : emphasis);
        }
        var edges=new Vector4[graph.Edges.Length];
        for(int i=0;i<edges.Length;i++)
        {
            if((i&511)==0) token.ThrowIfCancellationRequested();
            var e=graph.Edges[i];
            float emphasis=procedure is not null ? procedure.EdgeEmphasis[i] : s.Selected<0 ? 1 : pathEdges.Contains(e) ? 1.5f : distance[e.A]>=0 && distance[e.B]>=0 && Math.Max(distance[e.A],distance[e.B])<=s.Neighborhood ? 1 : .16f;
            if(procedure is null) emphasis=GraphMarking.Edge(s,marks,e,emphasis);
            edges[i]=new(e.A,e.B,emphasis,GraphEdgeStyle.Pack(graph,i));
        }
        return new(vertices,edges,GraphEdgeStyle.HasArrows(graph));
    }
    /// <summary>Радиус вершины: общий радиус × множитель показателя × увеличение выбранной.</summary>
    public static float Radius(ForceGraphSettings s,int i,float[]? scales)=>(float)s.VertexRadius*(i==s.Selected ? 1.3f : 1)*(scales is null ? 1 : scales[i]);
}
