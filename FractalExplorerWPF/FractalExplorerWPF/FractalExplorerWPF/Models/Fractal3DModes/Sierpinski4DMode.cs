using System.Numerics;
using Color = System.Windows.Media.Color;

namespace FractalExplorerWPF.Models.Fractal3DModes;

internal sealed class Sierpinski4DMode() : Fractal3DMode(Fractal3DKind.Sierpinski4D, new(
    "Серпинский 4D", "Серпинский · 4D → 3D",
    "Пять половинных копий 4D-симплекса на каждом уровне. Вращайте фрактал в четырёхмерном пространстве и наблюдайте, как меняется его объёмная проекция.",
    "Fractal3DSierpinski4D", "sierpinski4d"))
{
    public override bool UsesIterations => false;
    public override bool HasDedicatedShapeEditor => true;
    internal override Fractal3DKind ShaderKind => Fractal3DKind.Polytope4D;
    public override bool NeedsWidePanel => true;
    public override int? StripPixelBudget => 8_000;

    protected override IReadOnlyDictionary<Fractal3DColoringMode, string> ReassignedColoring { get; } =
        new Dictionary<Fractal3DColoringMode, string>
        {
            [Fractal3DColoringMode.OrbitTrap] = "По координате W"
        };

    protected override void ConfigureDefault(Fractal3DState state)
    {
        state.Polytope4D = new()
        {
            Body = Polytope4DKind.Simplex,
            RecursionDepth = 3,
            XW = 28, YW = -17, ZW = 21,
            Thickness = .007,
            Speed = 16
        };
        state.CameraDistance = 3.1;
        state.CameraPitch = 13;
        state.CameraYaw = 24;
        state.FieldOfView = 42;
        state.ColoringMode = Fractal3DColoringMode.OrbitTrap;
        state.ColorRepeat = Fractal3DColorRepeat.Clamp;
        state.Palette = Fractal3DPalettes.Get("Неон");
        state.BackgroundTop = Color.FromRgb(11, 13, 30);
        state.BackgroundBottom = Color.FromRgb(3, 5, 14);
        state.ShadingStyle = Fractal3DShadingStyle.Glow;
        state.SoftShadows = false;
        state.AmbientOcclusion = false;
        state.MaxSteps = 160;
        state.Ssaa = 1;
    }

    public override IReadOnlyList<Fractal3DState> CreatePresets() =>
    [
        Preset("Неоновый каркас", _ => { }),
        Preset("Ледяная решётка", state =>
        {
            state.Polytope4D = state.Polytope4D with
            {
                Perspective = false, XW = -33, YW = 34, ZW = 12, Animation = Polytope4DAnimation.YW
            };
            state.Palette = Fractal3DPalettes.Get("Лёд");
            state.ShadingStyle = Fractal3DShadingStyle.Studio;
        }),
        Preset("Симплекс и первые копии", state =>
        {
            state.Polytope4D = state.Polytope4D with { RecursionDepth = 1, Thickness = .016 };
            state.Palette = Fractal3DPalettes.Get("Закат");
        })
    ];

    public override void Validate(Fractal3DState state)
    {
        if (state.Polytope4D?.RecursionDepth is null)
            throw new ArgumentException("Для Серпинского 4D нужна глубина рекурсии.");
        state.Polytope4D.Validate();
    }

    // При d ≥ 1,25 перспективная проекция единичной сферы имеет радиус ≤ 5/3.
    public override Fractal3DShapeConstants ShapeConstants(Fractal3DState state) =>
        new(new Vector3(1.8f, 0, 0), Vector4.Zero, 0, Vector4.Zero);

    public override string Describe(Fractal3DState state, string prefix) =>
        $"{prefix} · Глубина: {state.Polytope4D.RecursionDepth}\n" +
        $"{(state.Polytope4D.Perspective ? "Перспективная" : "Ортографическая")} проекция\n" +
        $"XW {state.Polytope4D.XW:G4}° · YW {state.Polytope4D.YW:G4}° · ZW {state.Polytope4D.ZW:G4}°";
}
