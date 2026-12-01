using System.Numerics;
using System.Runtime.InteropServices;
using FractalExplorerWPF.Infrastructure;
using FractalExplorerWPF.Core.Graphs;
using FractalExplorerWPF.Models;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace FractalExplorerWPF.Core.Rendering3D;

public sealed partial class Fractal3DRenderer
{
    private ID3D11VertexShader? _glowNodesVertex,_glowEdgesVertex;
    private ID3D11PixelShader? _glowNodesPixel,_glowEdgesPixel,_glowDownsample,_glowBlur,_glowComposite;
    private ID3D11Buffer? _graphGlowConstants,_graphRoutes;
    private ID3D11ShaderResourceView? _graphRoutesView;
    private ID3D11BlendState? _graphGlowBlend;
    private ID3D11DepthStencilState? _graphGlowDepth;
    private ID3D11SamplerState? _graphGlowSampler;
    private GraphLightTarget? _graphLight,_graphBloomA,_graphBloomB;
    private ForceGraphSettings? _graphRouteKey;
    private int _graphRouteSize;
    internal int GraphRouteUploads { get; private set; }
    // Allows a small deterministic verification of export strip boundaries without a huge image.
    internal int? GraphGlowStripRowsOverride { get; set; }
    internal static ShaderCacheEntry[] GraphGlowEntries => new[] {
        ("VSGlowNodes","vs_5_0"),("VSGlowEdges","vs_5_0"),("PSGlowNodes","ps_5_0"),("PSGlowEdges","ps_5_0"),
        ("PSGlowDownsample","ps_5_0"),("PSGlowBlur","ps_5_0"),("PSGlowComposite","ps_5_0") }
        .Select(e=>new ShaderCacheEntry("force-graph-glow-"+e.Item1,ShaderSource.Load("ForceGraphGlow.hlsl"),e.Item1,e.Item2)).ToArray();
    [StructLayout(LayoutKind.Sequential)]
    private struct GraphGlowFrame { public Vector4 Glow,Pulses,Post,Density; }

