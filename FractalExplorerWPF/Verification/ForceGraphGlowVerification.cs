using System.Diagnostics;
using System.IO;
using System.Numerics;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using FractalExplorerWPF.Controls;
using FractalExplorerWPF.Core.Graphs;
using FractalExplorerWPF.Core.Rendering3D;
using FractalExplorerWPF.Infrastructure;
using FractalExplorerWPF.Models;

internal static partial class Program
{
    private static async Task VerifyGraphGlowAsync(string[] args)
    {
        string output=ReadOption(args,"--out") ?? Path.Combine(AppContext.BaseDirectory,"GraphGlowVerification");
        Directory.CreateDirectory(output); AppPaths.OverrideDataRoot(Path.Combine(output,"Data",Guid.NewGuid().ToString("N")));
        EnsureWindowThemeStyles();
        VerifyGraphRoutes();
        var editor=new ForceGraphEditor();
        var settings=ForceGraphSimulation.Ready(new() { RenderStyle=GraphRenderStyle.Glow,GlowTime=1.234567891 });
        editor.Load(settings); var original=editor.Capture();
        var advance=editor.AdvanceAsync(12); editor.AdvanceVisualTime(.1); await advance;
        Check(editor.Capture().GlowTime>original.GlowTime,"A completed force job preserves the independently advanced pulse time.");
        editor.Load(settings); original=editor.Capture();
        Check(((FrameworkElement)editor.FindName("GlowPanel")).Visibility==Visibility.Visible,"Glow controls are accessible.");
        Check(editor.AdvanceVisualTime(.1),"Glow animation advances independently of simulation playback.");
        var tick=editor.Capture();
        Check(tick.GlowTime>original.GlowTime && tick.Step==original.Step && tick.Particles.SequenceEqual(original.Particles) &&
            tick.Revision==original.Revision && editor.IsCurrentFrame(original),"A pulse frame neither changes physics nor invalidates an in-flight frame.");
        ((CheckBox)editor.FindName("AnimateGlowCheck")).IsChecked=false;
        var paused=editor.Capture();
        Check(!editor.AdvanceVisualTime(.1) && editor.Capture().GlowTime==paused.GlowTime,"Separate pulse pause freezes its phase.");
        var exposure=(TextBox)editor.FindName("ExposureBox"); exposure.Text="999"; NumericInput.CommitAll(editor);
        Check(editor.Capture().GlowExposure==5,"Glow exposure clamps through NumericInput.");
        ((ComboBox)editor.FindName("RoutingBox")).SelectedIndex=(int)GraphEdgeRouting.Straight;
        ((TextBox)editor.FindName("BundleBox")).Text="invalid"; editor.Capture();
        editor.Load(settings); editor.OnFrameDisplayed(settings with { GlowTime=.75 }); editor.StopAll();
        Check(!editor.IsVisualPlaying && editor.Capture().GlowTime==.75,"Save/export pauses on the displayed pulse phase.");
        string json=JsonSerializer.Serialize(settings);
        var roundtrip=JsonSerializer.Deserialize<ForceGraphSettings>(json)!; roundtrip.Validate();
        Check(roundtrip.GlowTime==settings.GlowTime && roundtrip.RenderStyle==GraphRenderStyle.Glow && roundtrip.EdgeRouting==settings.EdgeRouting,"Glow appearance and exact phase survive JSON.");
        var legacy=JsonSerializer.Deserialize<ForceGraphSettings>("{}")!; legacy.Validate();
        Check(legacy.RenderStyle==GraphRenderStyle.Fast,"Old saves keep their original render style.");
        Check(Fractal3DCatalog.GetPresets(Fractal3DKind.ForceGraph).Count(p=>p.ForceGraph.RenderStyle==GraphRenderStyle.Glow)==3,"Three prepared glow compositions.");
        var previewEditor=new ForceGraphEditor(); previewEditor.Load(settings); previewEditor.ShowTab(3);
        previewEditor.Measure(new Size(370,double.PositiveInfinity)); previewEditor.Arrange(new Rect(0,0,370,previewEditor.DesiredSize.Height)); previewEditor.UpdateLayout();
        var panel=(FrameworkElement)previewEditor.FindName("GlowPanel");
        var drawing=new System.Windows.Media.DrawingVisual();
        using(var dc=drawing.RenderOpen()) dc.DrawRectangle(new System.Windows.Media.VisualBrush(panel),null,new Rect(0,0,panel.ActualWidth,panel.ActualHeight));
        var panelImage=new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Ceiling(panel.ActualWidth),(int)Math.Ceiling(panel.ActualHeight),96,96,System.Windows.Media.PixelFormats.Pbgra32);
        panelImage.Render(drawing); WriteLSystemPng(Path.Combine(output,"glow-controls.png"),panelImage);

