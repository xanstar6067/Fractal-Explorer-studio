using System.Numerics;
using System.Text.Json.Serialization;

namespace FractalExplorerWPF.Models;

public enum KnownGraphKind { Petersen, Dodecahedron, Cube, Tesseract, Cycle, Wheel, Complete, Bipartite, BinaryTree, Grid }

public readonly record struct GraphParticle(float X, float Y, float Z, float VX = 0, float VY = 0, float VZ = 0, bool Pinned = false)
{
    [JsonIgnore] public Vector3 Position => new(X, Y, Z);
    [JsonIgnore] public Vector3 Velocity => new(VX, VY, VZ);
    public static GraphParticle At(Vector3 p, Vector3 v = default, bool pinned = false) => new(p.X, p.Y, p.Z, v.X, v.Y, v.Z, pinned);
}

/// <summary>Exact simulation snapshot; arrays are treated as immutable and replaced on every step.</summary>
public sealed record ForceGraphSettings
{
    public KnownGraphKind Graph { get; init; }
    public bool Flat { get; init; }
    public int Seed { get; init; } = 42;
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
    public long Step { get; init; }
    public GraphParticle[] Particles { get; init; } = [];
    public GraphParticle[] Checkpoint { get; init; } = [];
    public long CheckpointStep { get; init; }

    public ForceGraphSettings DeepClone() => this with { Particles = [.. Particles], Checkpoint = [.. Checkpoint] };
    public void Validate()
    {
        if (!Enum.IsDefined(Graph)) throw new ArgumentException("Неизвестный граф.");
        Check(Attraction, 0, 20, "Притяжение"); Check(Repulsion, 0, 1, "Отталкивание");
        Check(Centering, 0, 5, "Притяжение к центру"); Check(Damping, .1, 15, "Затухание");
        Check(Length, .05, 2, "Длина связи"); Check(VertexRadius, .01, .12, "Размер вершины");
        Check(EdgeRadius, .002, .04, "Толщина ребра");
        if (Step < 0 || CheckpointStep < 0 || Neighborhood is < 0 or > 10)
            throw new ArgumentException("Недопустимый шаг или радиус окружения.");
        int count = Core.Graphs.KnownGraphs.Get(Graph).Count;
        if (Selected < -1 || Selected >= count || PathTarget < -1 || PathTarget >= count)
            throw new ArgumentException("Выбрана отсутствующая вершина.");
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
