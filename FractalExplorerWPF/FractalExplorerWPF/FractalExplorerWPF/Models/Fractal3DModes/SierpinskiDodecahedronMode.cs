using System.Numerics;
using Color = System.Windows.Media.Color;

namespace FractalExplorerWPF.Models.Fractal3DModes;

internal sealed class SierpinskiDodecahedronMode() : Fractal3DMode(Fractal3DKind.SierpinskiDodecahedron, new(
    "Додекаэдр Серпинского", "Додекаэдр Серпинского",
    "Правильный додекаэдр заменяется двадцатью уменьшенными копиями в вершинах. На каждом поколении правило повторяется.",
    "Fractal3DSierpinskiDodecahedron", "sierpinski-dodecahedron"))
{
    private const int MaxGeneration = 6;

    public override Fractal3DField IterationsField { get; } = new("Поколение (0–6)", "Поколение", 0, MaxGeneration, IsInteger: true);
    public override string ShapeHeader => "Рекурсивный додекаэдр";
    protected override bool HasOrbit => false;

    protected override void ConfigureDefault(Fractal3DState state)
    {
        state.Iterations = 3;
        state.CameraDistance = 4.65;
        state.CameraYaw = 8;
        state.CameraPitch = 51;
        state.FieldOfView = 46;
        state.MaxSteps = 224;
        state.Detail = .25;
        state.ShadingStyle = Fractal3DShadingStyle.Studio;
        state.SurfaceColor = Color.FromRgb(224, 164, 92);
        state.BackgroundTop = Color.FromRgb(20, 27, 47);
        state.BackgroundBottom = Color.FromRgb(5, 8, 18);
        state.LightYaw = -30;
        state.LightPitch = 48;
    }

    public override IReadOnlyList<Fractal3DState> CreatePresets() =>
    [
        Preset("Золотой ажур", _ => { }),
        Preset("Первое поколение · 20 копий", state =>
        {
            state.Iterations = 1;
            state.CameraYaw = 0;
            state.CameraPitch = 58;
            state.SurfaceColor = Color.FromRgb(119, 190, 211);
        }),
        Preset("Кружево крупным планом", state =>
        {
            state.Iterations = 4;
            state.TargetX = state.TargetY = state.TargetZ = (5 + Math.Sqrt(5)) / 10;
            state.CameraDistance = 1.45;
            state.CameraYaw = 43;
            state.CameraPitch = 32;
            state.ColoringMode = Fractal3DColoringMode.Height;
            state.Palette = Fractal3DPalettes.Get("Закат");
            state.ColorRepeat = Fractal3DColorRepeat.Clamp;
            state.ColorScale = .35;
            state.ColorOffset = .34;
        }),
        Preset("Правильный додекаэдр · поколение 0", state => state.Iterations = 0)
    ];

    public override void Validate(Fractal3DState state) =>
        state.Iterations = Math.Clamp(state.Iterations, 0, MaxGeneration);

    // ShapeA.y stores generation 0 as well. The shared March.w slot starts at 1.
    public override Fractal3DShapeConstants ShapeConstants(Fractal3DState state) =>
        new(new Vector3(MathF.Sqrt(3), state.Iterations, 0), Vector4.Zero, 0, Vector4.Zero);

    protected override string ShapeSummary(Fractal3DState state) => "20 копий на каждом уровне";
}
