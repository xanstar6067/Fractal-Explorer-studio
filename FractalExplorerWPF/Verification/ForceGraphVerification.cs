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
using FractalExplorerWPF.Views;

internal static partial class Program
{
    private static async Task VerifyForceGraphAsync(string[] args)
    {
        string output=ReadOption(args,"--out") ?? Path.Combine(AppContext.BaseDirectory,"ForceGraphVerification");
        Directory.CreateDirectory(output); AppPaths.OverrideDataRoot(Path.Combine(output,"Data",Guid.NewGuid().ToString("N")));
        VerifyCatalogData(); VerifyCatalogSearch();
        VerifyForceGraphNavigation();
        (int N,int E,int? Degree)[] expected=[(10,15,3),(20,30,3),(8,12,3),(16,32,4),(12,12,2),(13,24,null),(6,15,5),(6,9,3),(63,62,null),(64,112,null)];
        foreach(var kind in Enum.GetValues<KnownGraphKind>().Where(k=>k<=KnownGraphKind.Grid))
        {
            var graph=KnownGraphs.Get(kind); var e=expected[(int)kind];
            Check(graph.Count==e.N && graph.Edges.Length==e.E,$"{kind}: order and size.");
            Check(graph.Edges.Distinct().Count()==e.E && graph.Edges.All(v=>v.A<v.B),$"{kind}: simple graph.");
            Check(graph.Neighbors.Sum(n=>n.Length)==2*e.E && graph.Distances(0).All(d=>d>=0),$"{kind}: incidence and connectedness.");
            if(e.Degree is int degree) Check(graph.Neighbors.All(n=>n.Length==degree),$"{kind}: regularity.");
            if(kind==KnownGraphKind.Petersen) Check(graph.Distances(0).Max()==2,"Petersen diameter 2.");
            if(kind==KnownGraphKind.Dodecahedron) Check(graph.Distances(0).Max()==5,"Dodecahedron diameter 5.");
            foreach(int target in Enumerable.Range(0,graph.Count))
            {
                var path=graph.ShortestPath(0,target);
                Check(path.Length==graph.Distances(0)[target]+1 && path[0]==0 && path[^1]==target,"BFS distance and path agree.");
                Check(Enumerable.Range(1,path.Length-1).All(i=>graph.Neighbors[path[i-1]].Contains(path[i])),"Path follows edges.");
            }
            foreach(bool flat in new[]{false,true})
            {
                var start=ForceGraphSimulation.Initialize(new() { Graph=kind,Flat=flat });
                var a=ForceGraphSimulation.Advance(start,240);
                var b=ForceGraphSimulation.Advance(ForceGraphSimulation.Advance(start,120),120);
                a.Validate(); Check(a.Particles.SequenceEqual(b.Particles),"Batch partition does not change fixed-step result.");
                Check(a.Particles.SequenceEqual(ForceGraphSimulation.Advance(start,240).Particles),"Seed is reproducible.");
                if(flat) Check(a.Particles.All(p=>p.Z==0 && p.VZ==0),"Flat constraint is exact.");
                var pinned=start with { Particles=[..start.Particles] };
                pinned.Particles[0]=pinned.Particles[0] with { Pinned=true };
                var next=ForceGraphSimulation.Advance(pinned,120);
                Check(next.Particles[0]==pinned.Particles[0] && !next.Particles.Skip(1).SequenceEqual(pinned.Particles.Skip(1)),"Pinned vertex stays, neighbors move.");
                var restored=JsonSerializer.Deserialize<ForceGraphSettings>(JsonSerializer.Serialize(a))!;
                Check(ForceGraphSimulation.Advance(restored,20).Particles.SequenceEqual(ForceGraphSimulation.Advance(a,20).Particles),"JSON continues exact velocities.");
                Check(ForceGraphGeometry.Build(a,CancellationToken.None).Capsules.Length==(graph.Count+graph.Edges.Length)*3,"All vertices and edges have geometry.");
            }
            Console.WriteLine($"PASS (force-graph topology/dynamics): {graph.Name}.");
        }
        var collision=new ForceGraphSettings { Particles=Enumerable.Repeat(new GraphParticle(),10).ToArray() };
        var separated=ForceGraphSimulation.Advance(collision,20);
        Check(separated.Particles.All(p=>float.IsFinite(p.X)) && separated.Particles.Select(p=>p.Position).Distinct().Count()>1,"Coincident particles separate deterministically.");
        var settled=ForceGraphSimulation.Advance(new(),2400);
        Check(ForceGraphSimulation.MaximumSpeed(settled)<.05,"Damping settles the default graph.");
        using(var cts=new CancellationTokenSource())
        {
            cts.Cancel(); bool cancelled=false;
            try { ForceGraphSimulation.Advance(new(),10,cts.Token); } catch(OperationCanceledException) { cancelled=true; }
            Check(cancelled,"Simulation cancellation.");
        }
        var state=Fractal3DCatalog.CreateDefaultState(Fractal3DKind.ForceGraph);
        state.ForceGraph=ForceGraphSimulation.Ready(new() { Selected=0,PathTarget=7 });
        state.ForceGraph=state.ForceGraph with { Checkpoint=[..state.ForceGraph.Particles],CheckpointStep=state.ForceGraph.Step };
        var store=new Fractal3DSaveStore(state.Kind); state.SaveName="graph-check";
        store.Save(state); var saved=store.Load().Single();
        Check(saved.ForceGraph.Particles.SequenceEqual(state.ForceGraph.Particles) && saved.ForceGraph.Checkpoint.SequenceEqual(state.ForceGraph.Checkpoint),"Save store retains exact graph and checkpoint.");
        var clone=state.Clone(); clone.ForceGraph.Particles[0]=default;
        Check(state.ForceGraph.Particles[0]!=default,"Scene clone isolates arrays.");
        EnsureWindowThemeStyles();
        var window=new Fractal3DWindow(state.Kind);
        try
        {
            window.LoadState(state);
            var editor=(ForceGraphEditor)window.FindName("GraphEditor");
            Check(editor.Visibility==Visibility.Visible && ((FrameworkElement)window.FindName("ShapeExpander")).Visibility==Visibility.Collapsed,"Dedicated graph panel.");
            Check(window.CaptureState("ui").ForceGraph.Particles.SequenceEqual(state.ForceGraph.Particles),"Window loads exact coordinates.");
            var field=(TextBox)editor.FindName("RepulsionBox"); field.Text="NaN"; NumericInput.CommitAll(window);
            Check(double.IsFinite(editor.Capture().Repulsion),"Numeric input recovers nonfinite values.");
            field.Text="999"; NumericInput.CommitAll(window); Check(editor.Capture().Repulsion==1,"Numeric input clamps visibly.");
            editor.Load(state.ForceGraph); await editor.AdvanceAsync(1);
            Check(editor.Capture().Step==state.ForceGraph.Step+1,"Single step advances exactly once.");
            editor.SelectVertex(2); editor.MoveVertex(2,new(.2f,.3f,.4f));
            Check(editor.Capture().Particles[2].Position==new Vector3(.2f,.3f,.4f),"Manual placement.");
            var pin=(Button)editor.FindName("PinButton"); pin.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(editor.Capture().Particles[2].Pinned,"Inspector pins selected vertex.");
            var pinGeometry=ForceGraphGeometry.Build(editor.Capture(),CancellationToken.None);
            Check(pinGeometry.Capsules.Length==(10+15+16)*3,"Pinned vertex has a visible collar.");
            ((Button)editor.FindName("RestoreButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(editor.Capture().Particles.SequenceEqual(state.ForceGraph.Checkpoint),"Checkpoint restores positions, velocities and pins.");
            var dimension=(Button)editor.FindName("DimensionButton"); dimension.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(editor.Capture().Flat && editor.Capture().Particles.All(p=>p.Z==0),"Explicit projection.");
            editor.Load(state.ForceGraph); editor.OnFrameDisplayed(editor.Capture());
            ((Button)editor.FindName("PlayButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await editor.AdvanceAsync(6); editor.Stop();
            Check(editor.Capture().Particles.SequenceEqual(state.ForceGraph.Particles),"Pause keeps displayed frame.");
            ((ComboBox)editor.FindName("GraphBox")).SelectedIndex=(int)KnownGraphKind.Grid;
            Check(editor.Capture().Particles.Length==64 && editor.Capture().Checkpoint.Length==0 && !editor.IsPlaying,"Graph switch resets topology snapshot and stops.");
        }
        finally { window.Close(); await System.Windows.Threading.Dispatcher.Yield(); }
        using var renderer=new Fractal3DRenderer();
        var probe=state.Clone(); probe.CameraYaw=probe.CameraPitch=probe.CameraRoll=0;
        probe.TargetX=probe.TargetY=probe.TargetZ=0; probe.CameraDistance=3;
        probe.ForceGraph=new() { VertexRadius=.05,Particles=Enumerable.Range(0,10).Select(i=>GraphParticle.At(i==0 ? Vector3.Zero : new(-2+i*.05f,2,0))).ToArray() };
        double depth=await renderer.ProbeDistanceAsync(probe,64,64,128,128,CancellationToken.None);
        Check(double.IsFinite(depth) && Math.Abs(depth-2.95)<.003,$"Independent sphere intersection: {depth} vs 2.95.");
        foreach(var kind in new[]{KnownGraphKind.Petersen,KnownGraphKind.Dodecahedron,KnownGraphKind.Grid})
        {
            var s=Fractal3DCatalog.GetPresets(Fractal3DKind.ForceGraph)[(int)kind].Clone();
            var image=await renderer.RenderAsync(s,480,360,null,CancellationToken.None);
            byte[] pixels=Pixels(image); Check(Enumerable.Range(0,pixels.Length/4).Select(i=>(pixels[i*4]<<16)|(pixels[i*4+1]<<8)|pixels[i*4+2]).Distinct().Count()>100,"GPU graph is not a blank frame.");
            WriteLSystemPng(Path.Combine(output,$"{kind}.png"),image);
            var moved=s.Clone(); moved.CameraYaw+=40;
            var cameraImage=await renderer.RenderAsync(moved,480,360,null,CancellationToken.None);
            Check(!pixels.SequenceEqual(Pixels(cameraImage)),"Camera changes graph view.");
            s.ForceGraph=s.ForceGraph with { Selected=0,PathTarget=3 };
            var selectionImage=await renderer.RenderAsync(s,480,360,null,CancellationToken.None);
            Check(!pixels.SequenceEqual(Pixels(selectionImage)),"Selection changes graph visualization.");
        }
        foreach(var entry in Fractal3DRenderer.GraphRasterEntries) Check(File.Exists(AppPaths.GetShaderCacheFile(entry.Key)),"Shared shader cache includes raster variant.");
        await VerifyLargeForceGraphsAsync(renderer,output);
        await VerifyGraphEditingAsync(renderer,output);
        VerifyGraphFiles();
        await VerifyGraphAnalysisAsync(args);
        await VerifyGraphLayoutsAsync(args);
        VerifyGraphGenerators();
        VerifyGraphProcedures();
        await VerifyGraphDirectedAsync(args);
        await VerifyGraphSelectionAsync(args);
        await VerifyGraphGlowAsync(args);
        await VerifyGraphPresetsAsync(args);
        Console.WriteLine("PASS (force-graph): topology, deterministic dynamics, pins, paths, exact continuation, UI, numeric input, GPU and cache.");
    }
}
