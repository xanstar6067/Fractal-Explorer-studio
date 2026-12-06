using System.Numerics;
using FractalExplorerWPF.Models;

namespace FractalExplorerWPF.Core.Graphs;

/// <summary>Группа отмеченных вершин: подсветка, выбор рамкой, соседи, инверсия и групповые правки (без изменения структуры графа).</summary>
internal static class GraphMarking
{
    /// <summary>Маска отмеченных вершин или null, если группы нет.</summary>
    public static bool[]? Mask(ForceGraphSettings s)
    {
        if (s.Marked.Length == 0) return null;
        var mask = new bool[s.Particles.Length];
        foreach (int i in s.Marked) if (i >= 0 && i < mask.Length) mask[i] = true;
        return mask;
    }
    /// <summary>Подсветка вершины: отмеченные выделены; пока ни одна вершина не выбрана, остальные приглушены.</summary>
    public static float Vertex(ForceGraphSettings s, bool[]? mask, int i, float emphasis) =>
        mask is null ? emphasis : mask[i] ? Math.Max(emphasis, 1.5f) : s.Selected < 0 ? .3f : emphasis;
    /// <summary>Подсветка ребра: оба конца отмечены — ярко, один — средне, иначе приглушено.</summary>
    public static float Edge(ForceGraphSettings s, bool[]? mask, GraphEdge e, float emphasis)
    {
        if (mask is null) return emphasis;
        if (mask[e.A] && mask[e.B]) return Math.Max(emphasis, 1.5f);
        return s.Selected >= 0 ? emphasis : mask[e.A] || mask[e.B] ? .6f : .16f;
    }

    public static int[] Normalize(IEnumerable<int> indices, int count) => indices.Where(i => i >= 0 && i < count).Distinct().Order().ToArray();
    public static ForceGraphSettings Set(ForceGraphSettings s, IEnumerable<int> indices) => s with { Marked = Normalize(indices, s.Particles.Length) };
    public static ForceGraphSettings All(ForceGraphSettings s) => s with { Marked = Enumerable.Range(0, s.Particles.Length).ToArray() };
    public static ForceGraphSettings Clear(ForceGraphSettings s) => s.Marked.Length == 0 ? s : s with { Marked = [] };
    public static ForceGraphSettings Toggle(ForceGraphSettings s, int i) =>
        i < 0 || i >= s.Particles.Length ? s : Set(s, s.Marked.Contains(i) ? s.Marked.Where(m => m != i) : s.Marked.Append(i));
    public static ForceGraphSettings Invert(ForceGraphSettings s) =>
        Set(s, Enumerable.Range(0, s.Particles.Length).Where(i => Array.BinarySearch(s.Marked, i) < 0));
    /// <summary>Добавляет к группе всех соседей (по связям любого направления).</summary>
    public static ForceGraphSettings Grow(ForceGraphSettings s) =>
        Set(s, s.Marked.Concat(s.Marked.SelectMany(i => KnownGraphs.Get(s).Neighbors[i])));
    /// <summary>Оставляет только вершины группы, у которых есть сосед вне группы (граница).</summary>
    public static ForceGraphSettings Border(ForceGraphSettings s)
    {
        var graph = KnownGraphs.Get(s); var mask = Mask(s);
        return mask is null ? s : Set(s, s.Marked.Where(i => graph.Neighbors[i].Any(n => !mask[n])));
    }
    /// <summary>Вершины, чья проекция попала в прямоугольник (в пикселях кадра); project возвращает null за камерой.</summary>
    public static int[] InRectangle(ForceGraphSettings s, Func<Vector3, (double X, double Y)?> project, double x0, double y0, double x1, double y1)
    {
        double lo = Math.Min(x0, x1), hi = Math.Max(x0, x1), top = Math.Min(y0, y1), bottom = Math.Max(y0, y1);
        var found = new List<int>();
        for (int i = 0; i < s.Particles.Length; i++)
            if (project(s.Particles[i].Position) is { } p && double.IsFinite(p.X + p.Y) && p.X >= lo && p.X <= hi && p.Y >= top && p.Y <= bottom) found.Add(i);
        return [.. found];
    }
    /// <summary>Сдвигает отмеченные вершины на delta (скорости обнуляются); плоский граф остаётся в z=0. null — сдвиг выводит за рабочую область.</summary>
    public static ForceGraphSettings? Translate(ForceGraphSettings s, Vector3 delta)
    {
        if (s.Marked.Length == 0 || !float.IsFinite(delta.LengthSquared())) return null;
        var points = (GraphParticle[])s.Particles.Clone();
        foreach (int i in s.Marked)
        {
            var p = points[i].Position + delta; if (s.Flat) p.Z = 0;
            if (!float.IsFinite(p.LengthSquared()) || p.Length() > 900) return null;
            points[i] = GraphParticle.At(p, default, points[i].Pinned);
        }
        return s with { Particles = points };
    }
    /// <summary>Закрепляет или освобождает всю группу.</summary>
    public static ForceGraphSettings Pin(ForceGraphSettings s, bool pinned)
    {
        if (s.Marked.Length == 0) return s;
        var points = (GraphParticle[])s.Particles.Clone();
        foreach (int i in s.Marked) points[i] = points[i] with { Pinned = pinned, VX = 0, VY = 0, VZ = 0 };
        return s with { Particles = points };
    }
    /// <summary>Назначает группе вершин (0–255) всем отмеченным; пример сначала становится своим графом.</summary>
    public static ForceGraphSettings SetGroup(ForceGraphSettings s, int group)
    {
        if (group is < 0 or > 255) throw new ArgumentException("Группа вершины: от 0 до 255.");
        var marked = s.Marked; if (marked.Length == 0) throw new ArgumentException("Отметьте хотя бы одну вершину.");
        s = GraphEditing.Copy(s);
        var labels = KnownGraphs.Get(s).Groups.Length == 0 ? new int[s.Particles.Length] : (int[])KnownGraphs.Get(s).Groups.Clone();
        foreach (int i in marked) labels[i] = group;
        return GraphEditing.ApplyGroups(s, labels) with { Marked = marked };
    }
    /// <summary>Удаляет отмеченные вершины вместе со связями; хотя бы одна вершина должна остаться.</summary>
    public static ForceGraphSettings Delete(ForceGraphSettings s)
    {
        if (s.Marked.Length == 0) throw new ArgumentException("Отметьте хотя бы одну вершину.");
        if (s.Marked.Length >= s.Particles.Length) throw new ArgumentException("В графе должна остаться хотя бы одна вершина.");
        foreach (int i in s.Marked.OrderDescending().ToArray()) s = GraphEditing.RemoveVertex(s, i);
        return s with { Marked = [] };
    }
    /// <summary>Оставляет только отмеченные вершины и связи между ними (индуцированный подграф).</summary>
    public static ForceGraphSettings KeepOnly(ForceGraphSettings s) => Delete(Invert(s));
}
