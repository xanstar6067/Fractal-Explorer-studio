using System.Numerics;
using FractalExplorerWPF.Core.Rendering3D;
using Color = System.Windows.Media.Color;

namespace FractalExplorerWPF.Models.Fractal3DModes;

internal sealed class Spidron3DMode() : Fractal3DMode(Fractal3DKind.Spidron3D, new(
    "Спидроны 3D", "Спидроны 3D · спидрооктаэдр",
    "Восемь складчатых граней образуют спидрооктаэдр. Рассмотрите один блок, состыкуйте пару или соберите объёмную мозаику.",
    "Fractal3DSpidron", "spidron-3d"))
{
    internal override Fractal3DKind ShaderKind => Fractal3DKind.ParametricSurface;
    public override bool HasDedicatedShapeEditor => true;
    public override bool UsesIterations => false;
    public override bool UsesRayMarchQuality => false;
    public override int? StripPixelBudget => 32_000;

    protected override IReadOnlyDictionary<Fractal3DColoringMode, string> ReassignedColoring { get; } =
        new Dictionary<Fractal3DColoringMode, string>
        {
            [Fractal3DColoringMode.OrbitTrap] = "По блоку",
            [Fractal3DColoringMode.CrossTrap] = "По треугольникам"
        };

    protected override void ConfigureDefault(Fractal3DState state)
    {
        state.Spidron3D = new();
        state.CameraDistance = Spidron3DSettings.CameraDistance(Spidron3DLayout.Single);
        state.CameraYaw = 33;
        state.CameraPitch = 24;
        state.FieldOfView = 49;
        state.SurfaceColor = Color.FromRgb(106, 192, 188);
        state.Palette = Fractal3DPalettes.Get("Медь и патина");
        state.ColoringMode = Fractal3DColoringMode.OrbitTrap;
        state.ColorRepeat = Fractal3DColorRepeat.Clamp;
        state.ShadingStyle = Fractal3DShadingStyle.Studio;
        state.Ambient = .34;
        state.SoftShadows = false;
        state.Ssaa = 2;
    }

    public override IReadOnlyList<Fractal3DState> CreatePresets() =>
    [
        Preset("Один спидрооктаэдр", _ => { }),
        LayoutPreset("Два блока · стык крупным планом", Spidron3DLayout.Pair, 56, -42, 18),
        LayoutPreset("Восемь соседей · разнесённый вид", Spidron3DLayout.Neighbors, 35, 29, 23),
        LayoutPreset("Объёмная мозаика · собрана", Spidron3DLayout.Mosaic, 0, 35, 28)
    ];

    private Fractal3DState LayoutPreset(string title, Spidron3DLayout layout, int gap, double yaw, double pitch) =>
        Preset(title, state =>
        {
            state.Spidron3D = new(layout, gap);
            state.CameraDistance = Spidron3DSettings.CameraDistance(layout);
            state.CameraYaw = yaw;
            state.CameraPitch = pitch;
        });

    public override void Validate(Fractal3DState state) => state.Spidron3D = (state.Spidron3D ?? new()).Normalize();

    internal override object TriangleGeometryKey(Fractal3DState state)
    {
        var settings = state.Spidron3D ?? new();
        return settings.Layout == Spidron3DLayout.Single ? settings with { GapPercent = 0 } : settings;
    }

    internal override TriangleSurfaceMesh BuildTriangleSurface(Fractal3DState state, CancellationToken token) =>
        Spidron3DMesh.Build(state.Spidron3D ?? new(), token);

    public override Fractal3DShapeConstants ShapeConstants(Fractal3DState state) =>
        new(Vector3.Zero, Vector4.Zero, 0, Vector4.Zero);

    public override string Describe(Fractal3DState state, string prefix)
    {
        var settings = (state.Spidron3D ?? new()).Normalize();
        string gap = settings.Layout == Spidron3DLayout.Single ? "" : $" · Зазор: {settings.GapPercent}%";
        return $"{prefix} · {Spidron3DSettings.Name(settings.Layout)}{gap}\n" +
               $"Камера: азимут {state.CameraYaw:F1}°, наклон {state.CameraPitch:F1}°, расстояние {state.CameraDistance:G6}";
    }
}
