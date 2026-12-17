using System.Numerics;

namespace FractalExplorerWPF.Models.Fractal3DModes;

internal sealed class TricomplexMode() : Fractal3DMode(Fractal3DKind.Tricomplex, new(
    "Трикомплексное множество Мандельброта", "Tricomplex Mandelbrot",
    "Сечение восьмимерного множества для z → z² + c. При выборе занятой оси координаты меняются местами.",
    "Fractal3DTricomplex", "tricomplex"))
{
    public override string ShapeHeader => "Сечение в восьми измерениях";
    public override double StripCostFactor => 3;

    protected override void ConfigureDefault(Fractal3DState state)
    {
        state.Tricomplex = new();
        state.Iterations = 32;
        state.CameraDistance = 3.45;
        state.CameraYaw = 12;
        state.CameraPitch = 9;
        state.TargetX = -0.5;
        state.MaxSteps = 224;
    }

    public override IReadOnlyList<Fractal3DState> CreatePresets() =>
    [
        Preset("Tetrabrot · 1, i₁, i₂", _ => { }),
        Slice("1, i₁, i₁i₂", 0, 1, 3),
        Slice("i₁, i₂, i₃", 1, 2, 4),
        Slice("i₁, i₂, i₁i₂", 1, 2, 3),
        Slice("i₁, i₂, i₁i₃", 1, 2, 5),
        Slice("i₁, i₁i₂, i₁i₃", 1, 3, 5),
        Slice("Airbrot · октаэдр", 0, 3, 5),
        Slice("Firebrot · тетраэдр", 3, 5, 6)
    ];

    private Fractal3DState Slice(string name, int x, int y, int z) => Preset(name, s =>
    {
        s.Tricomplex = new(x, y, z);
        s.TargetX = x == 0 ? -0.6 : 0;
        s.CameraYaw = 26;
        s.CameraPitch = 20;
        if (x == 3) s.CameraDistance = 2;
    });

    public override void Validate(Fractal3DState state) => state.Tricomplex?.Validate();

    protected override string ShapeSummary(Fractal3DState state) =>
        "Оси: " + string.Join(", ", (state.Tricomplex ?? new()).Axes.Select(i => TricomplexSlice.Names[i]));

    public override Fractal3DShapeConstants ShapeConstants(Fractal3DState state)
    {
        var s = state.Tricomplex ?? new();
        s.Validate();
        // Четыре комплексные проекции при i₂ = ±i₁, i₃ = ±i₁.
        Vector4 real = default, imag = default;
        foreach (var (axis, value) in s.FixedAxes.Zip(s.Offsets))
        {
            var v = (float)value;
            var u = new Vector4(v);
            var b = new Vector4(v, -v, v, -v);
            var c = new Vector4(v, v, -v, -v);
            var d = new Vector4(v, -v, -v, v);
            switch (axis)
            {
                case 0: real += u; break;
                case 1: imag += u; break;
                case 2: imag += b; break;
                case 3: real -= b; break;
                case 4: imag += c; break;
                case 5: real -= c; break;
                case 6: real -= d; break;
                case 7: imag -= d; break;
            }
        }
        bool realOnly = imag == Vector4.Zero && s.Axes.All(i => i is 0 or 3 or 5 or 6);
        return new(new(s.X, s.Y, s.Z), real, realOnly ? 1 : 0, imag);
    }
}
