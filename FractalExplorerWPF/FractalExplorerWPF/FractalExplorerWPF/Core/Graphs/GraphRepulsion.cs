using System.Numerics;
using FractalExplorerWPF.Models;

namespace FractalExplorerWPF.Core.Graphs;

/// <summary>Deterministic octree with bounded-depth leaf buckets; never approximates a cell containing the target.</summary>
internal sealed class GraphRepulsion
{
    private struct Cell { public Vector3 Center, Mass; public float Half, Weight; public int Start,Count; public bool Leaf; }
    private readonly GraphParticle[] _points;
    private readonly int[] _order,_scratch;
    private readonly List<Cell> _cells=[];
    private readonly List<int> _children=[];
    private readonly Cell[] _packedCells;
    private readonly int[] _packedChildren;
    private readonly CancellationToken _token;
    private readonly float[]? _weights;
    private readonly bool _inverseDistance;
    private long _interactions;
    internal long Interactions => Interlocked.Read(ref _interactions);
    /// <summary>Без весов и с обратным квадратом — прежняя модель пружин. С весами источников и 1/d — ForceAtlas2.</summary>
    internal GraphRepulsion(GraphParticle[] points,CancellationToken token,float[]? weights=null,bool inverseDistance=false)
    {
        _points=points; _token=token; _weights=weights; _inverseDistance=inverseDistance; _order=Enumerable.Range(0,points.Length).ToArray(); _scratch=new int[points.Length];
        Vector3 lo=new(float.MaxValue),hi=new(float.MinValue);
        foreach(var p in points) { lo=Vector3.Min(lo,p.Position); hi=Vector3.Max(hi,p.Position); }
        Vector3 extent=hi-lo;
        Build(0,points.Length,(lo+hi)*.5f,Math.Max(.0001f,Math.Max(extent.X,Math.Max(extent.Y,extent.Z))*.50001f),0);
        _packedCells=_cells.ToArray(); _packedChildren=_children.ToArray();
    }
    private int Build(int start,int count,Vector3 center,float half,int depth)
    {
        _token.ThrowIfCancellationRequested();
        Vector3 mass=Vector3.Zero; float weight=count;
        if(_weights is null) for(int i=start;i<start+count;i++) mass+=_points[_order[i]].Position;
        else
        {
            weight=0;
            for(int i=start;i<start+count;i++) { float w=_weights[_order[i]]; mass+=_points[_order[i]].Position*w; weight+=w; }
        }
        int id=_cells.Count; bool leaf=count<=8 || depth>=24 || half<1e-7f;
        _cells.Add(new() { Center=center,Half=half,Mass=_weights is null ? mass/count : mass/weight,Weight=weight,Start=start,Count=count,Leaf=leaf });
        for(int i=0;i<8;i++) _children.Add(-1);
        if(leaf) return id;
        Span<int> counts=stackalloc int[8],offsets=stackalloc int[8],write=stackalloc int[8];
        counts.Clear();
        for(int i=start;i<start+count;i++) counts[Octant(_points[_order[i]].Position,center)]++;
        int offset=start; for(int i=0;i<8;i++) { offsets[i]=write[i]=offset; offset+=counts[i]; }
        for(int i=start;i<start+count;i++) { int vertex=_order[i]; _scratch[write[Octant(_points[vertex].Position,center)]++]=vertex; }
        Array.Copy(_scratch,start,_order,start,count);
        for(int i=0;i<8;i++) if(counts[i]>0)
        {
            Vector3 shift=new((i&1)==0 ? -1 : 1,(i&2)==0 ? -1 : 1,(i&4)==0 ? -1 : 1);
            int child=Build(offsets[i],counts[i],center+shift*(half*.5f),half*.5f,depth+1);
            _children[id*8+i]=child;
        }
        return id;
    }
    private static int Octant(Vector3 p,Vector3 center)=>(p.X>=center.X ? 1 : 0)|(p.Y>=center.Y ? 2 : 0)|(p.Z>=center.Z ? 4 : 0);
    internal Vector3 Force(int vertex,float strength,float theta)
    {
        Vector3 position=_points[vertex].Position,total=Vector3.Zero;
        int interactions=0;
        Span<int> stack=stackalloc int[192]; int used=1; stack[0]=0;
        while(used>0)
        {
            int id=stack[--used]; ref readonly var cell=ref _packedCells[id];
            Vector3 delta=position-cell.Mass,relative=Vector3.Abs(position-cell.Center);
            bool contains=relative.X<=cell.Half && relative.Y<=cell.Half && relative.Z<=cell.Half;
            float d2=delta.LengthSquared();
            if(cell.Count>1 && !contains && cell.Half*cell.Half*4<theta*theta*d2)
            {
                float softened=Math.Max(d2,.0025f);
                total+=delta*(strength*cell.Weight/(MathF.Sqrt(d2)*(_inverseDistance ? MathF.Sqrt(softened) : softened))); interactions++;
            }
            else if(cell.Leaf)
            {
                for(int i=cell.Start;i<cell.Start+cell.Count;i++)
                { int other=_order[i]; if(other!=vertex) { total+=Pair(position,_points[other].Position,vertex,other,_weights is null ? strength : strength*_weights[other],_inverseDistance); interactions++; } }
            }
            else
            {
                // The DFS frontier has at most 1 + 7*24 cells.
                for(int child=7;child>=0;child--) { int next=_packedChildren[id*8+child]; if(next>=0) stack[used++]=next; }
            }
        }
        Interlocked.Add(ref _interactions,interactions);
        return total;
    }
    internal static Vector3 Pair(Vector3 a,Vector3 b,int i,int j,float strength,bool inverseDistance=false)
    {
        Vector3 delta=a-b;
        if(delta.LengthSquared()<1e-12f) delta=new Vector3(.0001f,(Math.Min(i,j)%2==0 ? 1 : -1)*.0001f,0)*(i<j ? 1 : -1);
        float d2=delta.LengthSquared();
        return Vector3.Normalize(delta)*(strength/(inverseDistance ? MathF.Sqrt(Math.Max(d2,.0025f)) : Math.Max(d2,.0025f)));
    }
}
