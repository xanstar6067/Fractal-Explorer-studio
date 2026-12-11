using System.Windows;
using FractalExplorerWPF.Core.CoxeterMath;
using FractalExplorerWPF.Core.DoyleMath;
using FractalExplorerWPF.Core.Rendering3D;
using FractalExplorerWPF.Models;
using Point = System.Windows.Point;

namespace FractalExplorerWPF.Views;

public partial class Fractal3DWindow
{
    private (Fractal3DState State, Fractal3DPose Pose, int Width, int Height)? _displayedSphereFrame;
    private Point? _sphereClickStart;

    private bool IsDoyle3D => Kind == Fractal3DKind.DoyleSpirals3D;
    private bool IsCoxeterSpiral => Kind == Fractal3DKind.CoxeterSpiral;

    private bool IsCurrentSphereFrame(Fractal3DState? state) =>
        (!IsDoyle3D || state?.DoyleSpirals3D == Doyle3DEditor.Capture())
        && (!IsCoxeterSpiral || state is not null && state.CoxeterSelectedSphere == CoxeterEditor.Selected);

    private void Doyle3D_OnChanged(object? sender, EventArgs e)
    {
        if (_updatingUi) return;
        _surfaceDistance = double.NaN;
        ScheduleRender(immediate: true);
    }

    private void OnSphereFrameDisplayed(Fractal3DState state, int width, int height)
    {
        if (_mode.UsesSpherePicking)
            _displayedSphereFrame = (state, Fractal3DCamera.Pose(state), width, height);
    }

    private bool IsSphereClick(Point point)
    {
        if (_sphereClickStart is not Point start) return false;
        if (Math.Abs(point.X - start.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(point.Y - start.Y) < SystemParameters.MinimumVerticalDragDistance)
            return true;
        _sphereClickStart = null;
        return false;
    }

    internal bool PickSurfaceSphere(Point point)
    {
        if (_displayedSphereFrame is not { } shown) return false;
        double width = SavePreviewLayer.ActualWidth, height = SavePreviewLayer.ActualHeight;
        if (point.X < 0 || point.Y < 0 || point.X >= width || point.Y >= height) return false;
        var ray = Fractal3DCamera.PixelRay(shown.Pose, shown.State.FieldOfView, point.X * shown.Width / width,
            point.Y * shown.Height / height, shown.Width, shown.Height);
        if (IsDoyle3D && shown.State.DoyleSpirals3D is { } settings)
        {
            var current = Doyle3DEditor.Capture();
            if ((settings.Q, settings.P) != (current.Q, current.P)) return false;
            Doyle3DEditor.Select(new DoyleSpherePacking(settings).Pick(shown.Pose.Position, ray));
        }
        else if (IsCoxeterSpiral)
        {
            double distance = double.PositiveInfinity;
            int? index = null;
            foreach (var sphere in CoxeterSphereChain.Spheres(shown.State.CoxeterSelectedSphere))
            {
                double hit = SphereSurface.HitDistance(shown.Pose.Position, ray, sphere.Center, (float)sphere.Radius);
                if (hit >= distance) continue;
                distance = hit;
                index = sphere.Index;
            }
            int? selected = CoxeterSphereChain.NormalizeSelection(index);
            if (selected != CoxeterEditor.Selected)
            {
                CoxeterEditor.Load(selected);
                _surfaceDistance = double.NaN;
                ScheduleRender(immediate: true);
            }
        }
        return true;
    }
}
