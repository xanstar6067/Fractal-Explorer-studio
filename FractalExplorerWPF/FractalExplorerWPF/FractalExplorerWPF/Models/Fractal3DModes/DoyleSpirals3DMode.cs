using System.Numerics;
using FractalExplorerWPF.Core.DoyleMath;
using FractalExplorerWPF.Core.Rendering3D;
using Color = System.Windows.Media.Color;

namespace FractalExplorerWPF.Models.Fractal3DModes;

internal sealed class DoyleSpirals3DMode() : Fractal3DMode(Fractal3DKind.DoyleSpirals3D, new(
    "Спирали Дойла 3D", "Спирали Дойла 3D",
    "Сферическая оболочка из касающихся шаров. Щёлкните по шару, чтобы выделить шесть его соседей.",
    "Fractal3DDoyleSpirals", "doyle-spirals-3d"))
{
    public override bool HasDedicatedShapeEditor => true;
    public override bool UsesIterations => false;
    public override bool UsesRayMarchQuality => false;
    internal override bool SupportsVolumeShading => false;
    public override int? StripPixelBudget => 32_000;

    protected override IReadOnlyDictionary<Fractal3DColoringMode, string> ReassignedColoring { get; } =
        new Dictionary<Fractal3DColoringMode, string> { [Fractal3DColoringMode.OrbitTrap] = "По рукавам" };

    protected override void ConfigureDefault(Fractal3DState state)
    {
        state.DoyleSpirals3D = DoyleSpirals3DSettings.Default;
        state.CameraYaw = 71;
        state.CameraPitch = 31;
        state.CameraDistance = 3.8;
        state.FieldOfView = 43;
        state.SurfaceColor = Color.FromRgb(80, 175, 169);
        state.Palette = new()
        {
            Name = "Лазурь и перламутр",
            Colors = [Color.FromRgb(45, 136, 148), Color.FromRgb(87, 206, 189),
                Color.FromRgb(137, 185, 225), Color.FromRgb(155, 117, 207), Color.FromRgb(66, 94, 163)]
        };
        state.ColoringMode = Fractal3DColoringMode.OrbitTrap;
        state.ColorRepeat = Fractal3DColorRepeat.Clamp;
        state.ShadingStyle = Fractal3DShadingStyle.Studio;
        state.Ambient = .42;
        state.SoftShadows = false;
        state.AmbientOcclusion = false;
        state.Ssaa = 2;
    }

    public override IReadOnlyList<Fractal3DState> CreatePresets() =>
    [
        Preset("Сферическая оболочка", _ => { }),
        Preset("Шесть касаний", state =>
        {
            state.DoyleSpirals3D = DoyleSpirals3DSettings.Default with { Selected = new DoyleCircleIndex(0, 0) };
            state.CameraYaw = 100;
            state.CameraPitch = 15;
            state.CameraRoll = 12;
        }),
        Preset("Частые рукава", state => state.DoyleSpirals3D = new(21, 8))
    ];

    public override void Validate(Fractal3DState state)
    {
        state.DoyleSpirals3D = (state.DoyleSpirals3D ?? DoyleSpirals3DSettings.Default).Normalize();
        if (state.ShadingStyle is Fractal3DShadingStyle.Glow or Fractal3DShadingStyle.Density)
            state.ShadingStyle = Fractal3DShadingStyle.Classic;
    }

    internal override object? SphereGeometryKey(Fractal3DState state) => state.DoyleSpirals3D;

    internal override SphereSurface[] BuildSphereSurface(Fractal3DState state)
    {
        var settings = state.DoyleSpirals3D ?? DoyleSpirals3DSettings.Default;
        var packing = new DoyleSpherePacking(settings);
        return packing.Spheres.Select(sphere =>
        {
            var (arm, count) = packing.Planar.ArmColor(sphere.Index, mode: 1);
            int selection = sphere.Index == settings.Selected ? 2 : packing.Neighbors.Contains(sphere.Index) ? 1 : 0;
            return new SphereSurface(new Vector4(sphere.Center, (float)sphere.Radius), arm / (float)(count - 1), selection);
        }).ToArray();
    }

    public override Fractal3DShapeConstants ShapeConstants(Fractal3DState state) =>
        new(new Vector3(0, state.DoyleSpirals3D?.Selected is null ? 0 : 1, 0), Vector4.Zero, 0, Vector4.Zero);

    public override string Describe(Fractal3DState state, string prefix)
    {
        var settings = (state.DoyleSpirals3D ?? DoyleSpirals3DSettings.Default).Normalize();
        return $"{prefix} · Рукава Q = {settings.Q}, P = {settings.P}\n" +
            $"Камера: азимут {state.CameraYaw:F1}°, наклон {state.CameraPitch:F1}°, расстояние {state.CameraDistance:G6}";
    }
}
