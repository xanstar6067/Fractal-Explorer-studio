using System.Numerics;
using FractalExplorerWPF.Core.Rendering3D;
using Color = System.Windows.Media.Color;

namespace FractalExplorerWPF.Models.Fractal3DModes;

internal sealed class MiuraOrigamiMode() : Fractal3DMode(Fractal3DKind.MiuraOrigami, new(
    "Оригами 3D · Миура", "Оригами 3D · Миура",
    "Лист из жёстких параллелограммов. Проведите ползунок от плоской развёртки до компактной гармошки.",
    "Fractal3DMiuraOrigami", "miura-origami-3d"))
{
    internal const int DefaultFold = 77;

    internal override Fractal3DKind ShaderKind => Fractal3DKind.ParametricSurface;
    public override bool HasDedicatedShapeEditor => true;
    public override bool UsesIterations => false;
    public override bool UsesRayMarchQuality => false;
    public override int? StripPixelBudget => 32_000;

    protected override IReadOnlyDictionary<Fractal3DColoringMode, string> ReassignedColoring { get; } =
        new Dictionary<Fractal3DColoringMode, string> { [Fractal3DColoringMode.OrbitTrap] = "Бумага и сгибы" };

    protected override void ConfigureDefault(Fractal3DState state)
    {
        SetView(state, DefaultFold, 25, 39, 10.8);
        state.FieldOfView = 46;
        state.SurfaceColor = Color.FromRgb(245, 220, 172);
        state.Palette = new()
        {
            Name = "Бумага и чернила",
            Colors = [Color.FromRgb(140, 115, 93), Color.FromRgb(53, 91, 126),
                Color.FromRgb(185, 98, 75), state.SurfaceColor]
        };
        state.ColoringMode = Fractal3DColoringMode.OrbitTrap;
        state.ColorRepeat = Fractal3DColorRepeat.Clamp;
        state.ShadingStyle = Fractal3DShadingStyle.Studio;
        state.Ambient = .48;
        state.SoftShadows = false;
        state.Ssaa = 2;
    }

    public override IReadOnlyList<Fractal3DState> CreatePresets() =>
    [
        Preset("Бумажная гармошка", _ => { }),
        Preset("Плоская развёртка", state => SetView(state, 0, 6, 74, 12.6)),
        Preset("Компактный сгиб · сбоку", state => SetView(state, 100, 26, 22, 6.4))
    ];

    private static void SetView(Fractal3DState state, int percent, double yaw, double pitch, double distance)
    {
        state.MiuraFoldPercent = percent;
        state.CameraYaw = yaw;
        state.CameraPitch = pitch;
        state.CameraDistance = distance;
    }

    public override void Validate(Fractal3DState state) => state.MiuraFoldPercent = Fold(state);

    internal override object TriangleGeometryKey(Fractal3DState state) => Fold(state);

    internal override TriangleSurfaceMesh BuildTriangleSurface(Fractal3DState state, CancellationToken token) =>
        MiuraMesh.Build(Fold(state), token);

    public override Fractal3DShapeConstants ShapeConstants(Fractal3DState state) =>
        new(Vector3.Zero, Vector4.Zero, 0, Vector4.Zero);

    public override string Describe(Fractal3DState state, string prefix) =>
        $"{prefix} · Складывание: {Fold(state)}%\n" +
        $"Камера: азимут {state.CameraYaw:F1}°, наклон {state.CameraPitch:F1}°, расстояние {state.CameraDistance:G6}";

    private static int Fold(Fractal3DState state) => Math.Clamp(state.MiuraFoldPercent ?? DefaultFold, 0, 100);
}
