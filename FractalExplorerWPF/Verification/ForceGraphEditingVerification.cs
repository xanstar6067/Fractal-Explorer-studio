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
    private static async Task VerifyGraphEditingAsync(Fractal3DRenderer renderer,string output)
    {
        var source=ForceGraphSimulation.Ready(new() { Selected=3,PathTarget=8 });
        var copy=GraphEditing.Copy(source);
        Check(copy.Graph==KnownGraphKind.Custom && copy.Particles.SequenceEqual(source.Particles) &&
            KnownGraphs.Get(copy).Edges.SequenceEqual(KnownGraphs.Get(source).Edges),"Editable copy retains layout and topology.");
        copy=copy with { Checkpoint=[..copy.Particles],CheckpointStep=copy.Step };
        var removed=GraphEditing.RemoveVertex(copy,3); removed.Validate();
        Check(copy.CustomGraph!.Vertices.Length==10 && removed.CustomGraph!.Vertices.Select(v=>v.Id).SequenceEqual(new[]{0,1,2,4,5,6,7,8,9}),"Deletion is immutable and preserves surviving IDs.");
        Check(removed.CustomGraph!.Edges.All(e=>e.Source!=3 && e.Target!=3) && removed.Selected==-1 && removed.PathTarget==7 && removed.Checkpoint.Length==0,"Deletion removes incidence, remaps selections, clears incompatible checkpoint.");
        Check(removed.Particles.SequenceEqual(copy.Particles.Where((_,i)=>i!=3)),"Surviving positions, velocities and pins stay exact.");
        var added=GraphEditing.AddVertex(removed,new(.3f,.6f,.2f)); added.Validate();
        Check(added.CustomGraph!.Vertices[^1].Id==10 && added.CustomGraph.NextId==11,"Deleted IDs are not reused.");
        var named=GraphEditing.Rename(added,"Моя сеть",added.Selected,"Центр",255);
        Check(named.CustomGraph!.Vertices[^1].Name=="Центр" && named.CustomGraph.Vertices[^1].Group==255 &&
            added.CustomGraph.Vertices[^1].Name!="Центр","Labels and group edit atomically.");
        var connected=GraphEditing.SetEdge(named,0,named.Selected,true);
        Check(ReferenceEquals(GraphEditing.SetEdge(connected,named.Selected,0,true),connected),"Reverse duplicate link is a no-op.");
        Check(KnownGraphs.Get(connected).ShortestPath(0,named.Selected).SequenceEqual(new[]{0,named.Selected}),"Custom stable IDs resolve to valid path indices.");
        var json=JsonSerializer.Deserialize<ForceGraphSettings>(JsonSerializer.Serialize(connected))!; json.Validate();
        Check(ForceGraphSimulation.Advance(json,7).Particles.SequenceEqual(ForceGraphSimulation.Advance(connected,7).Particles),"Custom JSON resumes exact dynamics.");
        var deep=connected.DeepClone(); deep.CustomGraph!.Vertices[0]=new(0,"Изменено"); deep.CustomGraph.Edges[0]=default;
        Check(connected.CustomGraph!.Vertices[0].Name!="Изменено" && connected.CustomGraph.Edges[0]!=default,"Scene cloning isolates custom topology arrays.");
        var scene=Fractal3DCatalog.CreateDefaultState(Fractal3DKind.ForceGraph);
        scene.ForceGraph=connected; scene.SaveName="custom-topology";
        var store=new Fractal3DSaveStore(scene.Kind); store.Save(scene);
        var loaded=store.Load().Single(s=>s.SaveName==scene.SaveName); loaded.ForceGraph.Validate();
        Check(loaded.ForceGraph.CustomGraph!.Vertices.SequenceEqual(connected.CustomGraph.Vertices) &&
            loaded.ForceGraph.CustomGraph.Edges.SequenceEqual(connected.CustomGraph.Edges),"Save manager stores names, IDs, groups and links.");
        var legacy=JsonSerializer.Deserialize<ForceGraphSettings>("{\"Graph\":0}")!; legacy.Validate();
        Check(legacy.CustomGraph is null && KnownGraphs.Get(legacy).Count==10,"Old saves keep original enum values and topology.");

        void Reject(Action action,string reason)
        { bool rejected=false; try { action(); } catch(ArgumentException) { rejected=true; } Check(rejected,reason); }
        Reject(()=>GraphEditing.SetEdge(named,0,0,true),"Self-loop rejected.");
        Reject(()=>GraphEditing.RemoveVertex(GraphEditing.New(source),0),"Last vertex protected.");
        Reject(()=>GraphEditing.Rename(named,"",0,"A",0),"Empty graph name rejected.");
        Reject(()=>new CustomGraphDocument { Vertices=[new(0,"A"),new(0,"B")] }.Validate(),"Duplicate stable IDs rejected.");
        Reject(()=>new CustomGraphDocument { Edges=[new(0,7)] }.Validate(),"Missing endpoint rejected.");
        Reject(()=>new CustomGraphDocument { NextId=2,Vertices=[new(0,"A"),new(1,"B")],Edges=[new(0,1),new(1,0)] }.Validate(),"Reverse duplicate on load rejected.");

        var editor=new ForceGraphEditor(); editor.Load(source);
        void Click(string name)=>((Button)editor.FindName(name)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Click("CopyGraphButton"); var shown=editor.Capture(); editor.OnFrameDisplayed(shown);
        Check(editor.CanEditTopology && ((StackPanel)editor.FindName("CustomGraphPanel")).Visibility==Visibility.Visible,"Copy opens the integrated topology editor.");
        ((TextBox)editor.FindName("GraphNameBox")).Text="Именованная сеть";
        ((TextBox)editor.FindName("VertexNameBox")).Text="Узел";
        ((TextBox)editor.FindName("VertexGroupBox")).Text="999";
        Click("ApplyLabelsButton");
        Check(editor.Capture().CustomGraph!.Name=="Именованная сеть" && editor.Capture().CustomGraph!.Vertices[3].Group==255,"Numeric input visibly clamps group before edit.");
        editor.SelectVertex(0);
        int missing=Enumerable.Range(1,9).First(i=>!KnownGraphs.Get(editor.Capture()).Neighbors[0].Contains(i));
        ((ComboBox)editor.FindName("EdgeTargetBox")).SelectedIndex=missing+1;
        Click("AddEdgeButton");
        Check(KnownGraphs.Get(editor.Capture()).Neighbors[0].Contains(missing) && ((Button)editor.FindName("DeleteEdgeButton")).IsEnabled,"Edge creation retains endpoint selection.");
        Click("DeleteEdgeButton"); Check(!KnownGraphs.Get(editor.Capture()).Neighbors[0].Contains(missing),"UI deletes selected link.");
        Click("PlayButton"); await editor.AdvanceAsync(1); Click("AddVertexButton");
        var edited=editor.Capture();
        Check(!editor.IsPlaying && edited.Particles.Length==11 && !editor.IsCurrentFrame(shown),"Structural edit pauses and rejects old rendered frames.");
        Click("UndoGraphButton"); Check(editor.Capture().Particles.Length==10,"Undo restores graph before structural edit.");
        Click("RedoGraphButton"); Check(editor.Capture().Particles.SequenceEqual(edited.Particles),"Redo restores exact edited layout.");
        Click("UndoGraphButton"); Click("NewGraphButton");
        Check(editor.Capture().Particles.Length==1 && !((Button)editor.FindName("RedoGraphButton")).IsEnabled,"New edit after undo clears redo; new graph starts with one vertex.");
        editor.AddVertexAt(new(.3f,.1f,0)); Check(editor.Capture().Particles[1].Position==new Vector3(.3f,.1f,0),"Canvas insertion uses supplied world point.");
        Click("DeleteVertexButton"); Click("UndoGraphButton");
        Check(editor.Capture().Particles.Length==2,"Vertex deletion can be undone.");
        editor.Load(connected); Check(!((Button)editor.FindName("UndoGraphButton")).IsEnabled,"External load starts fresh editor history.");
        ((Button)editor.FindName("DimensionButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        editor.AddVertexAt(new(.4f,.7f,5)); Check(editor.Capture().Particles[^1].Z==0,"Canvas insertion respects flat constraint.");
        editor.Stop();
        var preview=new Border { Padding=new Thickness(10), Background=System.Windows.Media.Brushes.DimGray,
            Child=new ScrollViewer { Content=editor,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled } };
        preview.Measure(new Size(400,900)); preview.Arrange(new Rect(0,0,400,900)); preview.UpdateLayout();
        var previewImage=new System.Windows.Media.Imaging.RenderTargetBitmap(400,900,96,96,System.Windows.Media.PixelFormats.Pbgra32);
        previewImage.Render(preview); previewImage.Freeze();
        WriteLSystemPng(Path.Combine(output,"custom-editor-panel.png"),previewImage);

        // Same particle count and positions, different connectivity/group: all GPU metadata must refresh.
        scene.ForceGraph=GraphEditing.New(source) with { Selected=-1 };
        scene.CameraYaw=scene.CameraPitch=scene.CameraRoll=0; scene.TargetX=scene.TargetY=scene.TargetZ=0; scene.CameraDistance=2;
        var singleton=await renderer.RenderAsync(scene,320,240,null,CancellationToken.None);
        WriteLSystemPng(Path.Combine(output,"custom-singleton.png"),singleton);
        scene.ForceGraph=GraphEditing.AddVertex(scene.ForceGraph,new(.6f,0,0)) with { Selected=-1 };
        var isolated=await renderer.RenderAsync(scene,320,240,null,CancellationToken.None);
        scene.ForceGraph=GraphEditing.SetEdge(scene.ForceGraph,0,1,true);
        var linked=await renderer.RenderAsync(scene,320,240,null,CancellationToken.None);
        WriteLSystemPng(Path.Combine(output,"custom-linked.png"),linked);
        Check(!Pixels(isolated).SequenceEqual(Pixels(linked)),"Edge insertion invalidates GPU metadata without particle changes.");
        scene.ColoringMode=Fractal3DColoringMode.CrossTrap;
        var ungrouped=await renderer.RenderAsync(scene,320,240,null,CancellationToken.None);
        scene.ForceGraph=GraphEditing.Rename(scene.ForceGraph,"Цвет групп",1,"Цель",7);
        var grouped=await renderer.RenderAsync(scene,320,240,null,CancellationToken.None);
        Check(!Pixels(ungrouped).SequenceEqual(Pixels(grouped)),"Group edit invalidates cached vertex metadata.");
        int uploads=renderer.GraphRasterUploads;
        var camera=scene.Clone(); camera.CameraYaw+=20;
        await renderer.RenderAsync(camera,320,240,null,CancellationToken.None);
        Check(renderer.GraphRasterUploads==uploads,"Cloning a custom graph for the camera reuses GPU buffers.");
        scene.ForceGraph=GraphEditing.New(source) with { Selected=-1,RenderStyle=GraphRenderStyle.Solid };
        await renderer.RenderAsync(scene,160,120,null,CancellationToken.None);
        Console.WriteLine("PASS (force-graph editor): stable IDs, atomic topology, undo/redo, labels/groups, legacy/custom saves, exact continuation and GPU invalidation.");
    }
}
