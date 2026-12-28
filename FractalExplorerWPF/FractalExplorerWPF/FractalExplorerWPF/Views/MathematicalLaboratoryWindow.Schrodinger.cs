using System.Windows;
using FractalExplorerWPF.Controls;
using FractalExplorerWPF.Core.Quantum;
using FractalExplorerWPF.Models;

namespace FractalExplorerWPF.Views;

public partial class MathematicalLaboratoryWindow
{
    private bool _canProbe;

    private void UpdateWaveProbe(System.Windows.Point cursor)
    {
        LaboratoryPoint point = ScreenToWorld(cursor);
        if (_wave == null || !_canProbe || _panning || !CanvasHost.IsMouseOver ||
            Math.Abs(point.X) > 1 || Math.Abs(point.Y) > 1)
        {
            WaveProbe.Visibility = Visibility.Collapsed;
            return;
        }
        double radius = _wave.Radius;
        int x = (int)Math.Round(radius * (point.X + 1)), y = (int)Math.Round(radius * (point.Y + 1));
        int i = y * _wave.Size + x;
        var z = _wave.Wave[i];
        double density = z.Real * z.Real + z.Imaginary * z.Imaginary;
        string phase = density > 0 ? $"{z.Phase:F3} рад" : "—";
        WaveProbeText.Text = $"x = {(x - radius) * _wave.Spacing:G5}    y = {(y - radius) * _wave.Spacing:G5}    V = {_wave.Potential[i]:G4}\n|ψ|² = {density:G5}    arg ψ = {phase}";
        WaveProbe.VerticalAlignment = cursor.Y > CanvasHost.ActualHeight * .75
            ? VerticalAlignment.Top : VerticalAlignment.Bottom;
        WaveProbe.Visibility = Visibility.Visible;
    }

    private void ConfigureWave()
    {
        CanvasHost.MouseLeave += (_, _) => WaveProbe.Visibility = Visibility.Collapsed;
        ModeLabel.Text = "Опыт";
        WavePanel.Visibility = Visibility.Visible;
        _animationTimer.Interval = TimeSpan.FromMilliseconds(40);
        _renderTimer.Interval = TimeSpan.FromMilliseconds(90);
        WavePanel.Changed += () => Parameter_OnChanged(WavePanel, EventArgs.Empty);
        WavePanel.Seek += SeekWave;
        WavePanel.TogglePlayback += () =>
        {
            if (AnimateCheck.IsChecked == true)
            {
                PauseWave();
                return;
            }
            NumericInput.CommitAll(this);
            _renderTimer.Stop();
            _renderCts?.Cancel();
            if (WavePanel.Step == SchrodingerSimulation.LastStep) WavePanel.SetStep(0);
            AnimateCheck.IsChecked = true;
        };
    }

    private void UpdateWaveControls()
    {
        var shape = (QuantumPotential)ModeBox.SelectedIndex;
        WavePanel.UpdateControls(shape, AnimateCheck.IsChecked == true);
        TertiaryBox.IsEnabled = shape is not (QuantumPotential.Free or QuantumPotential.Oscillator);
        TertiaryLabel.Text = shape switch
        {
            QuantumPotential.Barrier => "Толщина барьера",
            QuantumPotential.Disk => "Радиус диска",
            QuantumPotential.SingleSlit or QuantumPotential.DoubleSlit => "Ширина щели",
            _ => "Размер преграды"
        };
        ShowGuidesCheck.Content = "Показать потенциал";
        ShowGuidesCheck.IsEnabled = shape != QuantumPotential.Free;
        FilledCheck.IsEnabled = true;
        FilledCheck.Content = "Усилить слабые волны";
    }

    private void SeekWave(int step)
    {
        PauseWave();
        NumericInput.CommitAll(this);
        WavePanel.SetStep(step);
        InvalidateWave();
        ScheduleRender();
    }

    private void InvalidateWave()
    {
        _canProbe = false;
        WaveProbe.Visibility = Visibility.Collapsed;
        WavePanel.ClearStatistics();
    }

    private void PauseWave()
    {
        if (AnimateCheck.IsChecked != true) return;
        _renderCts?.Cancel();
        AnimateCheck.IsChecked = false;
    }
}
