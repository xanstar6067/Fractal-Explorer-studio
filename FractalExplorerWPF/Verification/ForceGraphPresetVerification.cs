using System.IO;
using System.Numerics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FractalExplorerWPF.Controls;
using FractalExplorerWPF.Core.Graphs;
using FractalExplorerWPF.Infrastructure;
using FractalExplorerWPF.Models;
using FractalExplorerWPF.Views;

internal static partial class Program
{
    private static async Task VerifyGraphPresetsAsync(string[] args)
    {
        string output=ReadOption(args,"--out") ?? Path.Combine(AppContext.BaseDirectory,"GraphPresetVerification");
        Directory.CreateDirectory(output); AppPaths.OverrideDataRoot(Path.Combine(output,"Data",Guid.NewGuid().ToString("N")));
        EnsureWindowThemeStyles();
        var scenes=ForceGraphPresetLibrary.CreatePresets();
        Check(scenes.Count==3 && scenes.Select(s=>s.SaveName).Distinct().Count()==3,"Three distinct prepared compositions.");
        var expected=scenes[0].ForceGraph.Particles[0]; var expectedColor=scenes[0].Palette!.Colors[0];
        scenes[0].ForceGraph.Particles[0]=default; scenes[0].Palette!.Colors[0]=Colors.Red;
        var fresh=ForceGraphPresetLibrary.CreatePresets();
        Check(fresh[0].ForceGraph.Particles[0]==expected && fresh[0].Palette!.Colors[0]==expectedColor,"The preset cache never exposes mutable scene arrays or palettes.");
        var fan=fresh.Single(s=>s.ForceGraph.Graph==KnownGraphKind.Custom);
        int originalId=fan.ForceGraph.CustomGraph!.Vertices[0].Id;
        fan.ForceGraph.CustomGraph.Vertices[0]=new(99999,"Changed");
        Check(ForceGraphPresetLibrary.CreatePresets().Single(s=>s.ForceGraph.Graph==KnownGraphKind.Custom).ForceGraph.CustomGraph!.Vertices[0].Id==originalId,
            "The custom showcase document is also cloned.");

        var window=new Fractal3DWindow(Fractal3DKind.ForceGraph);
        var other=new Fractal3DWindow(Fractal3DKind.Mandelbulb);
        try
        {
            Check(((FrameworkElement)window.FindName("PresetSelectorPanel")).Visibility==Visibility.Collapsed,"The duplicated ready-view menu is hidden for graphs.");
            Check(((FrameworkElement)other.FindName("PresetSelectorPanel")).Visibility==Visibility.Visible,"Other modes retain their ready-view menu.");
            Check(Fractal3DCatalog.Modes.Where(m=>m.Kind!=Fractal3DKind.ForceGraph).All(m=>m.ShowsPresetSelector),"The selector policy changes only for the graph mode.");
            var editor=(ForceGraphEditor)window.FindName("GraphEditor");
            var box=(ComboBox)editor.FindName("GraphBox");
            Check(box.Visibility==Visibility.Visible && box.Items.Count==Enum.GetValues<KnownGraphKind>().Length,"The single example/custom graph chooser stays available.");
            var store=new Fractal3DSaveStore(window.Kind);
            var manager=SaveManagerConfigurations.ForFractal3D(window,store);
            var compositions=manager.PointsOfInterest.Where(p=>p.ForceGraph.RenderStyle==GraphRenderStyle.Glow).ToArray();
            Check(compositions.Length==3 && compositions.Select(p=>p.SaveName).SequenceEqual(ForceGraphPresetLibrary.CreatePresets().Select(p=>p.SaveName)),
                "All compositions are offered by the actual save manager configuration.");
            foreach(var scene in compositions)
            {
                scene.ForceGraph.Validate();
                Check(scene.ForceGraph.Particles.Length>=1000 && scene.ForceGraph.Checkpoint.SequenceEqual(scene.ForceGraph.Particles),"A preset includes its complete layout and return checkpoint.");
                manager.LoadState(scene);
                var captured=window.CaptureState(scene.SaveName);
                Check(captured.ForceGraph.Particles.SequenceEqual(scene.ForceGraph.Particles) && captured.ForceGraph.Step==scene.ForceGraph.Step,
                    "Loading a prepared scene never recomputes or restarts its layout.");
                Check(captured.CameraDistance==scene.CameraDistance && Math.Abs(captured.CameraYaw-scene.CameraYaw)<1e-4 &&
                    Math.Abs(captured.CameraPitch-scene.CameraPitch)<1e-4 && Math.Abs(captured.TargetX-scene.TargetX)<1e-5,
                    "The prepared camera survives the window input fields.");
                Check(!editor.IsPlaying && !editor.IsVisualPlaying && captured.ForceGraph.RenderStyle==GraphRenderStyle.Glow,"Compositions open paused in their intended display style.");
                store.Save(captured);
                var saved=store.Load().Single(s=>s.SaveName==scene.SaveName);
                Check(saved.ForceGraph.Particles.SequenceEqual(scene.ForceGraph.Particles) && saved.ResolvePalette().Colors.SequenceEqual(scene.ResolvePalette().Colors),
                    "Prepared layouts and their palettes survive ordinary user-save serialization.");
                var continued=ForceGraphSimulation.Advance(saved.ForceGraph,1);
                Check(continued.Particles.SequenceEqual(ForceGraphSimulation.Advance(scene.ForceGraph,1).Particles),"Stored velocities give an exact first resumed simulation step.");
                var image=await manager.RenderPreviewAsync!(scene,960,675,CancellationToken.None,null);
                string slug=scene.ForceGraph.Graph==KnownGraphKind.Facebook ? "facebook" : scene.ForceGraph.Graph==KnownGraphKind.Custom ? "fans" : "clouds";
                WriteLSystemPng(Path.Combine(output,"preset-"+slug+".png"),image);
                Check(Pixels(image).Where((_,i)=>i%4!=3).Count(x=>x>50)>1500,"Save-manager previews show the prepared scene.");
            }
            manager.LoadState(compositions.Single(s => s.ForceGraph.Graph == KnownGraphKind.Custom));
            await VerifyFanPlaybackAsync(editor);

            var current=editor.Capture(); box.SelectedIndex=(int)KnownGraphKind.Cube;
            var switched=editor.Capture();
            Check(switched.Graph==KnownGraphKind.Cube && switched.RenderStyle==current.RenderStyle && switched.Repulsion==current.Repulsion,
                "The single graph chooser changes topology while preserving current forces and appearance.");

            window.LoadState(Fractal3DCatalog.CreateDefaultState(window.Kind));
            var root=(FrameworkElement)window.Content;
            root.Measure(new Size(1200,840)); root.Arrange(new Rect(0,0,1200,840)); root.UpdateLayout();
            var controls=(FrameworkElement)window.FindName("ControlsHost");
            var drawing=new DrawingVisual();
            using(var dc=drawing.RenderOpen()) dc.DrawRectangle(new VisualBrush(controls),null,new Rect(0,0,controls.ActualWidth,controls.ActualHeight));
            var panel=new RenderTargetBitmap((int)Math.Ceiling(controls.ActualWidth),420,96,96,PixelFormats.Pbgra32);
            panel.Render(drawing); WriteLSystemPng(Path.Combine(output,"single-graph-chooser.png"),panel);
        }
        finally { window.Close(); other.Close(); await System.Windows.Threading.Dispatcher.Yield(); }
        Console.WriteLine("PASS (force-graph presets): embedded prepared layouts, isolated clones, single chooser, save-manager previews, exact camera/save/continuation and checkpoint.");
    }

