using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using FractalExplorerWPF.Core.Quantum;
using FractalExplorerWPF.Models;

namespace FractalExplorerWPF.Controls;

public partial class SchrodingerEditor : UserControl
{
    private const int InitialTimelineMaximum = 400;
    private bool _syncing;
    internal event Action? Changed;
    internal event Action? TogglePlayback;
    internal event Action<long>? Seek;
    internal long Step { get; private set; }

    public SchrodingerEditor()
    {
        InitializeComponent();
        foreach (int n in SchrodingerSettings.GridSizes) GridSizeBox.Items.Add($"{n} × {n}");
        Timeline.Maximum = InitialTimelineMaximum;
    }

    internal void RegisterInput(FrameworkElement scope)
    {
        NumericInput.Real(scope, HeightBox, "Потенциал V₀", 0, 3, active: () => HeightBox.IsEnabled);
        NumericInput.Integer(scope, StepsPerFrameBox, "Шагов за кадр", 1, SchrodingerSettings.MaxStepsPerFrame);
    }

    internal void Load(SchrodingerSettings settings)
    {
        if (!SchrodingerSettings.GridSizes.Contains(settings.GridSize))
            throw new InvalidOperationException("Недопустимый размер сетки.");
        GridSizeBox.SelectedItem = $"{settings.GridSize} × {settings.GridSize}";
        BackendBox.SelectedIndex = settings.UseGpu ? 1 : 0;
        HeightBox.Text = settings.Height.ToString("R", CultureInfo.InvariantCulture);
        DisplayBox.SelectedIndex = (int)settings.Display;
        StepsPerFrameBox.Text = settings.StepsPerFrame.ToString(CultureInfo.InvariantCulture);
        SetStep(settings.Step, resetTimeline: true);
        ClearStatistics();
    }

    internal SchrodingerSettings Read()
    {
        double height = PanelFields.ReadDouble(HeightBox, "Потенциал V₀", 0, 3);
        return new(Step, height, (WaveDisplay)DisplayBox.SelectedIndex,
            SchrodingerSettings.GridSizes[GridSizeBox.SelectedIndex], BackendBox.SelectedIndex == 1,
            PanelFields.ReadInt(StepsPerFrameBox, "Шагов за кадр", 1, SchrodingerSettings.MaxStepsPerFrame));
    }

    internal void UpdateControls(QuantumPotential shape, bool playing)
    {
        HeightBox.IsEnabled = shape != QuantumPotential.Free;
        PlayButton.Content = playing ? "Пауза" : "Пуск";
        Legend.Text = (WaveDisplay)DisplayBox.SelectedIndex switch
        {
            WaveDisplay.Density => "Яркость показывает плотность относительно максимума в кадре.",
            WaveDisplay.Phase => "Цвет показывает фазу, яркость — относительную плотность.",
            _ => "Основной цвет — плюс, второй — минус. Яркость показывает модуль."
        };
    }

    internal void SetStep(long step, bool resetTimeline = false)
    {
        Step = Math.Max(0, step);
        _syncing = true;
        try
        {
            double maximum = resetTimeline ? InitialTimelineMaximum : Timeline.Maximum;
            Timeline.Maximum = Math.Max(maximum, Step);
            Timeline.Value = Step;
        }
        finally { _syncing = false; }
        TimeLabel.Text = $"t = {Step * SchrodingerSimulation.Dt:F1}";
        StepLabel.Text = $"Шаг {Step}";
        StepButton.IsEnabled = Step < long.MaxValue;
    }

    internal void ClearStatistics() => Statistics.Text = "Ожидание расчёта…";

    internal void Publish(SchrodingerSimulation simulation)
    {
        SetStep(simulation.Step);
        BackendBox.ToolTip = simulation.AdapterName ?? "Центральный процессор";
        Statistics.Text = $"Σ |ψ|² = {simulation.Probability:F6}   ·   P(x > 0) = {simulation.RightProbability:P1}\n" +
            $"⟨x⟩ = {simulation.MeanX:F2}   ·   ⟨y⟩ = {simulation.MeanY:F2}";
    }

    private void SettingsChanged(object sender, RoutedEventArgs e) => Changed?.Invoke();
    private void TimelineChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_syncing) Seek?.Invoke(e.NewValue >= (double)long.MaxValue ? long.MaxValue : (long)Math.Round(e.NewValue));
    }
    private void RewindClick(object sender, RoutedEventArgs e) => Seek?.Invoke(0);
    private void StepClick(object sender, RoutedEventArgs e) => Seek?.Invoke(Step + 1);
    private void PlayClick(object sender, RoutedEventArgs e) => TogglePlayback?.Invoke();
}
