using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using FractalExplorerWPF.Core.Graphs;
using FractalExplorerWPF.Models;

namespace FractalExplorerWPF.Controls;

public partial class ForceGraphEditor
{
    private readonly DispatcherTimer _procedureTimer = new() { Interval = TimeSpan.FromMilliseconds(40) };
    private readonly Stopwatch _procedureClock = new();
    private double _procedureCarry;
    private int _procedureSteps;
    private bool IsProcedurePlaying => _procedureTimer.IsEnabled;

    private void InitializeProcedures()
    {
        ProcedureBox.ItemsSource = new[] { "— выключен —" }.Concat(GraphProcedures.All.Select(d => d.Name)).ToArray();
        ProcedureBox.SelectedIndex = 0;
        NumericInput.Integer(this, ProcStepBox, "Шаг алгоритма", () => 0, () => _procedureSteps, active: () => _state.Procedure != GraphProcedureKind.None, roundFractional: true);
        NumericInput.Integer(this, ProcSpeedBox, "Скорость воспроизведения", 1, 10000, active: () => _state.Procedure != GraphProcedureKind.None, roundFractional: true);
        ProcStepBox.PreviewKeyDown += (_, e) => { if (e.Key == Key.Enter) ApplyStepBox(); };
        ProcStepBox.LostKeyboardFocus += (_, _) => ApplyStepBox();
        _procedureTimer.Tick += (_, _) =>
        {
            double elapsed = _procedureClock.Elapsed.TotalSeconds; _procedureClock.Restart();
            if (Window.GetWindow(this)?.IsVisible != true) return;
            int.TryParse(ProcSpeedBox.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int speed);
            _procedureCarry += Math.Min(elapsed, .25) * Math.Max(1, speed);
            int whole = (int)_procedureCarry; if (whole < 1) return;
            _procedureCarry -= whole;
            if (!SetProcedureStep(_state.ProcedureStep + whole)) StopProcedure();
            else if (_state.ProcedureStep >= _procedureSteps) StopProcedure();
        };
        Unloaded += (_, _) => StopProcedure();
    }

    private void StopProcedure()
    {
        if (!_procedureTimer.IsEnabled) return;
        _procedureTimer.Stop(); _procedureClock.Reset(); _procedureCarry = 0; ProcPlayButton.Content = "▶▶";
    }

    private void ProcedureChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || ProcedureBox.SelectedIndex < 0) return;
        StopProcedure();
        var kind = (GraphProcedureKind)ProcedureBox.SelectedIndex;
        if (kind == _state.Procedure) return;
        _state = _state with { Procedure = kind, ProcedureStep = 0 }; _revision++; _workCancellation?.Cancel();
        Refresh(); SettingsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Переходит на шаг; возвращает false, если шаг не изменился.</summary>
    private bool SetProcedureStep(int step)
    {
        if (_state.Procedure == GraphProcedureKind.None) return false;
        step = Math.Clamp(step, 0, _procedureSteps);
        if (step == _state.ProcedureStep) return false;
        _state = _state with { ProcedureStep = step }; _revision++; _workCancellation?.Cancel();
        Refresh(); SettingsChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    private void ApplyStepBox()
    {
        if (_loading || _state.Procedure == GraphProcedureKind.None) return;
        if (int.TryParse(ProcStepBox.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int step)) SetProcedureStep(step);
    }

    private void ProcStartClicked(object sender, RoutedEventArgs e) { StopProcedure(); SetProcedureStep(0); }
    private void ProcBackClicked(object sender, RoutedEventArgs e) { StopProcedure(); SetProcedureStep(_state.ProcedureStep - 1); }
    private void ProcForwardClicked(object sender, RoutedEventArgs e) { StopProcedure(); SetProcedureStep(_state.ProcedureStep + 1); }
    private void ProcEndClicked(object sender, RoutedEventArgs e) { StopProcedure(); SetProcedureStep(_procedureSteps); }
    private void ProcStopClicked(object sender, RoutedEventArgs e) => ProcedureBox.SelectedIndex = 0;
    private void ProcPlayClicked(object sender, RoutedEventArgs e)
    {
        if (IsProcedurePlaying) { StopProcedure(); return; }
        NumericInput.CommitAll(this);
        if (_state.ProcedureStep >= _procedureSteps) SetProcedureStep(0);
        _procedureCarry = 0; _procedureClock.Restart(); _procedureTimer.Start(); ProcPlayButton.Content = "⏸";
    }

    private void RefreshProcedure(KnownGraph graph)
    {
        bool on = _state.Procedure != GraphProcedureKind.None;
        bool wasLoading = _loading; _loading = true;
        try { ProcedureBox.SelectedIndex = (int)_state.Procedure; }
        finally { _loading = wasLoading; }
        ProcedurePanel.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        ProcedureDescription.Text = on ? GraphProcedures.Definition(_state.Procedure).Description : "Выберите алгоритм: вершины и связи получат цвет и яркость по ходу вычисления.";
        if (!on) { _procedureSteps = 0; StopProcedure(); return; }
        var run = GraphProcedures.Get(_state, graph);
        _procedureSteps = run.StepCount;
        int step = Math.Min(_state.ProcedureStep, _procedureSteps);
        ProcStepLabel.Text = $"Шаг · 0–{_procedureSteps}";
        if (!ProcStepBox.IsKeyboardFocusWithin) ProcStepBox.Text = step.ToString(CultureInfo.InvariantCulture);
        ProcMessage.Text = run.Describe(step);
        var (waiting, current, done, result) = GraphProcedureRun.Counts(run.Frame(step));
        ProcStats.Text = $"Шаг {step} из {_procedureSteps} · ожидают: {waiting} · текущих: {current} · обработано: {done} · в результате: {result}\nИсточник: {graph.VertexLabel(run.Source)}" +
            (GraphProcedures.Definition(_state.Procedure).UsesTarget && run.Target >= 0 ? $" · цель: {graph.VertexLabel(run.Target)}" : "") + (run.Truncated ? "\nРасчёт прерван по пределу работы." : "");
        ProcBackButton.IsEnabled = ProcStartButton.IsEnabled = step > 0;
        ProcForwardButton.IsEnabled = ProcEndButton.IsEnabled = step < _procedureSteps;
    }
}
