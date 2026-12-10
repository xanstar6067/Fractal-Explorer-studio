using System.Numerics;

namespace FractalExplorerWPF.Models.Fractal3DModes;

internal sealed class JerusalemCubeMode() : Fractal3DMode(Fractal3DKind.JerusalemCube, new(
    "Иерусалимский куб", "Иерусалимский куб",
    "Восемь угловых кубиков и двенадцать кубиков на рёбрах образуют сквозные крестообразные тоннели.",
    "Fractal3DJerusalemCube", "jerusalem-cube"))
{
    public override Fractal3DField IterationsField { get; } = new("Поколение", "Поколение", 0, 5, IsInteger: true);
    protected override bool HasOrbit => false;

    protected override void ConfigureDefault(Fractal3DState state)
    {
        state.Iterations = 3;
        state.CameraDistance = 4.2;
        state.CameraYaw = 27;
        state.CameraPitch = 22;
        state.MaxSteps = 256;
        state.ColorRepeat = Fractal3DColorRepeat.Clamp;
    }

    public override IReadOnlyList<Fractal3DState> CreatePresets() =>
    [
        Preset("3 поколения — общий вид", _ => { }),
        Preset("1 поколение — сквозные кресты", state =>
        {
            state.Iterations = 1;
            state.CameraYaw = 0;
            state.CameraPitch = 0;
        }),
        Preset("5 поколений — мелкие детали", state => state.Iterations = 5)
    ];

    public override void Validate(Fractal3DState state) =>
        state.Iterations = Math.Clamp(state.Iterations, (int)IterationsField.Minimum, (int)IterationsField.Maximum);

    // В March.w общая трассировка хранит положительное число итераций.
    public override Fractal3DShapeConstants ShapeConstants(Fractal3DState state) =>
        new(new Vector3(state.Iterations, 0, 0), Vector4.Zero, 0, Vector4.Zero);

    protected override string ShapeSummary(Fractal3DState state) =>
        state.Iterations == 0 ? "Сплошной куб" : "8 угловых и 12 рёберных копий";
}