        using var renderer=new Fractal3DRenderer();
        var state=Fractal3DCatalog.CreateDefaultState(Fractal3DKind.ForceGraph);
        state.ForceGraph=settings; FitGraphVerification(state);
        var solid=state.Clone(); solid.ForceGraph=settings with { RenderStyle=GraphRenderStyle.Solid };
        var before=Pixels(await renderer.RenderAsync(solid,160,120,null,CancellationToken.None));
        var first=Pixels(await renderer.RenderAsync(state,320,217,null,CancellationToken.None));
        int uploads=renderer.GraphRasterUploads,routes=renderer.GraphRouteUploads;
        state.ForceGraph=state.ForceGraph with { GlowTime=2.37 };
        var animated=Pixels(await renderer.RenderAsync(state,320,217,null,CancellationToken.None));
        Check(!first.SequenceEqual(animated) && renderer.GraphRasterUploads==uploads && renderer.GraphRouteUploads==routes,
            "Pulse-only frames reuse vertex, edge and route GPU buffers.");
        state.CameraYaw+=15;
        await renderer.RenderAsync(state,320,217,null,CancellationToken.None);
        Check(renderer.GraphRasterUploads==uploads && renderer.GraphRouteUploads==routes,"Camera rotation does not rebuild bundles.");
        var after=Pixels(await renderer.RenderAsync(solid,160,120,null,CancellationToken.None));
        Check(before.SequenceEqual(after),"HDR passes restore shared D3D state for the solid renderer.");

        var whole=Pixels(await renderer.RenderAsync(state,320,217,null,CancellationToken.None));
        renderer.GraphGlowStripRowsOverride=31;
        var strips=Pixels(await renderer.RenderAsync(state,320,217,null,CancellationToken.None));
        double error=whole.Zip(strips,(a,b)=>Math.Abs(a-b)).Average();
        int max=whole.Zip(strips,(a,b)=>Math.Abs(a-b)).Max();
        Check(error<.5 && max<24,$"Bloom is continuous across odd strip boundaries: mean {error:F3}, max {max}.");
        renderer.GraphGlowStripRowsOverride=null;

        state.ForceGraph=ForceGraphSimulation.Ready(new() { Graph=KnownGraphKind.Communities,NodeCount=1000,RenderStyle=GraphRenderStyle.Glow,EdgeOpacity=.22 });
        FitGraphVerification(state);
        foreach(var routing in Enum.GetValues<GraphEdgeRouting>())
        {
            state.ForceGraph=state.ForceGraph with { EdgeRouting=routing };
            var image=await renderer.RenderAsync(state,960,640,null,CancellationToken.None);
            WriteLSystemPng(Path.Combine(output,$"communities-{routing}.png"),image);
            Check(Pixels(image).Where((_,i)=>i%4!=3).Count(x=>x>200)<960*640,"Dense glow does not turn the whole frame white.");
        }
        state.ForceGraph=state.ForceGraph with { GlowBloom=0 };
        var noBloom=Pixels(await renderer.RenderAsync(state,320,240,null,CancellationToken.None));
        state.ForceGraph=state.ForceGraph with { GlowBloom=2 };
        var bloom=Pixels(await renderer.RenderAsync(state,320,240,null,CancellationToken.None));
        Check(!noBloom.SequenceEqual(bloom),"Bloom strength changes the image.");
        state.ForceGraph=state.ForceGraph with { PulseStrength=0 };
        var still=Pixels(await renderer.RenderAsync(state,320,240,null,CancellationToken.None));
        state.ForceGraph=state.ForceGraph with { GlowTime=9.87654321 };
        var stillLater=Pixels(await renderer.RenderAsync(state,320,240,null,CancellationToken.None));
        Check(still.SequenceEqual(stillLater),"Zero pulse strength removes both moving brightness and color.");
        state.ForceGraph=state.ForceGraph with { GlowExposure=.1 };
        var dark=Pixels(await renderer.RenderAsync(state,320,240,null,CancellationToken.None));
        Check(dark.Where((_,i)=>i%4!=3).Sum(x=>(long)x)<bloom.Where((_,i)=>i%4!=3).Sum(x=>(long)x),"Exposure controls light after HDR accumulation.");
        state.ForceGraph=state.ForceGraph with { GlowExposure=1.4,GlowUsePalette=true };
        state.ColoringMode=Fractal3DColoringMode.CrossTrap;
        var palette=Pixels(await renderer.RenderAsync(state,320,240,null,CancellationToken.None));
        Check(!palette.SequenceEqual(bloom),"Common palette and group coloring are available in glow style.");
        state.ForceGraph=GraphEditing.New(state.ForceGraph); FitGraphVerification(state);
        var singleton=await renderer.RenderAsync(state,160,120,null,CancellationToken.None);
        Check(Pixels(singleton).Where((_,i)=>i%4!=3).Max()>100,"Singleton glow graph needs no edge buffer contents.");
        state.ForceGraph=new() { RenderStyle=GraphRenderStyle.Glow };
        await renderer.RenderAsync(state,160,120,null,CancellationToken.None);

