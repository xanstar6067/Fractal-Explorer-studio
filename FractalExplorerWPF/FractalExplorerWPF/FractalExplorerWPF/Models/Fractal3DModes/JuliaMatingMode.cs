using FractalExplorerWPF.Core;
using Color = System.Windows.Media.Color;

namespace FractalExplorerWPF.Models.Fractal3DModes;

internal sealed class JuliaMatingMode() : Fractal3DMode(Fractal3DKind.JuliaMating, new(
    "Склейка множеств Жюлиа", "Julia Mating · сфера Римана",
    "Выберите две константы для z² + C. Сдвигайте ползунок, чтобы увидеть, как две области переплетаются на сфере.",
    "Fractal3DJuliaMating", "julia-mating"))
{
    public override string ShapeHeader => "Медленная склейка";
    public override bool UsesRayMarchQuality => false;
    internal override bool SupportsVolumeShading => false;
    public override int? StripPixelBudget => 96_000;
    public override Fractal3DField IterationsField { get; } = new("Итерации Жюлиа", "Итерации", 1, 64, true);
    protected override IReadOnlyDictionary<Fractal3DColoringMode, string> ReassignedColoring { get; } =
        new Dictionary<Fractal3DColoringMode, string>
        {
            [Fractal3DColoringMode.OrbitTrap] = "Области A и B",
            [Fractal3DColoringMode.CrossTrap] = "Линия склейки",
            [Fractal3DColoringMode.IterationIndex] = "Время выхода"
        };

    protected override void ConfigureDefault(Fractal3DState state)
    {
        state.JuliaMating = new();
        state.Iterations = 48;
        state.CameraDistance = 2.45;
        state.CameraYaw = 20;
        state.CameraPitch = 15;
        state.SoftShadows = false;
        state.AmbientOcclusion = false;
        state.Ambient = .48;
        state.Specular = .12;
        state.Ssaa = 2;
        state.ColoringMode = Fractal3DColoringMode.OrbitTrap;
        state.ColorRepeat = Fractal3DColorRepeat.Clamp;
        state.Palette = new()
        {
            Name = "Лагуна и янтарь",
            Colors = [Color.FromRgb(10, 52, 109), Color.FromRgb(10, 164, 183),
                Color.FromRgb(156, 251, 235), Color.FromRgb(12, 14, 38),
                Color.FromRgb(255, 227, 151), Color.FromRgb(245, 114, 55), Color.FromRgb(121, 21, 65)]
        };
    }

    public override IReadOnlyList<Fractal3DState> CreatePresets() =>
    [
        Preset("Базилика × Кролик", _ => { }),
        Preset("Начало склейки", s =>
        {
            s.JuliaMating = new(Stage: 1);
            s.CameraPitch = 0;
            s.CameraDistance = 2.85;
        }),
        Preset("Базилика × Кролик · шов", s =>
        {
            s.JuliaMating = new(Stage: 6);
            s.ColoringMode = Fractal3DColoringMode.CrossTrap;
        }),
        Preset("Кролик × Кролик", s => s.JuliaMating = new(JuliaMatingSettings.RabbitReal, JuliaMatingSettings.RabbitImag)),
        Preset("Самолёт × Кролик", s => s.JuliaMating = new(-1.7548776662466927, 0)),
        Preset("Круг × Базилика", s => s.JuliaMating = new(0, 0, -1, 0))
    ];

    public override void Validate(Fractal3DState state) => state.JuliaMating?.Validate();

    public override Fractal3DShapeConstants ShapeConstants(Fractal3DState state)
    {
        var p = state.JuliaMating ?? new();
        return new(new(1, p.Stage + JuliaMating.InitialSteps, (float)JuliaMating.Radius),
            new((float)p.RealA, (float)p.ImagA, (float)p.RealB, (float)p.ImagB), 0, default);
    }

    protected override string ShapeSummary(Fractal3DState state)
    {
        var p = state.JuliaMating ?? new();
        return $"A = ({p.RealA:G7}, {p.ImagA:G7}) · B = ({p.RealB:G7}, {p.ImagB:G7}) · Стадия {p.Stage}";
    }
}
