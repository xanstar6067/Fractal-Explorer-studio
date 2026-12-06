using System.Numerics;
using System.Runtime.InteropServices;
using FractalExplorerWPF.Infrastructure;
using FractalExplorerWPF.Models;
using FractalExplorerWPF.Core.Graphs;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace FractalExplorerWPF.Core.Rendering3D;

public sealed partial class Fractal3DRenderer
{
    private ID3D11VertexShader? _graphVertexShader,_graphEdgeShader;
    private ID3D11PixelShader? _graphNodePixel,_graphEdgePixel,_graphBackgroundPixel;
    private ID3D11Buffer? _graphRasterConstants,_graphVertices,_graphEdges;
    private ID3D11ShaderResourceView? _graphVerticesView,_graphEdgesView;
    private ID3D11Texture2D? _graphDepth;
    private ID3D11DepthStencilView? _graphDepthView;
    private ID3D11DepthStencilState? _graphDepthWrite,_graphDepthRead;
    private ID3D11BlendState? _graphBlend;
    private ID3D11RasterizerState? _graphRasterState;
    private ForceGraphSettings? _graphRasterKey;
    private ForceGraphVisualData? _graphRasterData;
    private int _graphVertexSize,_graphEdgeSize,_graphDepthWidth,_graphDepthHeight;
    private uint _graphEdgeVertices=6;
    internal int GraphRasterUploads { get; private set; }
    internal static ShaderCacheEntry[] GraphRasterEntries => new[] { ("VSNodes","vs_5_0"),("VSEdges","vs_5_0"),("PSNodes","ps_5_0"),("PSEdges","ps_5_0"),("PSBackground","ps_5_0") }
        .Select(e=>new ShaderCacheEntry("force-graph-raster-"+e.Item1,ShaderSource.Load("ForceGraphRaster.hlsl"),e.Item1,e.Item2)).ToArray();
    [StructLayout(LayoutKind.Sequential)]
    private struct GraphFrame
    {
        public Vector4 Resolution,Position,Right,Up,Forward,Light,Surface,Top,Bottom,PaletteInfo,ColorInfo,Display;
    }
    private void EnsureGraphRaster(Fractal3DState state,CancellationToken token)
    {
        if(_graphVertexShader is null)
        {
            var entries=GraphRasterEntries;
            _graphVertexShader=_device!.CreateVertexShader(Compile(entries[0]).Span);
            _graphEdgeShader=_device.CreateVertexShader(Compile(entries[1]).Span);
            _graphNodePixel=_device.CreatePixelShader(Compile(entries[2]).Span);
            _graphEdgePixel=_device.CreatePixelShader(Compile(entries[3]).Span);
            _graphBackgroundPixel=_device.CreatePixelShader(Compile(entries[4]).Span);
            _graphRasterConstants=_device.CreateBuffer(new BufferDescription { ByteWidth=448,Usage=ResourceUsage.Dynamic,BindFlags=BindFlags.ConstantBuffer,CPUAccessFlags=CpuAccessFlags.Write });
            _graphDepthWrite=_device.CreateDepthStencilState(new DepthStencilDescription { DepthEnable=true,DepthWriteMask=DepthWriteMask.All,DepthFunc=ComparisonFunction.LessEqual });
            _graphDepthRead=_device.CreateDepthStencilState(new DepthStencilDescription { DepthEnable=true,DepthWriteMask=DepthWriteMask.Zero,DepthFunc=ComparisonFunction.LessEqual });
            _graphBlend=_device.CreateBlendState(BlendDescription.NonPremultiplied);
            _graphRasterState=_device.CreateRasterizerState(new RasterizerDescription { FillMode=FillMode.Solid,CullMode=CullMode.None,DepthClipEnable=true });
        }
        if(!SameGraphGeometry(state.ForceGraph,_graphRasterKey))
        {
            var s=ForceGraphSimulation.Ready(state.ForceGraph,token);
            bool reuse=_graphRasterData is not null && _graphRasterKey is { } key && key.Graph==s.Graph && key.NodeCount==s.NodeCount &&
                SameGraphDocument(key.CustomGraph,s.CustomGraph) &&
                key.Selected==s.Selected && key.PathTarget==s.PathTarget && key.Marked.AsSpan().SequenceEqual(s.Marked) && key.Neighborhood==s.Neighborhood &&
                key.ColorMetric==s.ColorMetric && key.SizeMetric==s.SizeMetric && key.Procedure==s.Procedure && key.ProcedureStep==s.ProcedureStep;
            var data=reuse ? _graphRasterData! : ForceGraphVisualData.Build(s,token);
            var scales=reuse ? GraphAnalysis.SizeScales(s,KnownGraphs.Get(s),token) : null;
            if(reuse) for(int i=0;i<s.Particles.Length;i++)
            {
                if((i&511)==0) token.ThrowIfCancellationRequested();
                data.Vertices[i*2]=new(s.Particles[i].Position,ForceGraphVisualData.Radius(s,i,scales));
                data.Vertices[i*2+1].W=Math.Abs(data.Vertices[i*2+1].W)*(s.Particles[i].Pinned ? -1 : 1);
            }
            Upload(ref _graphVertices,ref _graphVerticesView,ref _graphVertexSize,data.Vertices);
            if(!reuse) Upload(ref _graphEdges,ref _graphEdgesView,ref _graphEdgeSize,data.Edges);
            _graphRasterData=data; _graphEdgeVertices=data.HasArrows ? 12u : 6u;
            _graphRasterKey=state.ForceGraph with { Checkpoint=[] }; GraphRasterUploads++;
        }
        if(state.ForceGraph.RenderStyle==GraphRenderStyle.Glow) return;
        if(_graphDepth is null || _graphDepthWidth!=_surfaceWidth || _graphDepthHeight!=_surfaceHeight)
        {
            _graphDepthView?.Dispose(); _graphDepth?.Dispose();
            _graphDepth=_device!.CreateTexture2D(new Texture2DDescription { Width=(uint)_surfaceWidth,Height=(uint)_surfaceHeight,MipLevels=1,ArraySize=1,Format=Format.D32_Float,SampleDescription=new(1,0),Usage=ResourceUsage.Default,BindFlags=BindFlags.DepthStencil });
            _graphDepthView=_device.CreateDepthStencilView(_graphDepth);
            _graphDepthWidth=_surfaceWidth; _graphDepthHeight=_surfaceHeight;
        }
    }
    private void DrawGraphRaster(Fractal3DState state,int width,int height,int offsetY,CancellationToken token)
    {
        EnsureGraphRaster(state,token);
        if(state.ForceGraph.RenderStyle==GraphRenderStyle.Glow) { DrawGraphGlow(state,width,height,offsetY,token); return; }
        WriteGraphFrame(state,width,height,offsetY,_surfaceHeight);
        var context=_context!;
        try
        {
            context.OMSetRenderTargets(_renderTargetView!,_graphDepthView!);
            context.ClearDepthStencilView(_graphDepthView!,DepthStencilClearFlags.Depth,1,0);
            context.RSSetViewport(new Viewport(0,0,width,_surfaceHeight)); context.RSSetState(_graphRasterState!);
            context.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
            context.PSSetConstantBuffer(0,_graphRasterConstants!); context.VSSetConstantBuffer(0,_graphRasterConstants!);
            context.OMSetDepthStencilState(_graphDepthRead!); context.OMSetBlendState(null);
            context.VSSetShader(_vertexShader!); context.PSSetShader(_graphBackgroundPixel!); context.Draw(3,0);
            context.VSSetShaderResource(0,_graphVerticesView!); context.VSSetShaderResource(1,_graphEdgesView!);
            context.OMSetDepthStencilState(_graphDepthWrite!);
            context.VSSetShader(_graphVertexShader!); context.PSSetShader(_graphNodePixel!);
            context.DrawInstanced(6,(uint)(_graphVertexSize/2),0,0);
            context.OMSetDepthStencilState(_graphDepthRead!); context.OMSetBlendState(_graphBlend!);
            context.VSSetShader(_graphEdgeShader!); context.PSSetShader(_graphEdgePixel!);
            context.DrawInstanced(_graphEdgeVertices,(uint)_graphEdgeSize,0,0);
        }
        finally
        {
            // The context is shared with all fractals and compute shaders of this window.
            context.OMSetRenderTargets(_renderTargetView!);
            context.OMSetDepthStencilState(null); context.OMSetBlendState(null); context.RSSetState(null);
            context.VSSetShaderResource(0,null); context.VSSetShaderResource(1,null); context.VSSetConstantBuffer(0,null);
        }
    }
    private void WriteGraphFrame(Fractal3DState state,int width,int height,int offsetY,int stripHeight)
    {
        var basis=Fractal3DCamera.Build(state); var palette=state.ResolvePalette();
        var constants=new GraphFrame {
            Resolution=new(width,height,offsetY,stripHeight),Position=new(basis.Position,basis.FieldOfViewScale),
            Right=new(basis.Right,0),Up=new(basis.Up,0),Forward=new(basis.Forward,0),
            Light=new(Fractal3DCamera.LightDirection(state), (float)state.Specular),Surface=ToLinear(state.SurfaceColor,(float)state.Ambient),
            Top=ToLinear(state.BackgroundTop),Bottom=ToLinear(state.BackgroundBottom),
            PaletteInfo=new(Math.Clamp(palette.Colors.Count,1,16),(int)state.ColorRepeat,palette.IsGradient ? 0 : 1,(float)palette.Gamma),
            ColorInfo=new((float)state.ColorScale,(float)state.ColorOffset,(int)state.ColoringMode,(float)state.ForceGraph.EdgeOpacity),Display=new((float)state.ForceGraph.LineWidth,0,0,0) };
        FillPalette(palette,_palette); var context=_context!;
        var mapped=context.Map(_graphRasterConstants!,MapMode.WriteDiscard);
        try { Marshal.StructureToPtr(constants,mapped.DataPointer,false); Marshal.Copy(_palette,0,mapped.DataPointer+192,_palette.Length); }
        finally { context.Unmap(_graphRasterConstants!,0); }
    }
    private void DisposeGraphRaster()
    {
        DisposeGraphGlow();
        _graphVertexShader?.Dispose(); _graphEdgeShader?.Dispose(); _graphNodePixel?.Dispose(); _graphEdgePixel?.Dispose(); _graphBackgroundPixel?.Dispose();
        _graphRasterConstants?.Dispose(); _graphVerticesView?.Dispose(); _graphEdgesView?.Dispose(); _graphVertices?.Dispose(); _graphEdges?.Dispose();
        _graphDepthView?.Dispose(); _graphDepth?.Dispose(); _graphDepthWrite?.Dispose(); _graphDepthRead?.Dispose(); _graphBlend?.Dispose(); _graphRasterState?.Dispose();
    }
}
