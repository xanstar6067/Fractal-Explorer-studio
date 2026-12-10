using System.Numerics;
using FractalExplorerWPF.Models;

namespace FractalExplorerWPF.Views;

public partial class Fractal3DWindow
{
    private Spidron3DLayout _spidronLayout;
    private Spidron3DSettings? _displayedSpidron3D;

    private void LoadSpidron3D(Spidron3DSettings settings)
    {
        SpidronEditor.Load(settings);
        _spidronLayout = SpidronEditor.Capture().Layout;
    }

    private bool IsCurrentSpidronFrame(Spidron3DSettings? settings) =>
        Kind != Fractal3DKind.Spidron3D || SpidronEditor.Capture() == settings;

    private void Spidron3D_OnChanged(object? sender, EventArgs e)
    {
        if (_updatingUi) return;
        Spidron3DLayout layout = SpidronEditor.Capture().Layout;
        if (layout != _spidronLayout)
        {
            _spidronLayout = layout;
            StopCameraMotion();
            _surfaceDistance = double.NaN;
            Pose = Pose with { Target = Vector3.Zero, Distance = Spidron3DSettings.CameraDistance(layout) };
            _updatingUi = true;
            SyncCameraBoxes();
            _updatingUi = false;
            UpdateCameraText();
        }
        ScheduleRender(immediate: true);
    }
}