    private void EnsureGraphGlow(ForceGraphSettings s,int width,int height,CancellationToken token)
    {
        if(_glowNodesVertex is null)
        {
            var e=GraphGlowEntries;
            var bytes=e.Select(Compile).ToArray();
            _glowNodesVertex=_device!.CreateVertexShader(bytes[0].Span);
            _glowEdgesVertex=_device.CreateVertexShader(bytes[1].Span);
            _glowNodesPixel=_device.CreatePixelShader(bytes[2].Span);
            _glowEdgesPixel=_device.CreatePixelShader(bytes[3].Span);
            _glowDownsample=_device.CreatePixelShader(bytes[4].Span);
            _glowBlur=_device.CreatePixelShader(bytes[5].Span);
            _glowComposite=_device.CreatePixelShader(bytes[6].Span);
            _graphGlowConstants=_device.CreateBuffer(new BufferDescription { ByteWidth=64,Usage=ResourceUsage.Dynamic,BindFlags=BindFlags.ConstantBuffer,CPUAccessFlags=CpuAccessFlags.Write });
            _graphGlowBlend=_device.CreateBlendState(new BlendDescription(Blend.One,Blend.One));
            _graphGlowDepth=_device.CreateDepthStencilState(new DepthStencilDescription { DepthEnable=false });
            _graphGlowSampler=_device.CreateSamplerState(new SamplerDescription(Filter.MinMagMipLinear,TextureAddressMode.Clamp));
        }
        if(_graphRouteKey is not { } key || key.Graph!=s.Graph || key.NodeCount!=s.NodeCount || key.Flat!=s.Flat ||
           !SameGraphDocument(key.CustomGraph,s.CustomGraph) || key.EdgeRouting!=s.EdgeRouting ||
           key.CurveStrength!=s.CurveStrength || key.BundleStrength!=s.BundleStrength || !key.Particles.SequenceEqual(s.Particles))
        {
            var routes=ForceGraphRouting.Build(s,token);
            token.ThrowIfCancellationRequested();
            Upload(ref _graphRoutes,ref _graphRoutesView,ref _graphRouteSize,routes);
            _graphRouteKey=s with { Checkpoint=[] }; GraphRouteUploads++;
        }
        EnsureGraphLightTarget(ref _graphLight,width,height);
        EnsureGraphLightTarget(ref _graphBloomA,(width+3)/4,height/4);
        EnsureGraphLightTarget(ref _graphBloomB,(width+3)/4,height/4);
    }
    private void DrawGraphGlow(Fractal3DState state,int width,int height,int offsetY,CancellationToken token)
    {
        // The blur footprint fits in 32 pixels. Align the padded strips to the global 4-pixel
        // downsampling grid so export has neither dark seams nor a shifting bloom kernel.
        int start=(int)Math.Floor((offsetY-32)/4.0)*4;
        int paddedHeight=(_surfaceHeight+71)/4*4;
        var s=state.ForceGraph.Particles.Length==0 ? ForceGraphSimulation.Ready(state.ForceGraph,token) : state.ForceGraph;
        EnsureGraphGlow(s,width,paddedHeight,token);
        WriteGraphFrame(state,width,height,start,paddedHeight);
        var context=_context!;
        int segments=s.EdgeRouting==GraphEdgeRouting.Straight ? 1 : _graphEdgeSize<20000 ? 24 : 16;
        var frame=new GraphGlowFrame {
            Glow=new((float)s.GlowExposure,(float)s.GlowBloom,(float)s.DepthFade,segments),
            Pulses=new((float)(state.ForceGraph.GlowTime*s.PulseSpeed%1),(float)s.PulseStrength,s.GlowUsePalette ? 1 : 0,(float)state.CameraDistance),
            Post=new(0,0,offsetY-start,0),
            Density=new(s.GlowAutoExposure ? (float)Math.Min(1,Math.Sqrt(6000d/Math.Max(1,_graphEdgeSize))) : 1,
                s.GlowAutoExposure ? (float)Math.Min(1,Math.Sqrt(1000d/Math.Max(1,_graphVertexSize/2))) : 1,0,0) };
        try
        {
            context.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
            context.RSSetState(_graphRasterState!); context.OMSetDepthStencilState(_graphGlowDepth!);
            context.PSSetConstantBuffer(0,_graphRasterConstants!); context.VSSetConstantBuffer(0,_graphRasterConstants!);
            context.PSSetConstantBuffer(1,_graphGlowConstants!); context.VSSetConstantBuffer(1,_graphGlowConstants!);
            WriteGraphGlowConstants(frame);
            context.OMSetRenderTargets(_graphLight!.Target);
            context.ClearRenderTargetView(_graphLight.Target,new Color4(0,0,0,0));
            context.RSSetViewport(new Viewport(0,0,width,paddedHeight)); context.OMSetBlendState(_graphGlowBlend!);
            context.VSSetShaderResource(0,_graphVerticesView!); context.VSSetShaderResource(1,_graphEdgesView!); context.VSSetShaderResource(2,_graphRoutesView!);
            context.VSSetShader(_glowEdgesVertex!); context.PSSetShader(_glowEdgesPixel!);
            context.DrawInstanced((uint)(6*segments),(uint)_graphEdgeSize,0,0);
            context.VSSetShader(_glowNodesVertex!); context.PSSetShader(_glowNodesPixel!);
            context.DrawInstanced(6,(uint)(_graphVertexSize/2),0,0);
            token.ThrowIfCancellationRequested();

            context.OMSetBlendState(null); context.VSSetShader(_vertexShader!);
            context.PSSetSampler(0,_graphGlowSampler!);
            context.OMSetRenderTargets(_graphBloomA!.Target);
            context.PSSetShaderResource(3,_graphLight.View);
            context.RSSetViewport(new Viewport(0,0,_graphBloomA.Width,_graphBloomA.Height));
            context.PSSetShader(_glowDownsample!); context.Draw(3,0);
            context.OMSetRenderTargets(_graphBloomB!.Target);
            context.PSSetShaderResource(4,_graphBloomA.View);
            frame.Post.X=1; frame.Post.Y=0; WriteGraphGlowConstants(frame);
            context.PSSetShader(_glowBlur!); context.Draw(3,0);
            context.PSSetShaderResource(4,null!);
            context.OMSetRenderTargets(_graphBloomA.Target);
            context.PSSetShaderResource(4,_graphBloomB.View);
            frame.Post.X=0; frame.Post.Y=1; WriteGraphGlowConstants(frame); context.Draw(3,0);
            context.PSSetShaderResource(4,null!);
            token.ThrowIfCancellationRequested();

            context.OMSetRenderTargets(_renderTargetView!);
            context.PSSetShaderResource(4,_graphBloomA.View);
            context.RSSetViewport(new Viewport(0,0,width,_surfaceHeight));
            context.PSSetShader(_glowComposite!); context.Draw(3,0);
        }
        finally
        {
            context.PSSetShaderResource(3,null!); context.PSSetShaderResource(4,null!); context.PSSetSampler(0,null);
            context.VSSetShaderResource(0,null); context.VSSetShaderResource(1,null); context.VSSetShaderResource(2,null);
            context.VSSetConstantBuffer(0,null); context.VSSetConstantBuffer(1,null); context.PSSetConstantBuffer(1,null);
            context.OMSetRenderTargets(_renderTargetView!); context.OMSetDepthStencilState(null); context.OMSetBlendState(null); context.RSSetState(null);
        }
    }
    private void WriteGraphGlowConstants(GraphGlowFrame frame)
    {
        var mapped=_context!.Map(_graphGlowConstants!,MapMode.WriteDiscard);
        try { Marshal.StructureToPtr(frame,mapped.DataPointer,false); }
        finally { _context.Unmap(_graphGlowConstants!,0); }
    }
    private void EnsureGraphLightTarget(ref GraphLightTarget? target,int width,int height)
    {
        if(target is not null && target.Width==width && target.Height==height) return;
        var next=new GraphLightTarget(_device!,width,height); target?.Dispose(); target=next;
    }
    private sealed class GraphLightTarget : IDisposable
    {
        public readonly int Width,Height;
        public readonly ID3D11Texture2D Texture;
        public readonly ID3D11RenderTargetView Target;
        public readonly ID3D11ShaderResourceView View;
        public GraphLightTarget(ID3D11Device device,int width,int height)
        {
            Width=width; Height=height;
            Texture=device.CreateTexture2D(new Texture2DDescription { Width=(uint)width,Height=(uint)height,MipLevels=1,ArraySize=1,
                Format=Format.R16G16B16A16_Float,SampleDescription=new(1,0),Usage=ResourceUsage.Default,BindFlags=BindFlags.RenderTarget|BindFlags.ShaderResource });
            try { Target=device.CreateRenderTargetView(Texture); View=device.CreateShaderResourceView(Texture); }
            catch { Target?.Dispose(); Texture.Dispose(); throw; }
        }
        public void Dispose() { View.Dispose(); Target.Dispose(); Texture.Dispose(); }
    }
    private void DisposeGraphGlow()
    {
        _glowNodesVertex?.Dispose(); _glowEdgesVertex?.Dispose(); _glowNodesPixel?.Dispose(); _glowEdgesPixel?.Dispose();
        _glowDownsample?.Dispose(); _glowBlur?.Dispose(); _glowComposite?.Dispose();
        _graphGlowConstants?.Dispose(); _graphRoutesView?.Dispose(); _graphRoutes?.Dispose();
        _graphGlowBlend?.Dispose(); _graphGlowDepth?.Dispose(); _graphGlowSampler?.Dispose();
        _graphLight?.Dispose(); _graphBloomA?.Dispose(); _graphBloomB?.Dispose();
    }
}
