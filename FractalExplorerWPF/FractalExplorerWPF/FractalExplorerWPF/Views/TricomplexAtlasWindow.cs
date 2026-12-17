using FractalExplorerWPF.Models;

namespace FractalExplorerWPF.Views;

public sealed class TricomplexAtlasWindow : Fractal3DParameterAtlasWindow
{
    private readonly TricomplexSlice _slice;
    private readonly double[] _original;

    public TricomplexAtlasWindow(Fractal3DState source) : base(source)
    {
        if (source.Kind != Fractal3DKind.Tricomplex) throw new ArgumentException("Нужно трикомплексное сечение.");
        _slice = source.Tricomplex ?? new();
        _slice.Validate();
        _original = [.. _slice.Offsets, .. _slice.Angles];
        string[] names = [.. _slice.FixedAxes.Select(i => $"Сдвиг {TricomplexSlice.Names[i]}"),
            .. TricomplexSlice.Planes.Select((_, i) => TricomplexSlice.PlaneName(i) + ", °")];
        // Начинаем с двух наклонов, меняющих само сечение.
        int Tilt(int axis) => 5 + Array.FindIndex(TricomplexSlice.Planes, p =>
            p.I == axis && _slice.FixedAxes.Contains(p.J) || p.J == axis && _slice.FixedAxes.Contains(p.I));
        Initialize3DAtlas("Атлас параметров · Tricomplex Mandelbrot", names,
            _original.Select(v => (decimal)v).ToArray(),
            "Сравните два угла, смещения или их сочетание. Повороты применяются по порядку списка. " +
            "При больших сдвигах сечение может быть пустым. Камера и базовые оси сохраняются.",
            Tilt(_slice.X), Tilt(_slice.Y));
    }

    protected override (decimal Minimum, decimal Maximum) ComponentBounds(int index) =>
        index < 5 ? (-2m, 2m) : (-180m, 180m);
    protected override (decimal Minimum, decimal Maximum) AxisBounds(int index) => ComponentBounds(index);
    protected override decimal InitialRangeWidth(int index) => index < 5 ? .4m : 60m;
    protected override ParameterAtlasRange OverviewRange
    {
        get
        {
            var x = ComponentBounds(XAxisIndex);
            var y = ComponentBounds(YAxisIndex);
            return new(x.Minimum, x.Maximum, y.Minimum, y.Maximum);
        }
    }

    // Все 33 значения остаются в подсказке ячейки. Кнопки выбора должны быть видны без прокрутки.
    protected override string SelectionDescription(decimal[] point)
    {
        string Label(int i) => i < 5
            ? $"Сдвиг {TricomplexSlice.Names[_slice.FixedAxes.ElementAt(i)]} = {point[i]:G12}"
            : $"{TricomplexSlice.PlaneName(i - 5)} = {point[i]:G12}°";
        return $"{Label(XAxisIndex)}\n{Label(YAxisIndex)}";
    }

    protected override void ApplyComponents(Fractal3DState state, decimal[] point)
    {
        if (state.Kind != Fractal3DKind.Tricomplex || point.Length != _original.Length ||
            !(state.Tricomplex ?? new()).Axes.SequenceEqual(_slice.Axes))
            throw new ArgumentException("Оси сечения не соответствуют атласу.");
        var values = (double[])_original.Clone();
        for (int i = 0; i < point.Length; i++)
        {
            var bounds = ComponentBounds(i);
            if (point[i] < bounds.Minimum || point[i] > bounds.Maximum)
                throw new ArgumentOutOfRangeException(nameof(point));
            if (point[i] != (decimal)_original[i]) values[i] = (double)point[i];
        }
        state.Tricomplex = _slice.WithValues(values[..5], values[5..]);
    }
}