        foreach(var tuple in new[]{(KnownGraphKind.Communities,10000),(KnownGraphKind.Facebook,1000)})
        {
            state.ForceGraph=ForceGraphSimulation.Ready(new() { Graph=tuple.Item1,NodeCount=tuple.Item2,RenderStyle=GraphRenderStyle.Glow,EdgeRouting=GraphEdgeRouting.SpatialBundles });
            FitGraphVerification(state);
            var image=await renderer.RenderAsync(state,640,360,null,CancellationToken.None);
            WriteLSystemPng(Path.Combine(output,$"large-{tuple.Item1}.png"),image);
            var timer=Stopwatch.StartNew(); await renderer.RenderAsync(state,640,360,null,CancellationToken.None);
            Console.WriteLine($"Glow {tuple.Item1}: {state.ForceGraph.Particles.Length} nodes, {KnownGraphs.Get(state.ForceGraph).Edges.Length} edges, cached 640×360 + readback {timer.Elapsed.TotalMilliseconds:F2} ms.");
        }
        foreach(var entry in Fractal3DRenderer.GraphGlowEntries)
            Check(File.Exists(AppPaths.GetShaderCacheFile(entry.Key)),"Glow shader participates in shared shader cache.");
        Console.WriteLine($"PASS (force-graph glow): routes, controls, independent pulses, exact saves, HDR/bloom, strip continuity ({error:F3}), shared device state and large networks.");
    }
    private static void VerifyGraphRoutes()
    {
        var document=new CustomGraphDocument { Vertices=Enumerable.Range(0,6).Select(i=>new GraphVertex(i,$"v{i}")).ToArray(),
            Edges=[new(0,3),new(1,4),new(2,5)],NextId=6 };
        var points=Enumerable.Range(0,6).Select(i=>GraphParticle.At(new(i<3 ? 0 : 4,(i%3)*.1f,0))).ToArray();
        var s=new ForceGraphSettings { Graph=KnownGraphKind.Custom,CustomGraph=document,Particles=points,Flat=true,CurveStrength=.5 };
        s.Validate();
        var graph=KnownGraphs.Get(s);
        foreach(var routing in Enum.GetValues<GraphEdgeRouting>())
        {
            var routed=s with { EdgeRouting=routing };
            var data=ForceGraphRouting.Build(routed,CancellationToken.None);
            Check(data.SequenceEqual(ForceGraphRouting.Build(routed,CancellationToken.None)),"Routes are deterministic.");
            Check(data.All(p=>float.IsFinite(p.LengthSquared()) && p.Z==0),"2D routes remain exactly planar.");
            for(int i=0;i<graph.Edges.Length;i++)
            {
                var e=graph.Edges[i]; var a=points[e.A].Position; var b=points[e.B].Position;
                var c=ForceGraphRouting.ToPoint(data[i*2]); var d=ForceGraphRouting.ToPoint(data[i*2+1]);
                Check(ForceGraphRouting.Evaluate(a,c,d,b,0)==a && ForceGraphRouting.Evaluate(a,c,d,b,1)==b,"Routing keeps exact graph endpoints.");
            }
        }
        var curved=ForceGraphRouting.Build(s with { EdgeRouting=GraphEdgeRouting.Curves },CancellationToken.None);
        var grouped=ForceGraphRouting.Build(s with { EdgeRouting=GraphEdgeRouting.SpatialBundles,BundleStrength=1 },CancellationToken.None);
        Check(Vector4.Distance(grouped[0],grouped[4])<Vector4.Distance(curved[0],curved[4])*.2,"Compatible parallel edges genuinely converge into a shared spatial bundle.");
        Check(curved.SequenceEqual(ForceGraphRouting.Build(s with { EdgeRouting=GraphEdgeRouting.SpatialBundles,BundleStrength=0 },CancellationToken.None)),"Zero bundling restores individual curves.");
        Check(points.SequenceEqual(s.Particles),"Visual routes leave particle positions untouched.");
        using var cancel=new CancellationTokenSource(); cancel.Cancel();
        bool cancelled=false; try { ForceGraphRouting.Build(s,cancel.Token); } catch(OperationCanceledException) { cancelled=true; }
        Check(cancelled,"Routing preparation can be cancelled.");
    }
}
