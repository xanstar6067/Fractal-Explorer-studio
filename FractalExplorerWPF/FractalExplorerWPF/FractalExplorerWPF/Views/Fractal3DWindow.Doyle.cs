using System.Windows;
using FractalExplorerWPF.Core.DoyleMath;
using FractalExplorerWPF.Core.Rendering3D;
using FractalExplorerWPF.Models;
using Point = System.Windows.Point;

namespace FractalExplorerWPF.Views;

public partial class Fractal3DWindow
{
    private (DoyleSpirals3DSettings Settings, Fractal3DPose Pose, double Fov, int Width, int Height)? _displayedDoyle;
    private Point? _doyleClickStart;

    private bool IsDoyle3D => Kind == Fractal3DKind.DoyleSpirals3D;

    private bool IsCurrentDoyleFrame(DoyleSpirals3DSettings? settings) =>
        !IsDoyle3D || settings == Doyle3DEditor.Capture();

    private void Doyle3D_OnChanged(object? sender, EventArgs e)
    {
        if (_updatingUi) return;
        _surfaceDistance = double.NaN;
        ScheduleRender(immediate: true);
    }

    private void OnDoyleFrameDisplayed(Fractal3DState state, int width, int height)
    {
        if (state.DoyleSpirals3D is { } settings)
            _displayedDoyle = (settings, Fractal3DCamera.Pose(state), state.FieldOfView, width, height);
    }

    private bool IsDoyleClick(Point point)
    {
        if (_doyleClickStart is not Point start) return false;
        if (Math.Abs(point.X - start.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(point.Y - start.Y) < SystemParameters.MinimumVerticalDragDistance)
            return true;
        _doyleClickStart = null;
        return false;
    }

    internal bool PickDoyleSphere(Point point)
    {
        if (!IsDoyle3D || _displayedDoyle is not { } shown) return false;
        var current = Doyle3DEditor.Capture();
        if ((shown.Settings.Q, shown.Settings.P) != (current.Q, current.P)) return false;
        double width = SavePreviewLayer.ActualWidth, height = SavePreviewLayer.ActualHeight;
        if (point.X < 0 || point.Y < 0 || point.X >= width || point.Y >= height) return false;
        var ray = Fractal3DCamera.PixelRay(shown.Pose, shown.Fov, point.X * shown.Width / width,
            point.Y * shown.Height / height, shown.Width, shown.Height);
        Doyle3DEditor.Select(new DoyleSpherePacking(shown.Settings).Pick(shown.Pose.Position, ray));
        return true;
    }
}
