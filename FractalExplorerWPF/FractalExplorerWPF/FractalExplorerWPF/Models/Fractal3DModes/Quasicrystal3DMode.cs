using System.Numerics;
using FractalExplorerWPF.Core.Rendering3D;
using Color = System.Windows.Media.Color;

namespace FractalExplorerWPF.Models.Fractal3DModes;

internal sealed class Quasicrystal3DMode() : Fractal3DMode(Fractal3DKind.Quasicrystal3D, new(
    "Квазикристалл 3D", "Квазикристалл 3D · мозаика Амманна — Крамера — Нери",
    "Два золотых ромбоэдра заполняют пространство без периодической ячейки. Рассмотрите их общую грань, мозаику и её срезы.",
    "Fractal3DQuasicrystal", "quasicrystal-3d"))
{
    internal override Fractal3DKind ShaderKind => Fractal3DKind.ParametricSurface;
    public override bool HasDedicatedShapeEditor => true;
    public override bool UsesIterations => false;
    public override bool UsesRayMarchQuality => false;
    public override int? StripPixelBudget => 32_000;

    protected override IReadOnlyDictionary<Fractal3DColoringMode, string> ReassignedColoring { get; } =
        new Dictionary<Fractal3DColoringMode, string> { [Fractal3DColoringMode.OrbitTrap] = "По форме плитки" };

    protected override void ConfigureDefault(Fractal3DState state)
    {
        state.Quasicrystal3D = new();
        ConfigureView(state, state.Quasicrystal3D);
        state.FieldOfView = 48;
        state.Palette = new()
        {
            Name = "Лазурь и золото",
            Colors = [Color.FromRgb(15, 25, 38), Color.FromRgb(79, 181, 217), Color.FromRgb(127, 211, 236),
                Color.FromRgb(235, 169, 85), Color.FromRgb(255, 216, 139), Color.FromRgb(255, 235, 190)]
        };
        state.ColoringMode = Fractal3DColoringMode.OrbitTrap;
        state.ColorRepeat = Fractal3DColorRepeat.Clamp;
        state.ShadingStyle = Fractal3DShadingStyle.Studio;
        state.Ambient = .42;
        state.SoftShadows = false;
        state.Ssaa = 2;
    }

    public override IReadOnlyList<Fractal3DState> CreatePresets() =>
    [
        Preset("Объёмная мозаика", _ => { }),
        ViewPreset("Две плитки · раздвинуты", new(Quasicrystal3DView.Tiles, 76)),
        ViewPreset("Срез через центр", new(Quasicrystal3DView.Section))
    ];

    private Fractal3DState ViewPreset(string title, Quasicrystal3DSettings settings) => Preset(title, state =>
    {
        state.Quasicrystal3D = settings;
        ConfigureView(state, settings);
    });

    internal static void ConfigureView(Fractal3DState state, Quasicrystal3DSettings settings)
    {
        (state.CameraYaw, state.CameraPitch, state.CameraDistance) = (settings.View, settings.Axis) switch
        {
            (Quasicrystal3DView.Tiles, _) => (16, 48, 5.2),
            (Quasicrystal3DView.Section, Quasicrystal3DAxis.X) => (66, 23, 12.8),
            (Quasicrystal3DView.Section, Quasicrystal3DAxis.Y) => (34, 57, 12.8),
            (Quasicrystal3DView.Section, _) => (26, 22, 12.8),
            _ => (28, 23, 12.8)
        };
    }

    public override void Validate(Fractal3DState state) => state.Quasicrystal3D = Settings(state);

    internal override object TriangleGeometryKey(Fractal3DState state)
    {
        var settings = Settings(state);
        return settings.View == Quasicrystal3DView.Section ? settings with { GapPercent = 0 }
            : settings with { Axis = Quasicrystal3DAxis.Y, SectionPercent = 0 };
    }

    internal override TriangleSurfaceMesh BuildTriangleSurface(Fractal3DState state, CancellationToken token) =>
        QuasicrystalMesh.Build(Settings(state), token);

    public override Fractal3DShapeConstants ShapeConstants(Fractal3DState state) =>
        new(Vector3.Zero, Vector4.Zero, 0, Vector4.Zero);

    public override string Describe(Fractal3DState state, string prefix)
    {
        var settings = Settings(state);
        string parameter = settings.View == Quasicrystal3DView.Section
            ? $", вдоль {settings.Axis}: {settings.SectionPercent}%" : $" · Зазор: {settings.GapPercent}%";
        return $"{prefix} · {Quasicrystal3DSettings.Name(settings.View)}{parameter}\n" +
               $"Камера: азимут {state.CameraYaw:F1}°, наклон {state.CameraPitch:F1}°, расстояние {state.CameraDistance:G6}";
    }

    private static Quasicrystal3DSettings Settings(Fractal3DState state) => (state.Quasicrystal3D ?? new()).Normalize();
}
