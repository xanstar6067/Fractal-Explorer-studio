using System.Numerics;
using System.Text.Json.Serialization;

namespace FractalExplorerWPF.Models;

public enum KnownGraphKind { Petersen, Dodecahedron, Cube, Tesseract, Cycle, Wheel, Complete, Bipartite, BinaryTree, Grid, LargeGrid, SmallWorld, PreferentialAttachment, Communities, Facebook, Custom }
public enum GraphRenderStyle { Fast, Solid, Glow }
public enum GraphEdgeRouting { Straight, Curves, HubBundles, SpatialBundles }
public enum GraphForceSolver { Auto, Exact, BarnesHut }
/// <summary>Динамическая модель укладки. Значения хранятся в JSON — порядок менять нельзя.</summary>
public enum GraphLayoutAlgorithm { Springs, ForceAtlas2 }
/// <summary>Способ начального расположения вершин (первый кадр, «Новые позиции»).</summary>
public enum GraphInitialLayout { Random, Spectral, Circular }
/// <summary>Показатель вершины для окраски и размера. Значения перечисления хранятся в JSON — порядок менять нельзя.</summary>
/// <summary>Пошаговый алгоритм на графе. Значения хранятся в JSON — порядок менять нельзя.</summary>
public enum GraphProcedureKind { None, Bfs, Dfs, Components, SpanningTree, Coloring, Bipartite, Matching, Bridges, Dijkstra, StronglyConnected, Topological, MaxFlow }
public enum GraphMetric { Degree, Coreness, Clustering, PageRank, Closeness, Betweenness, Community, Component }

public readonly record struct GraphParticle(float X, float Y, float Z, float VX = 0, float VY = 0, float VZ = 0, bool Pinned = false)
{
    [JsonIgnore] public Vector3 Position => new(X, Y, Z);
    [JsonIgnore] public Vector3 Velocity => new(VX, VY, VZ);
    public static GraphParticle At(Vector3 p, Vector3 v = default, bool pinned = false) => new(p.X, p.Y, p.Z, v.X, v.Y, v.Z, pinned);
}