    private static async Task VerifyFanPlaybackAsync(ForceGraphEditor editor)
    {
        var play = (Button)editor.FindName("PlayButton");
        var start = editor.Capture();
        play.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await editor.AdvanceAsync(4);
        var exact = editor.Capture();
        Check(exact.Step == start.Step + 4 &&
            exact.Particles.SequenceEqual(ForceGraphSimulation.Advance(start, 4).Particles),
            "Live playback keeps the exact solver result.");

        int moving = Enumerable.Range(0, start.Particles.Length).MaxBy(i =>
            Vector3.DistanceSquared(start.Particles[i].Position, exact.Particles[i].Position));
        var from = start.Particles[moving].Position;
        var displacement = exact.Particles[moving].Position - from;
        float progress = 0;
        ForceGraphSettings? displayed = null;
        int intermediateFrames = 0;
        for (int i = 0; i < 3000 && intermediateFrames < 3; i++)
        {
            if (!editor.AdvanceLayoutPlayback(.002)) continue;
            var frame = editor.CaptureLayoutFrame(exact);
            float fraction = Vector3.Dot(frame.Particles[moving].Position - from, displacement) /
                displacement.LengthSquared();
            if (fraction >= 1) break;
            if (fraction == progress) continue;
            Check(fraction > progress && Vector3.Distance(frame.Particles[moving].Position,
                Vector3.Lerp(from, exact.Particles[moving].Position, fraction)) < 1e-5,
                "Successive sampled frames move along the calculated trajectory.");
            for (int pin = 0; pin < start.Particles.Length; pin++)
                if (start.Particles[pin].Pinned)
                    Check(frame.Particles[pin] == start.Particles[pin], "A fan hub stays fixed during interpolation.");
            displayed = frame;
            progress = fraction;
            intermediateFrames++;
        }
        Check(intermediateFrames == 3 && displayed is not null, "The fans show distinct positions between force batches.");
        editor.OnFrameDisplayed(displayed!);
        play.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var paused = editor.Capture();
        Check(!editor.IsPlaying && paused.Step == displayed!.Step && paused.Particles.SequenceEqual(displayed.Particles) &&
            paused.Checkpoint.SequenceEqual(start.Checkpoint), "Pause preserves the shown pose and the scene checkpoint.");
        await editor.AdvanceAsync(1);
        var stepped = editor.Capture();
        Check(stepped.Step == paused.Step + 1 &&
            stepped.Particles.SequenceEqual(ForceGraphSimulation.Advance(paused, 1).Particles) &&
            ReferenceEquals(editor.CaptureLayoutFrame(stepped), stepped),
            "Single-step resumes from the visible pose and shows the exact result.");

        play.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await editor.AdvanceAsync(2);
        editor.MoveVertex(moving, from);
        var moved = editor.Capture();
        Check(ReferenceEquals(editor.CaptureLayoutFrame(moved), moved),
            "Dragging a vertex shows its new position without replaying older samples.");
        editor.Load(start);
        Console.WriteLine("PASS (neon fans playback): intermediate positions, exact force steps, stationary hubs, pause and drag.");
    }
}
