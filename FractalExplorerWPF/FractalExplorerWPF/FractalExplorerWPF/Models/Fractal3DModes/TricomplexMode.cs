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
        var origin = new double[8];
        foreach (var (axis, value) in s.FixedAxes.Zip(s.Offsets)) origin[axis] = value;
        var (real, imag) = Project(origin);
        var (rx, ix) = Direction(s.X);
        var (ry, iy) = Direction(s.Y);
        var (rz, iz) = Direction(s.Z);
        bool realOnly = imag == default && ix == default && iy == default && iz == default;
        // Норма каждой полной проекции равна 2. Для координатного среза достаточно √3.
        float scale = s.Angles.All(a => a % 90 == 0) ? 1 / MathF.Sqrt(3) : .5f;
        return new(new(scale, 0, 0), real, realOnly ? 1 : 0, imag)
        {
            Basis = new(rx, ry, rz, ix, iy, iz)
        };

        (Vector4, Vector4) Direction(int axis)
        {
            var v = new double[8];
            v[axis] = 1;
            return Project(v);
        }

        (Vector4, Vector4) Project(double[] v)
        {
            s.Rotate(v);
            // i₂ = ±i₁, i₃ = ±i₁.
            return (Combine(v[0], -v[3], -v[5], -v[6]), Combine(v[1], v[2], v[4], -v[7]));
        }

        static Vector4 Combine(double a, double b, double c, double d) =>
            new((float)(a+b+c+d), (float)(a-b+c-d), (float)(a+b-c-d), (float)(a-b-c+d));
    }
}
