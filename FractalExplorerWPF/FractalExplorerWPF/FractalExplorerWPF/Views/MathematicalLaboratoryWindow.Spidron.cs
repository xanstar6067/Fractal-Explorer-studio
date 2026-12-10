using System.Windows;
using FractalExplorerWPF.Models;

namespace FractalExplorerWPF.Views;

public partial class MathematicalLaboratoryWindow
{
    private bool IsSpidron => LaboratoryKind == MathematicalLaboratoryKind.Spidron;

    private void ConfigureSpidronControls()
    {
        _animationTimer.Interval = TimeSpan.FromMilliseconds(36);
        _renderTimer.Interval = TimeSpan.FromMilliseconds(38);
        SpidronFoldSlider.Visibility = Visibility.Visible;
        AnimateCheck.Content = "Воспроизводить складывание";
        RotationLabel.Text = "Азимут, °";
    }

    private void UpdateSpidronControls()
    {
        SecondaryBox.IsEnabled = ModeBox.SelectedIndex != 1;
        ShowGuidesCheck.Content = "Показывать линии сгиба";
        FilledCheck.Content = "Заливка граней";
        if (ReadDouble(ParameterBox.Text, out double fold) && double.IsFinite(fold))
            SpidronFoldSlider.Value = Math.Clamp(fold, 0, 100);
    }

    private void SpidronFoldSlider_OnValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsSpidron || _syncing || AnimateCheck is null) return;
        if (ReadDouble(ParameterBox.Text, out double fold) && Math.Clamp(fold, 0, 100) == e.NewValue) return;

        PauseSpidron();
        _syncing = true;
        try { ParameterBox.Text = Format(e.NewValue); }
        finally { _syncing = false; }
        if (IsLoaded)
        {
            _renderTimer.Stop();
            _ = RenderAsync();
        }
    }

    private void PauseSpidron()
    {
        if (AnimateCheck.IsChecked == true) AnimateCheck.IsChecked = false;
    }

    private void AdvanceSpidron()
    {
        double direction = _phase < 0 ? -1 : 1;
        double next = SpidronFoldSlider.Value + direction;
        if (next >= 100 || next <= 0) _phase = -direction;
        next = Math.Clamp(next, 0, 100);
        ParameterBox.Text = Format(next);
        SpidronFoldSlider.Value = next;
    }
}
