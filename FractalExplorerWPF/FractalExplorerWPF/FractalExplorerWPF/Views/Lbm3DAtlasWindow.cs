using FractalExplorerWPF.Core.Rendering3D;
using FractalExplorerWPF.Models;

namespace FractalExplorerWPF.Views;

public sealed class Lbm3DAtlasWindow : GpuSimulationParameterAtlasWindow<Lbm3DSettings, Lbm3DField, Lbm3DVolume>
{
    private sealed record Parameter(string Name, decimal Min, decimal Max, decimal Width, double Original,
        Func<Lbm3DSettings, double, Lbm3DSettings> Set, string[]? Labels = null);

    private readonly Lbm3DSettings _start;
    private readonly List<Parameter> _parameters = [];

    public Lbm3DAtlasWindow(Fractal3DState source) : base(ValidateSource(source), new()
    {
        Get = state => state.Lbm,
        Set = (state, settings) => state.Lbm = settings,
        Create = (device, settings) => new Lbm3DGpuSimulation(device, settings),
        Field = settings => settings.Field,
        With = (settings, field, live) => settings with { Field = field, Live = live },
        FreezeInitialField = true
    })
    {
        _start = source.Lbm;
        bool obstacle = _start.Scene is Lbm3DScene.Sphere or Lbm3DScene.Cylinder or Lbm3DScene.Torus;
        if (obstacle)
            _parameters.Add(new("Скорость потока U", .02m, .09m, .04m, _start.Speed, (s, v) => s with { Speed = v }));
        _parameters.Add(new("Вязкость ν", .012m, .12m, .05m, _start.Viscosity, (s, v) => s with { Viscosity = v }));
        if (_start.CutAxis == 0 || !_start.PlaneOnly)
            _parameters.Add(new("Порог изоповерхности", .01m, 1, .4m, _start.Level, (s, v) => s with { Level = v }));
        if (_start.CutAxis > 0)
            _parameters.Add(new("Положение среза", -1, 1, 1, _start.CutPosition, (s, v) => s with { CutPosition = v }));
        _parameters.Add(new("Поле", 0, 3, 3, (int)_start.View, (s, v) => s with { View = (Lbm3DView)(int)v },
            ["Завихренность", "Скорость", "Перепад давления", "Дефицит скорости"]));

        string speedHint = obstacle
            ? "U меняет скорость потока на границах по X и масштаб окраски."
            : "В периодическом кубе начальная скорость U фиксирована.";
        Initialize3DAtlas("Атлас параметров · Гидродинамика LBM 3D",
            _parameters.Select(p => p.Name).ToArray(), _parameters.Select(p => (decimal)p.Original).ToArray(),
            $"{_start.SceneTitle} · {_start.Size}³ · D3Q19 · шаг {_start.Field?.Step ?? 0:N0}. " +
            $"Все варианты проходят одинаковое число шагов от одного снимка. {speedHint} " +
            "Поле, порог и срез влияют только на показ. Выбранный вариант откроется на паузе. " +
            "Кнопка «Вернуть предыдущий» восстановит исходный поток.");
        AddTrialSteps(64);
    }

    private static Fractal3DState ValidateSource(Fractal3DState source)
    {
        if (source.Kind != Fractal3DKind.Lbm3D || source.Lbm is null || source.Lbm.Live is not null)
            throw new ArgumentException("Для атласа нужен снимок LBM 3D или начальное состояние.");
        source.Lbm.Validate();
        return source;
    }

    protected override (decimal Minimum, decimal Maximum) ComponentBounds(int index) =>
        (_parameters[index].Min, _parameters[index].Max);
    protected override (decimal Minimum, decimal Maximum) AxisBounds(int index) => ComponentBounds(index);
    protected override decimal InitialRangeWidth(int index) => _parameters[index].Width;
    protected override bool IsIntegerComponent(int index) => _parameters[index].Labels != null;
    protected override string ComponentValueLabel(int index, decimal value, string format) =>
        _parameters[index].Labels is { } labels && value >= 0 && value < labels.Length && decimal.IsInteger(value)
            ? labels[(int)value] : base.ComponentValueLabel(index, value, format);
    protected override ParameterAtlasRange OverviewRange => new(
        _parameters[XAxisIndex].Min, _parameters[XAxisIndex].Max,
        _parameters[YAxisIndex].Min, _parameters[YAxisIndex].Max);
    protected override string PreviewStatus(int completed, int total, int iterations) =>
        $"{completed} / {total} · независимые прогоны D3Q19 на ГП";

    protected override void ApplyComponents(Fractal3DState state, decimal[] point)
    {
        var settings = state.Lbm;
        if (state.Kind != Fractal3DKind.Lbm3D || settings is null || settings.Scene != _start.Scene ||
            settings.Size != _start.Size || settings.CutAxis != _start.CutAxis || settings.PlaneOnly != _start.PlaneOnly ||
            point.Length != _parameters.Count)
            throw new ArgumentException("Проверьте сцену, сетку, срез и число параметров LBM 3D.");

        var result = _start;
        for (int i = 0; i < point.Length; i++)
        {
            var parameter = _parameters[i];
            decimal value = point[i];
            if (value < parameter.Min || value > parameter.Max || IsIntegerComponent(i) && !decimal.IsInteger(value))
                throw new ArgumentException($"Параметр «{parameter.Name}» вне диапазона.");
            if (value != (decimal)parameter.Original)
                result = parameter.Set(result, (double)value);
        }
        result.Validate();
        state.Lbm = result;
    }
}
