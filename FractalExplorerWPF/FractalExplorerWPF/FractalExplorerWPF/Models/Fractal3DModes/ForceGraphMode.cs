using System.Numerics;
using FractalExplorerWPF.Core.Graphs;

namespace FractalExplorerWPF.Models.Fractal3DModes;

internal sealed class ForceGraphMode() : Fractal3DMode(Fractal3DKind.ForceGraph, new(
    "Силовая укладка графов", "Исследование графов · 2D / 3D",
    "Классические графы, сетевые модели до 10 000 вершин и SNAP Facebook. Редактор своих графов: вершины, связи, названия и группы. Укладка, закрепление, окружение и пути в 2D и 3D. Сияющая сеть: свечение, пучки связей и импульсы.",
    "Fractal3DForceGraph", "force-graph"))
{
    public override bool UsesIterations => false;
    public override bool UsesRayMarchQuality => false;
    public override bool HasDedicatedShapeEditor => true;
    public override bool NeedsWidePanel => true;
    public override int? StripPixelBudget => 80_000;
    public override int? GetStripPixelBudget(Fractal3DState s) => s.ForceGraph.RenderStyle!=GraphRenderStyle.Solid ? 4_000_000 : 80_000;
    protected override IReadOnlyDictionary<Fractal3DColoringMode,string> ReassignedColoring { get; } =
        new Dictionary<Fractal3DColoringMode,string> {
            [Fractal3DColoringMode.OrbitTrap] = "Степень вершины",
            [Fractal3DColoringMode.CrossTrap] = "Заданная группа",
            [Fractal3DColoringMode.IterationIndex] = "Номер вершины" };
    protected override void ConfigureDefault(Fractal3DState s)
    {
        s.CameraPitch=15; s.CameraYaw=20;
        s.ColoringMode=Fractal3DColoringMode.IterationIndex;
        s.ColorRepeat=Fractal3DColorRepeat.Clamp; s.Palette=Fractal3DPalettes.Get("Спектр");
        s.SoftShadows=false; s.AmbientOcclusion=false; s.ShadingStyle=Fractal3DShadingStyle.Studio;
        s.RotationInertia=false;
        ConfigureGraph(s,KnownGraphKind.Petersen);
    }
    public override IReadOnlyList<Fractal3DState> CreatePresets()
    {
        var presets=Enum.GetValues<KnownGraphKind>().Where(kind=>kind!=KnownGraphKind.Custom)
            .Select(kind => Preset(KnownGraphs.Get(kind).Name, s => ConfigureGraph(s,kind))).ToList();
        presets.Add(Preset("Сияющая сеть · сообщества",s=> {
            ConfigureGraph(s,KnownGraphKind.Communities);
            s.ForceGraph=s.ForceGraph with { RenderStyle=GraphRenderStyle.Glow,EdgeRouting=GraphEdgeRouting.SpatialBundles,EdgeOpacity=.22 };
        }));
        presets.Add(Preset("Сияющая сеть · хабы",s=> {
            ConfigureGraph(s,KnownGraphKind.PreferentialAttachment);
            s.ForceGraph=s.ForceGraph with { RenderStyle=GraphRenderStyle.Glow,EdgeRouting=GraphEdgeRouting.HubBundles };
        }));
        return presets;
    }
    private static void ConfigureGraph(Fractal3DState state,KnownGraphKind kind)
    {
        state.ForceGraph=ForceGraphSimulation.Ready(new() { Graph=kind });
        if(kind==KnownGraphKind.Facebook) state.ColoringMode=Fractal3DColoringMode.OrbitTrap;
        if(kind==KnownGraphKind.Communities) state.ColoringMode=Fractal3DColoringMode.CrossTrap;
        Vector3 center=state.ForceGraph.Particles.Aggregate(Vector3.Zero,(sum,p)=>sum+p.Position)/state.ForceGraph.Particles.Length;
        double radius=state.ForceGraph.Particles.Max(p=>Vector3.Distance(p.Position,center))+state.ForceGraph.VertexRadius;
        state.TargetX=center.X; state.TargetY=center.Y; state.TargetZ=center.Z;
        state.CameraDistance=radius/Math.Sin(state.FieldOfView*Math.PI/360)*1.15;
    }
    public override void Validate(Fractal3DState s) => s.ForceGraph.Validate();
    public override Fractal3DShapeConstants ShapeConstants(Fractal3DState s)
    {
        float radius = s.ForceGraph.Particles.Length==0 ? 8 : s.ForceGraph.Particles.Max(p=>p.Position.Length())+(float)s.ForceGraph.VertexRadius*1.8f+(float)s.ForceGraph.EdgeRadius;
        return new(new Vector3(radius,0,0), Vector4.Zero,0,Vector4.Zero);
    }
    public override string Describe(Fractal3DState s, string prefix) =>
        $"{prefix} · {KnownGraphs.Get(s.ForceGraph).Name}\n" +
        $"{(s.ForceGraph.Flat ? "Плоскость" : "Пространство")} · шаг {s.ForceGraph.Step} · закреплено {s.ForceGraph.Particles.Count(p=>p.Pinned)}";
}
