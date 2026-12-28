using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FractalExplorerWPF.Controls;
using FractalExplorerWPF.Core.Rendering;
using FractalExplorerWPF.Models;

namespace FractalExplorerWPF.Views;

public sealed class LbmAtlasWindow : ParameterAtlasWindow
{
    private readonly LbmState _start;
    private int PreviewWidth => Math.Min(_start.GridWidth, 432);
    private readonly LbmExecution _execution = new();
    private LbmBackend Backend => _execution.Failure is null ? _start.Backend : LbmBackend.Cpu;

    protected override void ReleaseRenderResources() => _execution.Dispose();

    public LbmAtlasWindow(LbmState source)
    {
        // Отделяем массивы от владельца и проверяем снимок до запуска рабочих задач.
        _start = new LbmSimulation(source).Capture(source.Speed, source.Viscosity, source.View) with { Backend = source.Backend };
        InitializeAtlas("Атлас параметров · Гидродинамика LBM 2D",
            ["Скорость на входе", "Вязкость ν", "Поле"],
            [(decimal)source.Speed, (decimal)source.Viscosity, (int)source.View],
            $"D2Q9 · {source.GridWidth} × {source.GridWidth / 2} · шаг {source.Step:N0}. Все варианты стартуют с одними и теми же стенками, потоком и красителем. " +
            "Поле меняет только отображение. 0 — завихренность, 1 — скорость, 2 — давление, 3 — краситель. " +
            "Выбранный поток откроется на паузе.");
        GridSizeBox.SelectedIndex = 0;
        AddTrialSteps(120);
    }

    protected override (decimal Minimum, decimal Maximum) ComponentBounds(int index) =>
        index == 2 ? (0m, 3m) : (.01m, .1m);
    protected override (decimal Minimum, decimal Maximum) AxisBounds(int index) => ComponentBounds(index);
    protected override decimal InitialRangeWidth(int index) => index == 2 ? 3 : .06m;
    protected override bool IsIntegerComponent(int index) => index == 2;
    protected override ParameterAtlasRange OverviewRange
    {
        get
        {
            var x = AxisBounds(XAxisIndex);
            var y = AxisBounds(YAxisIndex);
            return new(x.Minimum, x.Maximum, y.Minimum, y.Maximum);
        }
    }

    protected override string ComponentValueLabel(int index, decimal value, string format) =>
        index == 2 ? value switch
        {
            0 => "Завихренность",
            1 => "Скорость",
            2 => "Давление",
            3 => "Краситель",
            _ => throw new ArgumentOutOfRangeException(nameof(value))
        } : base.ComponentValueLabel(index, value, format);

    protected override string PreviewStatus(int completed, int total, int iterations) =>
        $"{completed} / {total} · D2Q9 · {(_execution.Failure != null ? "ГП недоступен, расчёт на ЦП" : Backend == LbmBackend.Gpu ? "ГП" : "ЦП")}";

    protected override string? UnavailableSampleError(Exception error) =>
        error is InvalidOperationException ? error.Message : null;

    private (LbmSimulation Flow, float Speed, float Viscosity, LbmView View) RunTrial(
        decimal[] point, int steps, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();

        float speed = point[0] == (decimal)_start.Speed ? _start.Speed : (float)point[0];
        float viscosity = point[1] == (decimal)_start.Viscosity ? _start.Viscosity : (float)point[1];
        var flow = new LbmSimulation(_start);
        _execution.Advance(flow, Backend, steps, speed, viscosity, token);
        return (flow, speed, viscosity, (LbmView)(int)point[2]);
    }

    protected override Func<decimal[], CancellationToken, byte[]> CreateRenderSnapshot()
    {
        int steps = TrialSteps;
        return (point, token) =>
        {
            var trial = RunTrial(point, steps, token);
            var pixels = new int[PreviewWidth * PreviewWidth / 2];
            LbmRenderer.Draw(trial.Flow, trial.View, pixels, PreviewWidth);
            return MemoryMarshal.AsBytes(pixels.AsSpan()).ToArray();
        };
    }

    protected override BitmapSource CreatePreviewBitmap(byte[] pixels) =>
        BitmapSource.Create(PreviewWidth, PreviewWidth / 2, 96, 96, PixelFormats.Bgr32,
            null, pixels, PreviewWidth * sizeof(int));

    internal Task<LbmState> PrepareSelectionAsync()
    {
        NumericInput.CommitAll(this);
        var point = SelectedComponents;
        int steps = TrialSteps;
        return RunExclusiveAsync("Повторяем выбранный прогон D2Q9…", token => Task.Run(() =>
        {
            var trial = RunTrial(point, steps, token);
            return trial.Flow.Capture(trial.Speed, trial.Viscosity, trial.View) with { Backend = Backend };
        }, token));
    }
}
