using System.Diagnostics;
using System.IO;
using System.Numerics;
using System.Windows;
using System.Windows.Controls;
using FractalExplorerWPF.Core.Graphs;
using FractalExplorerWPF.Core.Rendering3D;
using FractalExplorerWPF.Controls;
using FractalExplorerWPF.Models;
using FractalExplorerWPF.Infrastructure;

internal static partial class Program
{
    private static async Task VerifyLargeForceGraphsAsync(Fractal3DRenderer renderer,string output)
    {
        foreach(var kind in Enum.GetValues<KnownGraphKind>().Where(KnownGraphs.IsScalable))
        {
            var settings=new ForceGraphSettings { Graph=kind,NodeCount=1000 };
            var graph=KnownGraphs.Get(settings);
            Check(graph.Count==1000 && graph.Edges.Length>=999 && graph.Edges.Length<15000,"Sparse network order and size.");
            Check(graph.Distances(0).All(d=>d>=0) && graph.Edges.Distinct().Count()==graph.Edges.Length,"Network is connected and simple.");
            var start=ForceGraphSimulation.Initialize(settings);
            var advanced=ForceGraphSimulation.Advance(start,2);
            Check(advanced.Particles.SequenceEqual(ForceGraphSimulation.Advance(ForceGraphSimulation.Advance(start,1),1).Particles),"Barnes–Hut batching is deterministic.");
            var flat=ForceGraphSimulation.Advance(ForceGraphSimulation.Project(start),2);
            Check(flat.Particles.All(p=>p.Z==0 && p.VZ==0),"Large flat layout stays exactly planar.");
        }
        var facebook=KnownGraphs.Get(KnownGraphKind.Facebook);
        Check(facebook.Count==4039 && facebook.Edges.Length==88234 && facebook.Distances(0).All(d=>d>=0),"Original SNAP Facebook topology and connectedness.");
        var actualNetwork=ForceGraphSimulation.Advance(ForceGraphSimulation.Initialize(new() { Graph=KnownGraphKind.Facebook }),1);
        actualNetwork.Validate();
        var points=ForceGraphSimulation.Initialize(new() { Graph=KnownGraphKind.LargeGrid,NodeCount=1024 }).Particles;
        double error=0,reference=0,coarseError=0;
        var tree=new GraphRepulsion(points,CancellationToken.None);
        for(int i=0;i<points.Length;i++)
        {
            Vector3 exact=Vector3.Zero;
            for(int j=0;j<points.Length;j++) if(i!=j) exact+=GraphRepulsion.Pair(points[i].Position,points[j].Position,i,j,.035f);
            var accurate=tree.Force(i,.035f,.35f); var coarse=tree.Force(i,.035f,.9f);
            error+=(accurate-exact).LengthSquared(); coarseError+=(coarse-exact).LengthSquared(); reference+=exact.LengthSquared();
        }
        Check(Math.Sqrt(error/reference)<.03 && error<coarseError,"Barnes–Hut force accuracy against independent direct summation.");
        var big=ForceGraphSimulation.Initialize(new() { Graph=KnownGraphKind.Communities,NodeCount=10000 });
        var bigTree=new GraphRepulsion(big.Particles,CancellationToken.None);
        for(int i=0;i<big.Particles.Length;i++) bigTree.Force(i,.035f,.65f);
        Check(bigTree.Interactions<10000L*9999/4,"Large-tree interaction count is substantially below all pairs.");
        big=big with { Particles=[..big.Particles] }; big.Particles[0]=big.Particles[0] with { Pinned=true };
        Check(ForceGraphSimulation.Advance(big,1).Particles[0]==big.Particles[0],"Large layout respects pins.");
        var editor=new ForceGraphEditor();
        editor.Load(ForceGraphSimulation.Ready(new())); var shown=editor.Capture(); editor.OnFrameDisplayed(shown);
        ((Button)editor.FindName("PlayButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        long startStep=editor.Capture().Step;
        await editor.AdvanceElapsedAsync(.025); await editor.AdvanceElapsedAsync(.025);
        Check(editor.Capture().Step==startStep+6,"Elapsed time advances fixed steps without waiting for a frame.");
        Check(editor.IsCurrentFrame(shown),"An earlier live frame can be displayed while calculation continues.");
        ((TextBox)editor.FindName("RepulsionBox")).Text="0.04";
        Check(!editor.IsCurrentFrame(shown),"Changed settings invalidate old frames.");
        editor.Stop();
        ((ComboBox)editor.FindName("GraphBox")).SelectedIndex=(int)KnownGraphKind.Communities;
        var sizeBox=(TextBox)editor.FindName("SizeBox"); sizeBox.Text="999999";
        NumericInput.CommitAll(editor);
        Check(sizeBox.Text=="10000" && editor.Capture().Particles.Length==1000,"Network size is bounded and remains a draft until Apply.");
        ((Button)editor.FindName("SizeApplyButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(editor.Capture().Particles.Length==10000 && editor.Capture().NodeCount==10000,"Apply rebuilds the network with the selected size.");
        ((TextBox)editor.FindName("EdgeRadiusBox")).Text="invalid";
        editor.Capture();
        var state=Fractal3DCatalog.CreateDefaultState(Fractal3DKind.ForceGraph);
        state.ForceGraph=ForceGraphSimulation.Advance(big,12); state.ColoringMode=Fractal3DColoringMode.CrossTrap;
        FitGraphVerification(state);
        var image=await renderer.RenderAsync(state,640,480,null,CancellationToken.None);
        WriteLSystemPng(Path.Combine(output,"communities-10000.png"),image);
        int uploads=renderer.GraphRasterUploads;
        state.CameraYaw+=20;
        await renderer.RenderAsync(state,160,120,null,CancellationToken.None);
        Check(renderer.GraphRasterUploads==uploads,"Camera reuses GPU graph buffers.");
        var small=Fractal3DCatalog.CreateDefaultState(Fractal3DKind.ForceGraph);
        small.ForceGraph=small.ForceGraph with { RenderStyle=GraphRenderStyle.Solid };
        var solidBefore=Pixels(await renderer.RenderAsync(small,160,120,null,CancellationToken.None));
        // Same renderer/context after raster depth/blending and after the volume path.
        small.ForceGraph=small.ForceGraph with { RenderStyle=GraphRenderStyle.Fast };
        var first=Pixels(await renderer.RenderAsync(small,160,120,null,CancellationToken.None));
        small.ForceGraph=small.ForceGraph with { RenderStyle=GraphRenderStyle.Solid };
        var solidAfter=Pixels(await renderer.RenderAsync(small,160,120,null,CancellationToken.None));
        Check(solidBefore.SequenceEqual(solidAfter),"Raster restores state for the solid renderer.");
        small.ForceGraph=small.ForceGraph with { RenderStyle=GraphRenderStyle.Fast };
        var second=Pixels(await renderer.RenderAsync(small,160,120,null,CancellationToken.None));
        Check(first.SequenceEqual(second),"Raster and solid paths restore shared context state.");
        Console.WriteLine($"PASS (force-graph scale): 10,000 nodes, {KnownGraphs.Get(big).Edges.Length} edges, Barnes–Hut force RMS {Math.Sqrt(error/reference):P2}; {bigTree.Interactions:N0} vs 99,990,000 pair interactions.");
    }
    private static void FitGraphVerification(Fractal3DState state)
    {
        var points=state.ForceGraph.Particles;
        var center=points.Aggregate(Vector3.Zero,(sum,p)=>sum+p.Position)/points.Length;
        state.TargetX=center.X; state.TargetY=center.Y; state.TargetZ=center.Z;
        state.CameraDistance=(points.Max(p=>Vector3.Distance(p.Position,center))+state.ForceGraph.VertexRadius)/Math.Sin(state.FieldOfView*Math.PI/360)*1.15;
    }
    private static async Task MeasureForceGraphAsync(string[] args)
    {
        string output=ReadOption(args,"--out") ?? Path.Combine(AppContext.BaseDirectory,"ForceGraphPerformance");
        Directory.CreateDirectory(output); AppPaths.OverrideDataRoot(Path.Combine(output,"Data"));
        using var renderer=new Fractal3DRenderer();
        var lines=new List<string>();
        foreach(var tuple in new[]{(KnownGraphKind.Grid,1000),(KnownGraphKind.Communities,1000),(KnownGraphKind.Communities,10000),(KnownGraphKind.Facebook,1000)})
        {
            var state=Fractal3DCatalog.CreateDefaultState(Fractal3DKind.ForceGraph);
            state.ForceGraph=ForceGraphSimulation.Ready(new() { Graph=tuple.Item1,NodeCount=tuple.Item2 }); FitGraphVerification(state);
            foreach(var solver in new[]{GraphForceSolver.Exact,GraphForceSolver.BarnesHut})
            {
                if(solver==GraphForceSolver.Exact && KnownGraphs.Get(state.ForceGraph).Count>1000) continue;
                var s=state.ForceGraph with { Solver=solver }; ForceGraphSimulation.Advance(s,1);
                var timings=new List<double>();
                for(int i=0;i<7;i++) { var watch=Stopwatch.StartNew(); ForceGraphSimulation.Advance(s,1); timings.Add(watch.Elapsed.TotalMilliseconds); }
                timings.Sort();
                lines.Add($"{tuple.Item1} {KnownGraphs.Get(s).Count} nodes {KnownGraphs.Get(s).Edges.Length} edges | {solver}: median {timings[3]:F3} ms/step");
            }
            foreach(var style in new[]{GraphRenderStyle.Solid,GraphRenderStyle.Fast})
            {
                if(style==GraphRenderStyle.Solid && KnownGraphs.Get(state.ForceGraph).Count>1000) continue;
                state.ForceGraph=state.ForceGraph with { RenderStyle=style };
                await renderer.RenderPixelsAsync(state,64,64,null,null,CancellationToken.None);
                byte[]? buffer=null; var times=new List<double>();
                for(int i=0;i<5;i++) { var watch=Stopwatch.StartNew(); var frame=await renderer.RenderPixelsAsync(state,1280,720,buffer,null,CancellationToken.None); times.Add(watch.Elapsed.TotalMilliseconds); buffer=frame.Buffer; }
                times.Sort(); lines.Add($"{tuple.Item1} {KnownGraphs.Get(state.ForceGraph).Count} nodes | {style} 1280x720 + readback: median {times[2]:F2} ms");
            }
        }
        lines.Insert(0,"Adapter: "+renderer.DeviceHost.AdapterName);
        File.WriteAllLines(Path.Combine(output,"timings.txt"),lines);
        foreach(var line in lines) Console.WriteLine(line);
    }
}
