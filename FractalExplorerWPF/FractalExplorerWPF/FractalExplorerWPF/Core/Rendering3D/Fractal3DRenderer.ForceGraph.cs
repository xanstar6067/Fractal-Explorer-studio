using System.Numerics;
using System.Runtime.InteropServices;
using FractalExplorerWPF.Models;
using FractalExplorerWPF.Core.Graphs;
using Vortice.Direct3D11;

namespace FractalExplorerWPF.Core.Rendering3D;

public sealed partial class Fractal3DRenderer
{
    private ForceGraphSettings? _forceGraphKey;
    private ID3D11Buffer? _graphNodes, _graphCapsules;
    private ID3D11ShaderResourceView? _graphNodesView, _graphCapsulesView;
    private int _graphNodeSize, _graphCapsuleSize;
    private void EnsureForceGraph(Fractal3DState state,CancellationToken token)
    {
        if(state.Kind!=Fractal3DKind.ForceGraph) return;
        var s=state.ForceGraph;
        if(!SameGraphGeometry(s,_forceGraphKey))
        {
            s=ForceGraphSimulation.Ready(s,token);
            var geometry=ForceGraphGeometry.Build(s,token);
            token.ThrowIfCancellationRequested();
            Upload(ref _graphNodes,ref _graphNodesView,ref _graphNodeSize,geometry.Nodes);
            Upload(ref _graphCapsules,ref _graphCapsulesView,ref _graphCapsuleSize,geometry.Capsules);
            _forceGraphKey=state.ForceGraph.DeepClone();
        }
        _context!.PSSetShaderResource(2,_graphNodesView!);
        _context.PSSetShaderResource(3,_graphCapsulesView!);
    }
    private static bool SameGraphGeometry(ForceGraphSettings a,ForceGraphSettings? b) => b is not null &&
        a with { CustomGraph=b.CustomGraph, Particles=b.Particles, Checkpoint=b.Checkpoint, CheckpointStep=b.CheckpointStep, GlowTime=b.GlowTime, AnimateGlow=b.AnimateGlow } == b &&
        SameGraphDocument(a.CustomGraph,b.CustomGraph) && a.Particles.SequenceEqual(b.Particles);
    private static bool SameGraphDocument(CustomGraphDocument? a,CustomGraphDocument? b) => ReferenceEquals(a,b) ||
        a is not null && b is not null && a.Name==b.Name && a.Directed==b.Directed && a.NextId==b.NextId &&
        a.Vertices.SequenceEqual(b.Vertices) && a.Edges.SequenceEqual(b.Edges);
    private void Upload(ref ID3D11Buffer? buffer,ref ID3D11ShaderResourceView? view,ref int size,Vector4[] values)
    {
        if(buffer is null || size!=values.Length)
        {
            // Direct3D requires a nonempty resource, even when the graph has no edges.
            var next=CreateLSystemBuffer(values.Length==0 ? [Vector4.Zero] : values);
            ID3D11ShaderResourceView nextView;
            try { nextView=_device!.CreateShaderResourceView(next); } catch { next.Dispose(); throw; }
            view?.Dispose(); buffer?.Dispose(); buffer=next; view=nextView; size=values.Length;
            return;
        }
        var mapped=_context!.Map(buffer,MapMode.WriteDiscard);
        try { Marshal.Copy(MemoryMarshal.Cast<Vector4,float>(values.AsSpan()).ToArray(),0,mapped.DataPointer,values.Length*4); }
        finally { _context.Unmap(buffer,0); }
    }
    private void DisposeForceGraphResources()
    {
        _graphNodesView?.Dispose(); _graphCapsulesView?.Dispose(); _graphNodes?.Dispose(); _graphCapsules?.Dispose();
        _graphNodesView=_graphCapsulesView=null; _graphNodes=_graphCapsules=null; _forceGraphKey=null;
    }
}
