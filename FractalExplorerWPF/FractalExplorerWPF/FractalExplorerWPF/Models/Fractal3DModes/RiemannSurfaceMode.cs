using System.Numerics;
using FractalExplorerWPF.Core.Rendering3D;

namespace FractalExplorerWPF.Models.Fractal3DModes;

internal sealed class RiemannSurfaceMode() : Fractal3DMode(Fractal3DKind.RiemannSurface, new(
    "Поверхности Римана", "Поверхности Римана · 3D",
    "В основании лежит комплексная плоскость z. Высота показывает проекцию значения w. Выберите один лист, чтобы рассмотреть ветвь функции.",
    "Fractal3DRiemannSurface", "riemann-surface"))
{
    internal override Fractal3DKind ShaderKind => Fractal3DKind.ParametricSurface;
    public override bool HasDedicatedShapeEditor => true;
    public override bool UsesIterations => false;
    public override bool UsesRayMarchQuality => false;
    internal override bool SupportsVolumeShading => false;
    public override int? StripPixelBudget => 32_000;

    protected override IReadOnlyDictionary<Fractal3DColoringMode, string> ReassignedColoring { get; } =
        new Dictionary<Fractal3DColoringMode, string>
        {
            [Fractal3DColoringMode.OrbitTrap] = "Вдоль листов",
            [Fractal3DColoringMode.CrossTrap] = "Поперёк листов"
        };

    protected override void ConfigureDefault(Fractal3DState state)
    {
        state.RiemannSurface = new();
        state.CameraDistance = 3.65;
        state.CameraYaw = 53;
        state.CameraPitch = 24;
        state.FieldOfView = 49;
        state.ShadingStyle = Fractal3DShadingStyle.Studio;
        state.ColoringMode = Fractal3DColoringMode.OrbitTrap;
        state.Palette = Fractal3DPalettes.Get("Спектр");
        state.ColorRepeat = Fractal3DColorRepeat.Cycle;
        state.Ambient = .25;
        state.EffectStrength = .28;
        state.SoftShadows = false;
        state.Ssaa = 2;
    }

    public override IReadOnlyList<Fractal3DState> CreatePresets() =>
    [
        Preset("Кубический корень · три листа", _ => { }),
        Preset("Квадратный корень · Re w", s =>
        {
            s.RiemannSurface = new(Sheets: 2, ProjectionDegrees: 0, ShowGrid: true);
            s.CameraYaw = -48;
            s.Palette = Fractal3DPalettes.Get("Медь и патина");
        }),
        Preset("Пятый корень · пять цветов", s =>
        {
            s.RiemannSurface = new(Sheets: 5, ProjectionDegrees: 18, HeightPercent: 95);
            s.Palette = s.ResolvePalette();
            s.Palette.Name = "Пять листов";
            s.Palette.IsBuiltIn = false;
            s.Palette.IsGradient = false;
            s.CameraDistance = 3.98;
            s.CameraPitch = 16;
        }),
        Preset("Логарифм · четыре витка", s =>
        {
            s.RiemannSurface = new(RiemannFunction.Logarithm, 4, ProjectionDegrees: 90);
            s.CameraYaw = -35;
            s.CameraDistance = 3.9;
            s.CameraPitch = 9;
            s.ColorRepeat = Fractal3DColorRepeat.Clamp;
        }),
        Preset("√(z² − 1) · ветвление в ±1", s =>
        {
            s.RiemannSurface = new(RiemannFunction.TwoBranchRoot, 2, ProjectionDegrees: 50);
            s.CameraYaw = 15;
            s.CameraPitch = 32;
        }),
        Preset("Арксинус · переходы через ±1", s =>
        {
            s.RiemannSurface = new(RiemannFunction.Arcsine, 3, ProjectionDegrees: 0, HeightPercent: 95, ShowGrid: true);
            s.CameraYaw = 20;
            s.CameraPitch = 18;
            s.ColorRepeat = Fractal3DColorRepeat.Clamp;
        })
    ];

    private static RiemannSurfaceSettings Settings(Fractal3DState state) => (state.RiemannSurface ?? new()).Normalize();

    public override void Validate(Fractal3DState state) => state.RiemannSurface = Settings(state);

    internal override object TriangleGeometryKey(Fractal3DState state) => Settings(state) with { ShowGrid = false };

    internal override TriangleSurfaceMesh BuildTriangleSurface(Fractal3DState state, CancellationToken token) =>
        RiemannSurfaceMesh.Build(Settings(state), token);

    public override Fractal3DShapeConstants ShapeConstants(Fractal3DState state)
    {
        var s = Settings(state);
        int lines = s.ShowGrid ? s.Sheets * Math.Max(2, 16 / s.Sheets) : 0;
        return new(Vector3.Zero, new Vector4(lines, 0, 0, 0), 0, Vector4.Zero);
    }

    public override string Describe(Fractal3DState state, string prefix)
    {
        var s = Settings(state);
        string selection = s.Sheet == 0 ? s.SheetName(0) : $"Лист {s.Sheet} из {s.Sheets}";
        return $"{prefix} · {RiemannSurfaceSettings.Name(s.Function)}\n{selection}\n" +
               $"Проекция: {s.ProjectionDegrees}° · Высота: {s.HeightPercent}% · Окраска: {ColoringModeName(state.ColoringMode)}";
    }
}
