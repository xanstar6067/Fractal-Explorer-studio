using System.Numerics;

namespace FractalExplorerWPF.Models.Fractal3DModes;

internal sealed class Lbm3DMode() : GpuSimulation3DMode(Fractal3DKind.Lbm3D, new(
    "Гидродинамика LBM 3D", "LBM · D3Q19",
    "Решёточный метод Больцмана на ГП. Исследуйте затухание вихрей и след за препятствием в трёхмерном потоке.",
    "Fractal3DLbm", "lbm3d"))
{
    public override string? ShapeHeader => "Поток и препятствия";

    protected override IReadOnlyDictionary<Fractal3DColoringMode, string> ReassignedColoring { get; } =
        new Dictionary<Fractal3DColoringMode, string>
        {
            [Fractal3DColoringMode.OrbitTrap] = "По давлению",
            [Fractal3DColoringMode.CrossTrap] = "По скорости",
            [Fractal3DColoringMode.IterationIndex] = "По завихренности"
        };

    protected override void ConfigureDefault(Fractal3DState state)
    {
        state.CameraDistance = 3.8;
        state.CameraYaw = 36;
        state.CameraPitch = 29;
        state.ShadingStyle = Fractal3DShadingStyle.Classic;
        state.ColoringMode = Fractal3DColoringMode.CrossTrap;
        state.Palette = Fractal3DPalettes.Get("Спектр");
        state.ColorRepeat = Fractal3DColorRepeat.Clamp;
        state.ColorScale = 1;
        state.AmbientOcclusion = state.SoftShadows = false;
    }

    public override IReadOnlyList<Fractal3DState> CreatePresets() =>
    [
        Preset("Вихрь Тейлора — Грина", _ => { }),
        Preset("Сфера · тихая зона за телом", s =>
        {
            s.CameraDistance = 2.45;
            s.CameraPitch = 15;
            s.Lbm = new() { Scene = Lbm3DScene.Sphere, View = Lbm3DView.Deficit, Level = .17, WarmupSteps = 450, CutAxis = 3 };
            s.ColoringMode = Fractal3DColoringMode.OrbitTrap;
        }),
        Preset("Цилиндр · завихренность", s =>
        {
            s.CameraDistance = 3.25;
            s.Lbm = new() { Scene = Lbm3DScene.Cylinder, Level = .44, WarmupSteps = 325, Viscosity = .012, Speed = .09, CutAxis = 3 };
        }),
        Preset("Тор · вихревые кольца", s =>
        {
            s.CameraDistance = 2.6;
            s.Lbm = new() { Scene = Lbm3DScene.Torus, Level = .42, WarmupSteps = 380, CutAxis = 2, CutPosition = .05 };
        }),
        Preset("Сфера · перепад давления", s =>
        {
            s.CameraDistance = 2.8;
            s.CameraYaw = 10;
            s.CameraPitch = 8;
            s.Lbm = new() { Scene = Lbm3DScene.Sphere, View = Lbm3DView.Pressure, Level = .22, CutAxis = 3, PlaneOnly = true, WarmupSteps = 560 };
            s.ColoringMode = Fractal3DColoringMode.OrbitTrap;
        })
    ];

    public override void Validate(Fractal3DState state) => state.Lbm.Validate();

    public override Fractal3DShapeConstants ShapeConstants(Fractal3DState state)
    {
        var s = state.Lbm;
        return new(new Vector3(s.Size, (float)s.Level, s.PlaneOnly ? 1 : 0),
            new Vector4(s.CutAxis, (float)s.CutPosition, (int)s.View, s.ShowSolid ? 1 : 0), 0, BoxInversion(state));
    }

    public override string Describe(Fractal3DState state, string prefix)
    {
        var s = state.Lbm;
        string time = s.Field is { } field ? $"шаг {field.Step:N0}" : $"подготовка {s.WarmupSteps:N0} шагов";
        return $"{prefix} · D3Q19 · {s.Size}³ · {time}\n{s.SceneTitle} · U = {s.Speed:G4} · ν = {s.Viscosity:G4}\n" +
            $"Порог {s.Level:G3} · палитра {state.ResolvePalette().Name}";
    }
}
