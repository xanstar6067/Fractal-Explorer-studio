using FractalExplorerWPF.Core.Rendering3D;
using FractalExplorerWPF.Models;
using FractalExplorerWPF.Models.Fractal3DModes;

namespace FractalExplorerWPF.Views;

public partial class Fractal3DWindow
{
    private Quasicrystal3DSettings _previousQuasicrystal = new();
    private Quasicrystal3DSettings? _displayedQuasicrystal;

    private void LoadQuasicrystal(Quasicrystal3DSettings settings)
    {
        QuasicrystalEditor.Load(settings);
        _previousQuasicrystal = QuasicrystalEditor.Capture();
    }

    private bool IsCurrentQuasicrystalFrame(Quasicrystal3DSettings? settings) =>
        Kind != Fractal3DKind.Quasicrystal3D || QuasicrystalEditor.Capture() == settings;

    private void Quasicrystal_OnChanged(object? sender, EventArgs e)
    {
        if (_updatingUi) return;
        var settings = QuasicrystalEditor.Capture();
        bool frameView = settings.View != _previousQuasicrystal.View
            || (settings.View == Quasicrystal3DView.Section && settings.Axis != _previousQuasicrystal.Axis);
        _previousQuasicrystal = settings;
        _surfaceDistance = double.NaN;
        if (frameView)
        {
            StopCameraMotion();
            var view = new Fractal3DState();
            Quasicrystal3DMode.ConfigureView(view, settings);
            Pose = Fractal3DCamera.Pose(view);
            _updatingUi = true;
            SyncCameraBoxes();
            _updatingUi = false;
            UpdateCameraText();
        }
        ScheduleRender(immediate: true);
    }
}
