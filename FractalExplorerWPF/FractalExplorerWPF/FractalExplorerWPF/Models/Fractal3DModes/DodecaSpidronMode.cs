using System.Numerics;
using FractalExplorerWPF.Core.Rendering3D;
using Color = System.Windows.Media.Color;

namespace FractalExplorerWPF.Models.Fractal3DModes;

internal sealed class DodecaSpidronMode() : Fractal3DMode(Fractal3DKind.DodecaSpidron, new(
    "Додекаэдр из спидронов", "Додекаэдр из спидронов · 3D",
    "Замкнутая оболочка из двенадцати спиральных участков. Вращайте её и приближайте складки, чтобы рассмотреть последовательность треугольных поясов.",
    "Fractal3DDodecaSpidron", "dodeca-spidron"))
{
    internal override Fractal3DKind ShaderKind => Fractal3DKind.ParametricSurface;
    public override Fractal3DField IterationsField { get; } = new("Число поясов", "Число поясов", 1, 8, IsInteger: true);
    public override string ShapeHeader => "Спиральные складки";
    public override bool UsesRayMarchQuality => false;
    public override int? StripPixelBudget => 32_000;

    protected override IReadOnlyDictionary<Fractal3DColoringMode, string> ReassignedColoring { get; } =
        new Dictionary<Fractal3DColoringMode, string>
        {
            [Fractal3DColoringMode.OrbitTrap] = "По поясам",
            [Fractal3DColoringMode.CrossTrap] = "По треугольникам"
        };

    protected override void ConfigureDefault(Fractal3DState state)
    {
        state.Iterations = 6;
        state.CameraDistance = 3.75;
        state.CameraYaw = 20;
        state.CameraPitch = 24;
        state.FieldOfView = 49;
        state.SurfaceColor = Color.FromRgb(218, 154, 104);
        state.Palette = Fractal3DPalettes.Get("Медь и патина");
        state.ColorRepeat = Fractal3DColorRepeat.Clamp;
        state.ShadingStyle = Fractal3DShadingStyle.Studio;
        state.Ambient = .32;
        state.SoftShadows = false;
        state.Ssaa = 2;
    }

    public override IReadOnlyList<Fractal3DState> CreatePresets() =>
    [
        Preset("Медная оболочка", _ => { }),
        Preset("Контраст складок", state => state.ColoringMode = Fractal3DColoringMode.CrossTrap),
        Preset("Спираль крупным планом", state =>
        {
            Vector3 axis = DodecaSpidronMesh.FaceAxis;
            state.CameraYaw = 0;
            state.CameraPitch = Math.Asin(axis.Y) * 180 / Math.PI;
            state.CameraDistance = 2.85;
            state.FieldOfView = 48;
            state.Iterations = 8;
        })
    ];

    public override void Validate(Fractal3DState state) =>
        state.Iterations = Math.Clamp(state.Iterations, (int)IterationsField.Minimum, (int)IterationsField.Maximum);

    internal override object TriangleGeometryKey(Fractal3DState state) => state.Iterations;

    internal override TriangleSurfaceMesh BuildTriangleSurface(Fractal3DState state, CancellationToken token) =>
        DodecaSpidronMesh.Build(state.Iterations, token);

    public override Fractal3DShapeConstants ShapeConstants(Fractal3DState state) => default;

    public override string Describe(Fractal3DState state, string prefix) =>
        $"{prefix} · 12 спиральных участков · Поясов: {state.Iterations}\n" +
        $"Камера: азимут {state.CameraYaw:F1}°, наклон {state.CameraPitch:F1}°, расстояние {state.CameraDistance:G6}";
}
