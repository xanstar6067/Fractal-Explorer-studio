using System.IO;
using System.Numerics;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using FractalExplorerWPF.Controls;
using FractalExplorerWPF.Core.Rendering3D;
using FractalExplorerWPF.Infrastructure;
using FractalExplorerWPF.Models;
using FractalExplorerWPF.Views;

internal static partial class Program
{
    private static void VerifyForceGraphNavigation()
    {
        var start=new Fractal3DPose(Fractal3DCamera.Orientation(35,20,0),3,new(.4f,-.2f,.7f));
        var pose=start;
        for(int i=0;i<500;i++)
        {
            pose=ForceGraphCamera.Orbit(pose,1.3,Math.Sin(i*.1)*4);
            var angles=Fractal3DCamera.Angles(pose.Orientation);
            Check(pose.Target==start.Target && pose.Distance==start.Distance && Math.Abs(angles.Roll)<.001 && Math.Abs(angles.Pitch)<89.01,"Graph orbit keeps center, distance and world-up.");
            Check(float.IsFinite(pose.Position.LengthSquared()),"Graph orbit remains finite at poles.");
        }
        var upper=ForceGraphCamera.Orbit(start,0,1000);
        Check(Math.Abs(Fractal3DCamera.Angles(upper.Orientation).Pitch-89)<.01,"Graph orbit clamps before pole instead of flipping.");
        var pan=ForceGraphCamera.Pan(start,80,-30,45,600);
        var screen=Fractal3DCamera.Project(pan,45,start.Target,800,600);
        Check(Math.Abs(screen.X-480)<.001 && Math.Abs(screen.Y-270)<.001,"Graph pan follows pointer in the target plane.");
        double d=ForceGraphCamera.ZoomDistance(3,4,1.15,.045);
        Check(Math.Abs(ForceGraphCamera.ZoomDistance(d,-4,1.15,.045)-3)<1e-10,"Graph zoom is reversible.");
        Check(ForceGraphCamera.ZoomDistance(3,100000,1.15,.045)==.09 &&
            ForceGraphCamera.ZoomDistance(3,-100000,1.15,.045)==Fractal3DCamera.MaxDistance,"Extreme wheel input is bounded.");

        EnsureWindowThemeStyles();
        var state=Fractal3DCatalog.CreateDefaultState(Fractal3DKind.ForceGraph);
        state.CameraYaw=state.CameraPitch=state.CameraRoll=0; state.CameraDistance=3;
        state.TargetX=state.TargetY=state.TargetZ=0;
        state.AutoRotate=false; state.RotationInertia=false;
        state.ForceGraph=state.ForceGraph with { Selected=-1,Particles=Enumerable.Range(0,10).Select(i=>GraphParticle.At(i==0 ? Vector3.Zero : new(2+i*.1f,2,0))).ToArray() };
        var window=new Fractal3DWindow(state.Kind);
        try
        {
            window.LoadState(state);
            var root=(UIElement)window.Content; root.Measure(new Size(1400,900)); root.Arrange(new Rect(0,0,1400,900)); root.UpdateLayout();
            var layer=(FrameworkElement)window.FindName("SavePreviewLayer");
            var canvas=(FrameworkElement)window.FindName("CanvasHost");
            var editor=(ForceGraphEditor)window.FindName("GraphEditor");
            Check(((FrameworkElement)window.FindName("GraphNavigationBar")).Visibility==Visibility.Visible,"Graph camera toolbar is visible.");
            var middle=new Point(layer.ActualWidth/2,layer.ActualHeight/2);
            var background=new Point(layer.ActualWidth*.2,layer.ActualHeight*.8);
            const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
            var type=typeof(Fractal3DWindow);
            var poseProperty=type.GetProperty("Pose",flags)!;
            Fractal3DPose Pose()=>(Fractal3DPose)poseProperty.GetValue(window)!;
            string Drag()=>type.GetField("_drag",flags)!.GetValue(window)!.ToString()!;
            void Release(MouseButton button=MouseButton.Left)=>canvas.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,0,button) { RoutedEvent=UIElement.MouseUpEvent });
            void Click(string name)=>((Button)window.FindName(name)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var before=editor.Capture().Particles.ToArray();

            // A background miss must orbit even when surface probing is unavailable.
            type.GetField("_probeSupported",flags)!.SetValue(window,false);
            Check(window.HandleGraphPointerDown(background,ModifierKeys.None,1) && Drag()=="Orbit","Background starts immediate orbit without GPU picking.");
            type.GetMethod("ApplyRotation",flags)!.Invoke(window,[Vector3.Zero,25.0,12.0]);
            Check(Pose().Target==Vector3.Zero && Math.Abs(Pose().Distance-3)<1e-6,"Window orbit retains graph center.");
            Release(); Check(Drag()=="None","Orbit ends on release.");
            Check(editor.Capture().Particles.SequenceEqual(before),"Camera gestures leave graph positions and velocities unchanged.");

            window.LoadState(state);
            Check(window.HandleGraphPointerDown(middle,ModifierKeys.Alt,1) && Drag()=="Orbit" && editor.DraggedVertex==-1,"Alt orbits over a vertex instead of grabbing it."); Release();
            Check(window.HandleGraphPointerDown(middle,ModifierKeys.None,1) && editor.DraggedVertex==0,"Plain click still selects the visible vertex."); Release();
            Check(editor.DraggedVertex==-1 && editor.Capture().Selected==0,"Vertex capture ends cleanly.");
            window.HandleGraphPointerDown(middle,ModifierKeys.None,1);
            window.HandleGraphPointerMove(new(middle.X+1,middle.Y+1),true);
            Check(editor.Capture().Particles.SequenceEqual(before),"Click jitter does not move graph vertices.");
            window.HandleGraphPointerMove(new(middle.X+20,middle.Y),true);
            Check(editor.Capture().Particles[0].Position!=before[0].Position,"Vertex starts moving after the drag threshold."); Release();
            window.LoadState(state);
            Check(window.HandleGraphPointerDown(middle,ModifierKeys.Shift,1) && editor.Capture().PathTarget==0 && editor.DraggedVertex==-1,"Shift retains path selection.");

            // Zoom ignores fabricated surface hits and uses the same fixed orbit center.
            type.GetField("_hitKnown",flags)!.SetValue(window,true);
            type.GetField("_cursorHit",flags)!.SetValue(window,new Vector3(10,20,30));
            type.GetField("_hitPoint",flags)!.SetValue(window,background);
            type.GetField("_hitRevision",flags)!.SetValue(window,type.GetField("_viewRevision",flags)!.GetValue(window));
            var zoom=type.GetMethod("ZoomCamera",flags)!; var advance=type.GetMethod("AdvanceAnimation",flags)!;
            var center=Pose().Target;
            zoom.Invoke(window,[3,background]);
            for(int i=0;i<90;i++) advance.Invoke(window,[1.0/60]);
            Check(Pose().Target==center && Math.Abs(Pose().Distance-3/Math.Pow(1.15,3))<1e-5,"Zoom stays centered despite a surface hit away from the graph.");
            zoom.Invoke(window,[3,background]);
            var duringZoom=Pose(); window.HandleGraphPointerDown(background,ModifierKeys.Alt,1);
            Check(Pose()==duringZoom,"Starting orbit stops zoom at its current position without jumping."); Release();

            window.LoadState(state);
            canvas.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,0,MouseButton.Middle) { RoutedEvent=UIElement.MouseDownEvent });
            Check(Drag()=="Pan","Middle button pans instead of rolling the graph."); Release(MouseButton.Middle);
            canvas.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,0,MouseButton.Right) { RoutedEvent=UIElement.MouseRightButtonDownEvent });
            Check(Drag()=="Pan","Right button pans."); Release(MouseButton.Right);

            window.HandleGraphPointerDown(middle,ModifierKeys.None,2);
            Check(Pose().Target==before[0].Position && editor.DraggedVertex==-1,"Double click focuses the node without moving it.");
            Click("GraphFitViewButton"); var fitted=Pose();
            Check(fitted.Target!=Vector3.Zero && fitted.Distance>3,"Fit includes every graph vertex.");
            poseProperty.SetValue(window,fitted with { Target=new(8,7,6) }); Click("GraphCenterViewButton");
            Check(Pose().Target==fitted.Target && Pose().Distance==fitted.Distance,"Center restores pivot without changing scale.");
            Click("GraphFrontViewButton");
            Check(Math.Abs(Quaternion.Dot(Pose().Orientation,Quaternion.Identity))>.999999,"Front view aligns the graph plane without projecting particles.");
            Check(editor.Capture().Particles.SequenceEqual(before),"Framing and focusing never edit topology or layout.");

            var snapshot=window.CaptureState("graph-navigation");
            var restored=JsonSerializer.Deserialize<Fractal3DState>(JsonSerializer.Serialize(snapshot))!;
            window.LoadState(restored);
            Check((Pose().Target-Fractal3DCamera.Pose(snapshot).Target).Length()<1e-6,"Orbit center survives camera serialization.");
            var bar=(FrameworkElement)window.FindName("GraphNavigationBar"); bar.UpdateLayout();
            var image=new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Ceiling(bar.ActualWidth),(int)Math.Ceiling(bar.ActualHeight),96,96,System.Windows.Media.PixelFormats.Pbgra32);
            var visual=new System.Windows.Media.DrawingVisual();
            using(var drawing=visual.RenderOpen()) drawing.DrawRectangle(new System.Windows.Media.VisualBrush(bar),null,new Rect(0,0,bar.ActualWidth,bar.ActualHeight));
            image.Render(visual); image.Freeze();
            string output=Path.Combine(AppContext.BaseDirectory,"GraphNavigationVerification"); Directory.CreateDirectory(output);
            WriteLSystemPng(Path.Combine(output,"camera-toolbar.png"),image);
            ((ComboBox)window.FindName("NavigationModeBox")).SelectedIndex=1;
            Check(!window.HandleGraphPointerDown(middle,ModifierKeys.None,1) && ((FrameworkElement)window.FindName("GraphNavigationBar")).Visibility==Visibility.Collapsed,"Explicit game navigation remains available and hides orbit hints.");
        }
        finally { window.Close(); }
        Console.WriteLine("PASS (force-graph navigation): stable orbit, no roll/pole flips, pan, fixed-target zoom, gesture routing, focus/fit, graph immutability and saved camera.");
    }
}
