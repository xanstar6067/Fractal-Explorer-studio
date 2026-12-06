using System.Numerics;
using System.Windows;
using System.Windows.Input;
using FractalExplorerWPF.Core.Rendering3D;
using FractalExplorerWPF.Core.Graphs;
using FractalExplorerWPF.Models;
using Point = System.Windows.Point;

namespace FractalExplorerWPF.Views;

public partial class Fractal3DWindow
{
    private Vector3 _graphGrab, _graphDragNormal, _graphDragOffset;
    private Point _graphDragStart;
    private bool _graphVertexMoved,_graphGroupDrag,_graphMarqueeActive,_graphMarqueeAdd;
    private Vector3 _graphLastTarget;
    private Point _graphMarqueeStart;
    private bool GraphOrbitActive => Kind==Fractal3DKind.ForceGraph && SelectedNavigationMode==Fractal3DNavigationMode.Cad;
    private bool GraphIsMoving => Kind==Fractal3DKind.ForceGraph && (GraphEditor.IsPlaying || GraphEditor.IsVisualPlaying || GraphEditor.DraggedVertex>=0);
    private void OnGraphFrameDisplayed(Fractal3DState state)
    {
        if(Kind!=Fractal3DKind.ForceGraph) return;
        var s=state.ForceGraph; GraphEditor.OnFrameDisplayed(s);
        GraphSelectionLabel.Visibility=Visibility.Collapsed;
        if(s.Selected<0) return;
        var p=s.Particles[s.Selected]; var pose=Fractal3DCamera.Pose(state);
        if(Vector3.Dot(p.Position-pose.Position,pose.Forward)<=0) return;
        var (x,y)=Fractal3DCamera.Project(pose,state.FieldOfView,p.Position,SavePreviewLayer.ActualWidth,SavePreviewLayer.ActualHeight);
        if(!double.IsFinite(x+y) || x<0 || y<0 || x>SavePreviewLayer.ActualWidth || y>SavePreviewLayer.ActualHeight) return;
        GraphSelectionText.Text=$"{KnownGraphs.Get(s).VertexLabel(s.Selected)}{(p.Pinned ? " · закреплена" : "")}";
        GraphSelectionLabel.Margin=new Thickness(Math.Max(0,x+10),Math.Max(0,y-18),0,0);
        GraphSelectionLabel.Visibility=Visibility.Visible;
    }
    private void Graph_OnChanged(object? sender,EventArgs e)
    {
        if(!_updatingUi && Kind==Fractal3DKind.ForceGraph) ScheduleRender(immediate:GraphIsMoving);
    }
    private void GraphColorMetric_OnChanged(object? sender,EventArgs e)
    {
        // Показатель вершины живёт в канале «Степень вершины» общего источника цвета; по умолчанию он совпадает со степенью.
        if(_updatingUi || Kind!=Fractal3DKind.ForceGraph) return;
        ColoringModeBox.SelectedIndex=(int)Fractal3DColoringMode.OrbitTrap;
    }
    private void GraphFit_OnRequested(object? sender,EventArgs e)
    {
        var s=GraphEditor.DisplayedOrCurrent;
        Vector3 center=GraphCenter(s);
        double radius=s.Particles.Max(p=>Vector3.Distance(p.Position,center))+s.VertexRadius;
        double aspect=Math.Max(1,SavePreviewLayer.ActualWidth)/Math.Max(1,SavePreviewLayer.ActualHeight);
        double halfAngle=Math.Atan(Math.Tan(_fieldOfView*Math.PI/360)*Math.Min(aspect,1));
        StopCameraMotion(); MoveCamera(Pose with { Target=center,Distance=Math.Max(.3,radius/Math.Sin(halfAngle)*1.1) });
        AfterCameraChanged();
    }
    private void GraphFocus_OnRequested(object? sender,EventArgs e)
    {
        int selected=GraphEditor.Capture().Selected; if(selected<0) return;
        var s=GraphEditor.DisplayedOrCurrent;
        StopCameraMotion(); MoveCamera(Pose with { Target=s.Particles[selected].Position }); AfterCameraChanged();
    }
    private static Vector3 GraphCenter(ForceGraphSettings s)
    {
        Vector3 lo=new(float.MaxValue),hi=new(float.MinValue);
        foreach(var p in s.Particles) { lo=Vector3.Min(lo,p.Position); hi=Vector3.Max(hi,p.Position); }
        return (lo+hi)*.5f;
    }
    private void GraphCenter_OnRequested(object? sender,RoutedEventArgs e)
    {
        StopCameraMotion(); MoveCamera(Pose with { Target=GraphCenter(GraphEditor.DisplayedOrCurrent) }); AfterCameraChanged();
    }
    private void GraphFront_OnRequested(object? sender,RoutedEventArgs e)
    {
        StopCameraMotion(); MoveCamera(Pose with { Orientation=Quaternion.Identity }); GraphFit_OnRequested(sender,e);
    }
    private void BeginGraphCameraDrag(MouseButton button,Point point,bool pan)
    {
        StopCameraMotion(); CanvasHost.Focus(); _pivot=Pose.Target;
        BeginDrag(pan ? DragMode.Pan : DragMode.Orbit,button,point,pan ? Cursors.SizeAll : Cursors.Hand);
    }
    private bool HandleGraphKeyDown(KeyEventArgs e)
    {
        if(!GraphOrbitActive || !CanvasHost.IsKeyboardFocusWithin || Keyboard.Modifiers!=ModifierKeys.None || GraphEditor.DraggedVertex>=0) return false;
        if(e.Key==Key.Escape) GraphEditor.ClearMarked();
        else if(e.Key==Key.Home) GraphFit_OnRequested(this,e);
        else if(e.Key==Key.F)
        {
            if(GraphEditor.Capture().Selected>=0) GraphFocus_OnRequested(this,e); else GraphCenter_OnRequested(this,e);
        }
        else return false;
        e.Handled=true; return true;
    }
    private bool TryGraphMouseDown(MouseButtonEventArgs e)
    {
        bool handled=HandleGraphPointerDown(e.GetPosition(SavePreviewLayer),Keyboard.Modifiers,e.ClickCount);
        if(handled) e.Handled=true;
        return handled;
    }
    internal bool HandleGraphPointerDown(Point point,ModifierKeys modifiers,int clickCount)
    {
        if(!GraphOrbitActive || IsInteracting || GraphEditor.DraggedVertex>=0) return false;
        if((modifiers & ModifierKeys.Alt)!=0)
        {
            BeginGraphCameraDrag(MouseButton.Left,point,pan:false); return true;
        }
        if(!TryCaptureState(out var state)) return false;
        state.ForceGraph=GraphEditor.DisplayedOrCurrent;
        var (x,y,w,h)=ToFramePixel(point);
        Vector3 origin=Fractal3DCamera.Position(state),ray=Fractal3DCamera.PixelRay(state,x,y,w,h);
        int hit=-1; float best=float.MaxValue;
        var scales=GraphAnalysis.SizeScales(state.ForceGraph,KnownGraphs.Get(state.ForceGraph));
        for(int i=0;i<state.ForceGraph.Particles.Length;i++)
        {
            Vector3 offset=origin-state.ForceGraph.Particles[i].Position;
            float radius=ForceGraphVisualData.Radius(state.ForceGraph,i,scales);
            float b=Vector3.Dot(offset,ray),c=offset.LengthSquared()-radius*radius,disc=b*b-c;
            if(disc<0) continue;
            float t=-b-MathF.Sqrt(disc); if(t<0) t=-b+MathF.Sqrt(disc);
            if(t>=0 && t<best) { best=t; hit=i; }
        }
        if(hit<0)
        {
            if((modifiers & ModifierKeys.Shift)!=0 && clickCount<2)
            {
                StopCameraMotion(); CanvasHost.Focus();
                _graphMarqueeActive=true; _graphMarqueeAdd=(modifiers & ModifierKeys.Control)!=0; _graphMarqueeStart=point;
                UpdateGraphMarquee(point); CanvasHost.CaptureMouse(); Mouse.OverrideCursor=Cursors.Cross;
                return true;
            }
            if(!GraphEditor.CanEditTopology || (modifiers & ModifierKeys.Control)==0)
            {
                if(clickCount>=2) GraphFit_OnRequested(this,EventArgs.Empty);
                else BeginGraphCameraDrag(MouseButton.Left,point,pan:false);
                return true;
            }
            Vector3 normal=state.ForceGraph.Flat ? Vector3.UnitZ : Pose.Forward;
            Vector3 plane=state.ForceGraph.Flat ? Vector3.Zero : Pose.Target;
            float denominator=Vector3.Dot(ray,normal);
            if(Math.Abs(denominator)<1e-5) return false;
            float distance=Vector3.Dot(plane-origin,normal)/denominator;
            if(distance<0) return false;
            StopCameraMotion(); CanvasHost.Focus();
            GraphEditor.AddVertexAt(origin+ray*distance);
            return true;
        }
        StopCameraMotion(); CanvasHost.Focus();
        if((modifiers & ModifierKeys.Control)!=0 && (modifiers & ModifierKeys.Shift)==0) { GraphEditor.ToggleMarked(hit); return true; }
        bool target=(modifiers & ModifierKeys.Shift)!=0;
        GraphEditor.SelectVertex(hit,target);
        if(!target && clickCount>=2) GraphFocus_OnRequested(this,EventArgs.Empty);
        else if(!target)
        {
            _graphDragStart=point; _graphVertexMoved=false;
            _graphGrab=state.ForceGraph.Particles[hit].Position;
            _graphDragNormal=state.ForceGraph.Flat ? Vector3.UnitZ : Pose.Forward;
            _graphDragOffset=Vector3.Zero; _graphLastTarget=_graphGrab; _graphGroupDrag=Array.BinarySearch(state.ForceGraph.Marked,hit)>=0;
            if(GraphDragPoint(origin,ray,out var grabbed)) _graphDragOffset=_graphGrab-grabbed;
            GraphEditor.DraggedVertex=hit;
            CanvasHost.CaptureMouse(); Mouse.OverrideCursor=Cursors.Hand;
        }
        return true;
    }
    private bool GraphDragPoint(Vector3 origin,Vector3 ray,out Vector3 point)
    {
        float denominator=Vector3.Dot(ray,_graphDragNormal);
        float distance=Vector3.Dot(_graphGrab-origin,_graphDragNormal)/denominator;
        point=origin+ray*distance;
        return Math.Abs(denominator)>1e-5 && distance>=0 && float.IsFinite(point.LengthSquared());
    }
    private bool TryGraphMouseMove(MouseEventArgs e)
    {
        bool handled=HandleGraphPointerMove(e.GetPosition(SavePreviewLayer),e.LeftButton==MouseButtonState.Pressed);
        if(handled) e.Handled=true;
        return handled;
    }
    internal bool HandleGraphPointerMove(Point cursor,bool leftPressed)
    {
        if(Kind==Fractal3DKind.ForceGraph && _graphMarqueeActive)
        {
            if(!leftPressed) { EndGraphMarquee(cursor,apply:false); return false; }
            UpdateGraphMarquee(cursor); return true;
        }
        if(Kind!=Fractal3DKind.ForceGraph || GraphEditor.DraggedVertex<0) return false;
        if(!leftPressed) { EndGraphDrag(); return false; }
        if(!_graphVertexMoved)
        {
            if(Math.Abs(cursor.X-_graphDragStart.X)<SystemParameters.MinimumHorizontalDragDistance &&
               Math.Abs(cursor.Y-_graphDragStart.Y)<SystemParameters.MinimumVerticalDragDistance)
                return true;
            _graphVertexMoved=true;
        }
        if(TryCaptureState(out var state))
        {
            var (x,y,w,h)=ToFramePixel(cursor);
            if(GraphDragPoint(Fractal3DCamera.Position(state),Fractal3DCamera.PixelRay(state,x,y,w,h),out var point))
            {
                var target=point+_graphDragOffset;
                if(!_graphGroupDrag) GraphEditor.MoveVertex(GraphEditor.DraggedVertex,target);
                else if(GraphEditor.MoveMarked(target-_graphLastTarget)) _graphLastTarget=target;
            }
        }
        return true;
    }
    private bool TryGraphMouseUp(MouseButtonEventArgs e)
    {
        if(Kind==Fractal3DKind.ForceGraph && _graphMarqueeActive && e.ChangedButton==MouseButton.Left)
        { EndGraphMarquee(e.GetPosition(SavePreviewLayer),apply:true); e.Handled=true; return true; }
        if(Kind!=Fractal3DKind.ForceGraph || GraphEditor.DraggedVertex<0 || e.ChangedButton!=MouseButton.Left) return false;
        EndGraphDrag(); e.Handled=true; return true;
    }
    private void UpdateGraphMarquee(Point cursor)
    {
        double w=SavePreviewLayer.ActualWidth,h=SavePreviewLayer.ActualHeight;
        double x0=Math.Clamp(Math.Min(_graphMarqueeStart.X,cursor.X),0,w),x1=Math.Clamp(Math.Max(_graphMarqueeStart.X,cursor.X),0,w);
        double y0=Math.Clamp(Math.Min(_graphMarqueeStart.Y,cursor.Y),0,h),y1=Math.Clamp(Math.Max(_graphMarqueeStart.Y,cursor.Y),0,h);
        GraphMarquee.Margin=new Thickness(x0,y0,0,0); GraphMarquee.Width=x1-x0; GraphMarquee.Height=y1-y0; GraphMarquee.Visibility=Visibility.Visible;
    }
    /// <summary>Завершает рамку: вершины, проекция которых внутри, становятся группой (Ctrl — добавляются к ней). Заслонение не учитывается.</summary>
    internal void EndGraphMarquee(Point cursor,bool apply)
    {
        _graphMarqueeActive=false; GraphMarquee.Visibility=Visibility.Collapsed; CanvasHost.ReleaseMouseCapture(); Mouse.OverrideCursor=null;
        if(!apply || !TryCaptureState(out var state)) return;
        state.ForceGraph=GraphEditor.DisplayedOrCurrent;
        double w=SavePreviewLayer.ActualWidth,h=SavePreviewLayer.ActualHeight; var pose=Fractal3DCamera.Pose(state);
        bool click=Math.Abs(cursor.X-_graphMarqueeStart.X)<SystemParameters.MinimumHorizontalDragDistance && Math.Abs(cursor.Y-_graphMarqueeStart.Y)<SystemParameters.MinimumVerticalDragDistance;
        if(click) { if(!_graphMarqueeAdd) GraphEditor.ClearMarked(); return; }
        var inside=GraphMarking.InRectangle(state.ForceGraph,p=>
        {
            if(Vector3.Dot(p-pose.Position,pose.Forward)<=0) return null;
            var (x,y)=Fractal3DCamera.Project(pose,state.FieldOfView,p,w,h); return (x,y);
        },_graphMarqueeStart.X,_graphMarqueeStart.Y,cursor.X,cursor.Y);
        GraphEditor.MarkVertices(inside,_graphMarqueeAdd);
    }
    private void EndGraphDrag()
    {
        _graphGroupDrag=false; GraphEditor.DraggedVertex=-1; CanvasHost.ReleaseMouseCapture(); Mouse.OverrideCursor=null;
        ScheduleRender(immediate:true);
    }
}
