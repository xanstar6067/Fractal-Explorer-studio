using System.Windows;
using FractalExplorerWPF.Core.DoyleMath;
using FractalExplorerWPF.Models;
using Point = System.Windows.Point;

namespace FractalExplorerWPF.Views;

public partial class MathematicalLaboratoryWindow
{
    private bool IsDoyle => LaboratoryKind == MathematicalLaboratoryKind.DoyleSpirals;
    private (int Q, int P, DoyleCircleIndex Circle)? _doyleSelection;
    private (int Q, int P)? _displayedDoyleCounts;
    private bool _doyleClickPending;

    private void ConfigureDoyleControls()
    {
        ModeLabel.Text = "Окраска рукавов";
        ((FrameworkElement)TertiaryBox.Parent).Visibility = Visibility.Collapsed;
        ((FrameworkElement)ParameterBox.Parent).Visibility = Visibility.Collapsed;
        ShowGuidesCheck.Content = "Отмечать точки касания";
    }

    private void UpdateDoyleControls()
    {
        if (_doyleSelection is { } selection && ReadDoyleCounts() is { } counts
            && (selection.Q, selection.P) != counts)
            _doyleSelection = null;
    }

    private (int Q, int P)? ReadDoyleCounts() =>
        int.TryParse(PrimaryBox.Text, out int q) && int.TryParse(SecondaryBox.Text, out int p)
            && q is >= DoylePacking.MinQ and <= DoylePacking.MaxQ && p >= 1 && p <= q / 2 ? (q, p) : null;

    private DoyleCircleIndex? DoyleSelection(int q, int p) => _doyleSelection is { } selection
        && (selection.Q, selection.P) == (q, p) ? selection.Circle : null;

    internal bool PickDoyleCircle(Point screen)
    {
        if (!IsDoyle || ReadDoyleCounts() is not { } counts || _displayedDoyleCounts != counts) return false;
        double scale = Math.Min(CanvasHost.ActualWidth, CanvasHost.ActualHeight) * .5 * _zoom;
        if (!(scale > 0) || screen.X < 0 || screen.Y < 0
            || screen.X >= CanvasHost.ActualWidth || screen.Y >= CanvasHost.ActualHeight) return false;
        var (q, p) = counts;
        var circle = DoylePacking.Get(q, p).HitTest(ScreenToWorld(screen), 1 / scale);
        _doyleSelection = circle is { } selected ? (q, p, selected) : null;
        return true;
    }

    private bool WithinDoyleClick(Point point) =>
        Math.Abs(point.X - _pointerStart.X) < SystemParameters.MinimumHorizontalDragDistance &&
        Math.Abs(point.Y - _pointerStart.Y) < SystemParameters.MinimumVerticalDragDistance;
}