/// <summary>Exact simulation snapshot; arrays are treated as immutable and replaced on every step.</summary>
public sealed record ForceGraphSettings
{
    [JsonIgnore] public int Revision { get; init; }
    public KnownGraphKind Graph { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CustomGraphDocument? CustomGraph { get; init; }
    public bool Flat { get; init; }
    public int Seed { get; init; } = 42;
    public int NodeCount { get; init; } = 1000;
    public GraphRenderStyle RenderStyle { get; init; }
    public GraphForceSolver Solver { get; init; }
    public GraphLayoutAlgorithm Algorithm { get; init; }
    public GraphInitialLayout InitialLayout { get; init; }
    public bool LinLog { get; init; }
    public bool DissuadeHubs { get; init; }
    public GraphMetric ColorMetric { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public GraphMetric? SizeMetric { get; init; }
    public double Theta { get; init; } = .65;
    public double EdgeOpacity { get; init; } = .3;
    public double LineWidth { get; init; } = 1;
    public GraphEdgeRouting EdgeRouting { get; init; } = GraphEdgeRouting.HubBundles;
    public double CurveStrength { get; init; } = .6;
    public double BundleStrength { get; init; } = .7;
    public double GlowExposure { get; init; } = 1.4;
    public double GlowBloom { get; init; } = .8;
    public double DepthFade { get; init; } = .5;
    public bool GlowUsePalette { get; init; }
    public bool GlowAutoExposure { get; init; } = true;
    public bool AnimateGlow { get; init; } = true;
    public double PulseSpeed { get; init; } = .25;
    public double PulseStrength { get; init; } = 1;
    public double GlowTime { get; init; }
    public double Attraction { get; init; } = 2;
    public double Repulsion { get; init; } = .035;
    public double Centering { get; init; } = .12;
    public double Damping { get; init; } = 3;
    public double Length { get; init; } = .45;
    public double VertexRadius { get; init; } = .045;
    public double EdgeRadius { get; init; } = .009;
    public int Selected { get; init; } = -1;
    public int PathTarget { get; init; } = -1;
    public int Neighborhood { get; init; } = 1;
    /// <summary>Группа отмеченных вершин (индексы по возрастанию, без повторов); отдельна от одной выбранной вершины.</summary>
    public int[] Marked { get; init; } = [];
    /// <summary>Выбранный алгоритм; источник — выбранная вершина, цель поиска в ширину — вторая вершина.</summary>
    public GraphProcedureKind Procedure { get; init; }
    public int ProcedureStep { get; init; }
    public long Step { get; init; }
    public GraphParticle[] Particles { get; init; } = [];
    public GraphParticle[] Checkpoint { get; init; } = [];
    public long CheckpointStep { get; init; }

    public ForceGraphSettings DeepClone() => this with { Particles = [.. Particles], Checkpoint = [.. Checkpoint], CustomGraph = CustomGraph?.DeepClone(), Marked = [.. Marked] };
    public void Validate()
    {
        if (!Enum.IsDefined(Graph)) throw new ArgumentException("Неизвестный граф.");
        if (!Enum.IsDefined(RenderStyle) || !Enum.IsDefined(Solver) || !Enum.IsDefined(ColorMetric) || !Enum.IsDefined(Algorithm) || !Enum.IsDefined(InitialLayout) || (SizeMetric is { } size && !Enum.IsDefined(size)) || NodeCount is < 100 or > 10000)
            throw new ArgumentException("Недопустимый размер сети или способ расчёта/отображения.");
        Check(Theta,.1,1.2,"Приближение Barnes–Hut"); Check(EdgeOpacity,0,1,"Непрозрачность связей"); Check(LineWidth,.5,4,"Толщина линии");
        if (!Enum.IsDefined(EdgeRouting)) throw new ArgumentException("Неизвестный способ группировки связей.");
        Check(CurveStrength,0,1,"Изгиб связей"); Check(BundleStrength,0,1,"Стягивание в пучки");
        Check(GlowExposure,.1,5,"Яркость сети"); Check(GlowBloom,0,3,"Свечение"); Check(DepthFade,0,1,"Приглушение по глубине");
        Check(PulseSpeed,.02,2,"Скорость импульсов"); Check(PulseStrength,0,3,"Яркость импульсов"); Check(GlowTime,0,1e12,"Время анимации");
        Check(Attraction, 0, 20, "Притяжение"); Check(Repulsion, 0, 1, "Отталкивание");
        Check(Centering, 0, 5, "Притяжение к центру"); Check(Damping, .1, 15, "Затухание");
        Check(Length, .05, 2, "Длина связи"); Check(VertexRadius, .01, .12, "Размер вершины");
        Check(EdgeRadius, .002, .04, "Толщина ребра");
        if (!Enum.IsDefined(Procedure) || ProcedureStep < 0 || Step < 0 || CheckpointStep < 0 || Neighborhood is < 0 or > 10)
            throw new ArgumentException("Недопустимый шаг или радиус окружения.");
        int count = Core.Graphs.KnownGraphs.Get(this).Count;
        if (Selected < -1 || Selected >= count || PathTarget < -1 || PathTarget >= count)
            throw new ArgumentException("Выбрана отсутствующая вершина.");
        for (int i = 0; i < Marked.Length; i++)
            if (Marked[i] < 0 || Marked[i] >= count || (i > 0 && Marked[i] <= Marked[i - 1])) throw new ArgumentException("Отмечены отсутствующие или повторяющиеся вершины.");
        ValidateParticles(Particles); ValidateParticles(Checkpoint);
        void ValidateParticles(GraphParticle[] points)
        {
            if (points.Length != 0 && points.Length != count) throw new ArgumentException("Снимок не соответствует выбранному графу.");
            foreach (var p in points)
                if (!float.IsFinite(p.X) || !float.IsFinite(p.Y) || !float.IsFinite(p.Z) ||
                    !float.IsFinite(p.VX) || !float.IsFinite(p.VY) || !float.IsFinite(p.VZ) || p.Position.Length() > 1000 || p.Velocity.Length() > 1000 ||
                    (Flat && (p.Z != 0 || p.VZ != 0)))
                    throw new ArgumentException("Некорректные координаты снимка графа.");
        }
        static void Check(double x, double lo, double hi, string name)
        { if (!double.IsFinite(x) || x < lo || x > hi) throw new ArgumentException($"{name}: допустимо от {lo} до {hi}."); }
    }
}
