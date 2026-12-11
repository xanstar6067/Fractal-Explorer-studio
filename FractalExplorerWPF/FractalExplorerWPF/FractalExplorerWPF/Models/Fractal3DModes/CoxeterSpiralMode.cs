using System.Numerics;
using FractalExplorerWPF.Core.CoxeterMath;
using FractalExplorerWPF.Core.Rendering3D;
using Color = System.Windows.Media.Color;

namespace FractalExplorerWPF.Models.Fractal3DModes;

internal sealed class CoxeterSpiralMode() : Fractal3DMode(Fractal3DKind.CoxeterSpiral, new(
    "Спираль Коксетера", "Спираль Коксетера",
    "Пространственная цепочка, в которой каждые пять шаров попарно касаются. Щёлкните по шару, чтобы выделить восемь соседей.",
    "Fractal3DCoxeterSpiral", "coxeter-spiral"))
{
    public override bool HasDedicatedShapeEditor => true;
    public override bool UsesIterations => false;
    public override bool UsesRayMarchQuality => false;
    internal override bool SupportsVolumeShading => false;
    internal override Fractal3DKind ShaderKind => Fractal3DKind.DoyleSpirals3D;
    public override int? StripPixelBudget => 48_000;

    protected override IReadOnlyDictionary<Fractal3DColoringMode, string> ReassignedColoring { get; } =
        new Dictionary<Fractal3DColoringMode, string> { [Fractal3DColoringMode.OrbitTrap] = "По цепочке" };

    protected override void ConfigureDefault(Fractal3DState state)
    {
        state.CameraYaw = 316;
        state.CameraPitch = 31;
        state.CameraRoll = 15;
        state.CameraDistance = 4.65;
        state.FieldOfView = 44;
        state.SurfaceColor = Color.FromRgb(139, 138, 207);
        state.Palette = new()
        {
            Name = "Лиловый и нефрит",
            Colors = [Color.FromRgb(76, 110, 178), Color.FromRgb(124, 81, 183),
                Color.FromRgb(195, 141, 212), Color.FromRgb(74, 173, 176), Color.FromRgb(62, 141, 122)]
        };
        state.ColoringMode = Fractal3DColoringMode.OrbitTrap;
        state.ColorRepeat = Fractal3DColorRepeat.Clamp;
        state.ShadingStyle = Fractal3DShadingStyle.Classic;
        state.LightYaw = 290;
        state.LightPitch = 54;
        state.Ambient = .37;
        state.Specular = .45;
        state.SoftShadows = false;
        state.AmbientOcclusion = false;
        state.Ssaa = 2;
    }

    public override IReadOnlyList<Fractal3DState> CreatePresets() =>
    [
        Preset("Цепочка сфер", _ => { }),
        Preset("Восемь касаний", state =>
        {
            state.CoxeterSelectedSphere = 1;
            state.CameraYaw = 52;
            state.CameraPitch = -8;
            state.CameraRoll = -13;
            state.LightYaw = 21;
            state.LightPitch = 42;
        })
    ];

    public override void Validate(Fractal3DState state)
    {
        state.CoxeterSelectedSphere = CoxeterSphereChain.NormalizeSelection(state.CoxeterSelectedSphere);
        if (state.ShadingStyle is Fractal3DShadingStyle.Glow or Fractal3DShadingStyle.Density)
            state.ShadingStyle = Fractal3DShadingStyle.Classic;
    }

    internal override object SphereGeometryKey(Fractal3DState state) => state.CoxeterSelectedSphere ?? int.MinValue;

    internal override SphereSurface[] BuildSphereSurface(Fractal3DState state) =>
        CoxeterSphereChain.Spheres(state.CoxeterSelectedSphere).Select(sphere =>
        {
            int selection = 0;
            if (state.CoxeterSelectedSphere is int selected)
                selection = sphere.Index == selected ? 2 : CoxeterSphereChain.Touches(sphere.Index, selected) ? 1 : 0;
            float color = Math.Clamp(.46f + sphere.Index * .093f, 0, 1);
            return new SphereSurface(sphere.Sphere, color, selection);
        }).ToArray();

    public override Fractal3DShapeConstants ShapeConstants(Fractal3DState state) =>
        new(new Vector3(0, state.CoxeterSelectedSphere.HasValue ? 1 : 0, 0), Vector4.Zero, 0, Vector4.Zero);

    protected override string ShapeSummary(Fractal3DState state) => state.CoxeterSelectedSphere is int index
        ? $"Шар №{index} · 8 касаний" : "Цепочка сфер";

    public override string Describe(Fractal3DState state, string prefix) =>
        $"{prefix} · {ShapeSummary(state)}\nКамера: азимут {state.CameraYaw:F1}°, наклон {state.CameraPitch:F1}°, расстояние {state.CameraDistance:G6}";
}
