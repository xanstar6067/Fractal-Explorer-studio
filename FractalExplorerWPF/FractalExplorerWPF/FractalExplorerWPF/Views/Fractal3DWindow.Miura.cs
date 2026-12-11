using FractalExplorerWPF.Models;

namespace FractalExplorerWPF.Views;

public partial class Fractal3DWindow
{
    private int? _displayedMiuraFold;

    private bool IsCurrentMiuraFrame(int? percent) => Kind != Fractal3DKind.MiuraOrigami || MiuraEditor.FoldPercent == percent;

    private void Miura_OnFoldChanged(object? sender, EventArgs e)
    {
        if (_updatingUi) return;
        _surfaceDistance = double.NaN;
        ScheduleRender(immediate: true);
    }
}
