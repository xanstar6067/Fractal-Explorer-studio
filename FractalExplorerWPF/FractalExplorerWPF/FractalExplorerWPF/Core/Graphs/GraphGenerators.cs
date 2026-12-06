using System.Globalization;
using System.Numerics;
using FractalExplorerWPF.Models;

namespace FractalExplorerWPF.Core.Graphs;

/// <summary>Как расставить направления у созданных связей.</summary>
public enum GraphOrientation { None, Ascending, Random }
/// <summary>Какие веса назначить созданным связям.</summary>
public enum GraphWeighting { None, Integers, Reals }

public enum GraphGeneratorKind
{
    Path, Cycle, Complete, Star, Wheel, CompleteBipartite, GeneralizedPetersen, Hypercube, Grid, Torus, Tree, Kneser,
    ErdosRenyi, RandomRegular, BarabasiAlbert, WattsStrogatz, BlockModel, Geometric
}

/// <summary>Параметр генератора: целые идут в порядке объявления в поля A, B, C панели, вещественные — в поля p₁, p₂.</summary>
public sealed record GeneratorParameter(string Label, double Default, double Minimum, double Maximum, bool IsInteger = true);

public sealed record GraphGeneratorDefinition(GraphGeneratorKind Kind, string Name, string Description, GeneratorParameter[] Parameters, bool UsesSeed = false)
{
    public IEnumerable<GeneratorParameter> Integers => Parameters.Where(p => p.IsInteger);
    public IEnumerable<GeneratorParameter> Reals => Parameters.Where(p => !p.IsInteger);
}

/// <summary>Готовый граф, естественные координаты (если у семейства есть наглядное расположение) и краткий отчёт.</summary>
public sealed record GeneratedGraph(CustomGraphDocument Document, Vector3[]? Positions, bool HasDepth, string Summary);

/// <summary>
/// Параметрические семейства простых неориентированных графов. Результат детерминирован: случайные семейства
/// используют только переданный seed. Размеры ограничены пределами своего графа (10 000 вершин, 200 000 рёбер).
/// </summary>
public static class GraphGenerators
{
    private const int MaxVertices = CustomGraphDocument.MaximumVertices, MaxEdges = CustomGraphDocument.MaximumEdges;

    public static IReadOnlyList<GraphGeneratorDefinition> All { get; } = [
        new(GraphGeneratorKind.Path, "Путь Pₙ", "n вершин в цепочку.", [new("Вершин n", 10, 2, MaxVertices)]),
        new(GraphGeneratorKind.Cycle, "Цикл Cₙ", "Замкнутая цепочка из n вершин.", [new("Вершин n", 12, 3, MaxVertices)]),
        new(GraphGeneratorKind.Complete, "Полный граф Kₙ", "Все пары вершин; не более 632 вершин (200 000 рёбер).", [new("Вершин n", 8, 2, 632)]),
        new(GraphGeneratorKind.Star, "Звезда Sₙ", "Центр и n листьев.", [new("Листьев n", 12, 1, MaxVertices - 1)]),
        new(GraphGeneratorKind.Wheel, "Колесо Wₙ", "Цикл из n вершин и центр, соединённый со всеми.", [new("Вершин в ободе n", 12, 3, MaxVertices - 1)]),
        new(GraphGeneratorKind.CompleteBipartite, "Полный двудольный Kₘ,ₙ", "Доли m и n, все связи между долями; m·n ≤ 200 000.",
            [new("Доля m", 3, 1, MaxVertices - 1), new("Доля n", 4, 1, MaxVertices - 1)]),
        new(GraphGeneratorKind.GeneralizedPetersen, "Обобщённый Петерсена GP(n, k)", "Внешний n-угольник, внутренняя звезда {n/k} и n спиц. GP(5, 2) — граф Петерсена, GP(10, 2) — додекаэдр; k < n/2.",
            [new("Вершин в ободе n", 8, 3, 5000), new("Шаг звезды k", 3, 1, 2499)]),
        new(GraphGeneratorKind.Hypercube, "Гиперкуб Qₙ", "2ⁿ вершин — двоичные строки длины n; рёбра между строками, различающимися одним битом. Группа — число единиц.", [new("Размерность n", 4, 1, 13)]),
        new(GraphGeneratorKind.Grid, "Решётка a × b × c", "Прямоугольная решётка; c = 1 — плоская.",
            [new("Длина a", 8, 1, MaxVertices), new("Длина b", 8, 1, MaxVertices), new("Длина c", 1, 1, 100)]),
        new(GraphGeneratorKind.Torus, "Тор a × b × c", "Решётка с замкнутыми краями (по осям длиной от 3). При c = 1 в пространстве вершины лежат на поверхности тора.",
            [new("Длина a", 12, 1, MaxVertices), new("Длина b", 8, 1, MaxVertices), new("Длина c", 1, 1, 100)]),
        new(GraphGeneratorKind.Tree, "Полное дерево", "Каждая вершина, кроме листьев, имеет b потомков; глубина d. Группа — уровень.",
            [new("Ветвление b", 2, 1, 20), new("Глубина d", 5, 0, 5000)]),
        new(GraphGeneratorKind.Kneser, "Граф Кнезера KG(n, k)", "Вершины — k-подмножества множества из n элементов; рёбра между непересекающимися. KG(5, 2) — граф Петерсена.",
            [new("Элементов n", 5, 2, 20), new("Размер k", 2, 1, 10)]),
        new(GraphGeneratorKind.ErdosRenyi, "Случайный Эрдёша—Реньи G(n, p)", "Каждая пара соединяется независимо с вероятностью p.",
            [new("Вершин n", 200, 1, MaxVertices), new("Вероятность p", .03, 0, 1, false)], UsesSeed: true),
        new(GraphGeneratorKind.RandomRegular, "Случайный d-регулярный", "У каждой вершины ровно d соседей; строится кольцевым графом и случайными перестановками рёбер. n·d чётно.",
            [new("Вершин n", 100, 3, MaxVertices), new("Степень d", 3, 1, 200)], UsesSeed: true),
        new(GraphGeneratorKind.BarabasiAlbert, "Барабаши—Альберт", "Начальный полный граф из m+1 вершин; каждая новая вершина присоединяется к m существующим с вероятностью, пропорциональной степени.",
            [new("Вершин n", 500, 3, MaxVertices), new("Связей новой вершины m", 3, 1, 50)], UsesSeed: true),
        new(GraphGeneratorKind.WattsStrogatz, "Малый мир Уоттса—Строгаца", "Кольцо, где каждая вершина связана с k соседями с каждой стороны; каждое ребро с вероятностью β перенаправляется на случайную вершину.",
            [new("Вершин n", 200, 5, MaxVertices), new("Соседей с каждой стороны k", 3, 1, 50), new("Вероятность β", .1, 0, 1, false)], UsesSeed: true),
        new(GraphGeneratorKind.BlockModel, "Стохастическая блочная модель", "Вершины делятся на равные группы; связь внутри группы с вероятностью p₁, между группами — p₂. Группа вершины — номер блока.",
            [new("Вершин n", 400, 2, MaxVertices), new("Групп", 4, 2, 64), new("Внутри группы p₁", .1, 0, 1, false), new("Между группами p₂", .005, 0, 1, false)], UsesSeed: true),
        new(GraphGeneratorKind.Geometric, "Случайный геометрический", "Точки равномерно в единичном квадрате или кубе; связь, если расстояние не больше r. Координаты используются как расположение.",
            [new("Вершин n", 300, 2, MaxVertices), new("Размерность (2 или 3)", 2, 2, 3), new("Радиус r", .1, .001, 1.8, false)], UsesSeed: true)];

    public static GraphGeneratorDefinition Definition(GraphGeneratorKind kind) => All.First(d => d.Kind == kind);

    /// <summary>
    /// Значения идут в порядке <see cref="GraphGeneratorDefinition.Parameters"/>. Положения возвращаются, если
    /// <paramref name="wantPositions"/> и у семейства есть наглядная раскладка; в плоском режиме — без глубины.
    /// </summary>
    public static GeneratedGraph Generate(GraphGeneratorKind kind, double[] values, int seed, bool flat, bool wantPositions, CancellationToken token = default,
        GraphOrientation orientation = GraphOrientation.None, GraphWeighting weighting = GraphWeighting.None)
    {
        var definition = Definition(kind);
        if (values.Length != definition.Parameters.Length) throw new ArgumentException("Число параметров не соответствует генератору.");
        for (int i = 0; i < values.Length; i++)
        {
            var p = definition.Parameters[i];
            if (!double.IsFinite(values[i]) || values[i] < p.Minimum || values[i] > p.Maximum || p.IsInteger && values[i] != Math.Floor(values[i]))
                throw new ArgumentException($"{p.Label}: допустимо {(p.IsInteger ? "целое число" : "число")} от {p.Minimum:G} до {p.Maximum:G}.");
        }
        int a = (int)values[0], b = values.Length > 1 ? (int)values[1] : 0, c = values.Length > 2 ? (int)values[2] : 0;
        var graph = kind switch {
            GraphGeneratorKind.Path => Path(a, flat),
            GraphGeneratorKind.Cycle => Cycle(a),
            GraphGeneratorKind.Complete => Complete(a),
            GraphGeneratorKind.Star => Star(a),
            GraphGeneratorKind.Wheel => Wheel(a),
            GraphGeneratorKind.CompleteBipartite => Bipartite(a, b),
            GraphGeneratorKind.GeneralizedPetersen => Petersen(a, b),
            GraphGeneratorKind.Hypercube => Hypercube(a),
            GraphGeneratorKind.Grid => Lattice(a, b, c, torus: false, flat),
            GraphGeneratorKind.Torus => Lattice(a, b, c, torus: true, flat),
            GraphGeneratorKind.Tree => Tree(a, b, flat),
            GraphGeneratorKind.Kneser => Kneser(a, b, token),
            GraphGeneratorKind.ErdosRenyi => ErdosRenyi(a, values[1], seed, token),
            GraphGeneratorKind.RandomRegular => RandomRegular(a, b, seed, token),
            GraphGeneratorKind.BarabasiAlbert => BarabasiAlbert(a, b, seed, token),
            GraphGeneratorKind.WattsStrogatz => WattsStrogatz(a, b, values[2], seed, token),
            GraphGeneratorKind.BlockModel => BlockModel(a, b, values[2], values[3], seed, token),
            GraphGeneratorKind.Geometric => Geometric(a, b, values[2], seed, flat, token),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)) };
        graph = Decorate(graph, orientation, weighting, seed);
        return wantPositions || graph.Positions is null ? graph : graph with { Positions = null, HasDepth = false };
    }

    /// <summary>
    /// Назначает направления и веса. «От меньшего номера к большему» даёт ациклический граф; случайные направления — произвольный.
    /// Веса — целые 1–9 или десятичные 0,1–10 с одним знаком; всё определяется seed.
    /// </summary>
    public static GeneratedGraph Decorate(GeneratedGraph graph, GraphOrientation orientation, GraphWeighting weighting, int seed)
    {
        if (orientation == GraphOrientation.None && weighting == GraphWeighting.None) return graph;
        var random = new Random(unchecked(seed * 7919 + 13));
        var edges = graph.Document.Edges.Select(e =>
        {
            int from = Math.Min(e.Source, e.Target), to = Math.Max(e.Source, e.Target);
            if (orientation == GraphOrientation.Random && random.Next(2) == 0) (from, to) = (to, from);
            double weight = weighting == GraphWeighting.Integers ? random.Next(1, 10) : weighting == GraphWeighting.Reals ? Math.Round(.1 + random.NextDouble() * 9.9, 1) : e.Weight;
            return orientation == GraphOrientation.None ? e with { Weight = weight } : new GraphConnection(from, to, weight);
        }).ToArray();
        var document = graph.Document with { Directed = orientation != GraphOrientation.None, Edges = edges };
        document.Validate();
        string notes = (orientation == GraphOrientation.None ? "" : orientation == GraphOrientation.Ascending ? " Ориентирован от меньшего номера к большему." : " Направления случайные.") +
            (weighting == GraphWeighting.Integers ? " Веса: целые 1–9." : weighting == GraphWeighting.Reals ? " Веса: 0,1–10." : "");
        return graph with { Document = document, Summary = graph.Summary + notes };
    }

    // ------------------------------------------------------------------ construction helpers

    private sealed class Edges(int n)
    {
        private readonly HashSet<long> _set = [];
        public readonly List<GraphConnection> List = [];
        public int Count => List.Count;
        public bool Contains(int a, int b) => _set.Contains(Key(a, b));
        public bool Add(int a, int b)
        {
            if (a == b || !_set.Add(Key(a, b))) return false;
            if (List.Count >= MaxEdges) throw new ArgumentException($"Граф получится слишком большим: рёбер больше {MaxEdges:N0} (предел своего графа).");
            List.Add(new(Math.Min(a, b), Math.Max(a, b))); return true;
        }
        private long Key(int a, int b) => a < b ? (long)a * n + b : (long)b * n + a;
    }

    private static void RequireSize(long vertices, long edges)
    {
        if (vertices > MaxVertices) throw new ArgumentException($"Граф получится слишком большим: {vertices:N0} вершин (предел своего графа — {MaxVertices:N0}).");
        if (edges > MaxEdges) throw new ArgumentException($"Граф получится слишком большим: {edges:N0} рёбер (предел своего графа — {MaxEdges:N0}).");
    }

    private static GeneratedGraph Make(string name, int n, IEnumerable<GraphConnection> edges, int[]? groups = null, Vector3[]? positions = null, bool hasDepth = false, string? extra = null)
    {
        var list = edges.ToArray();
        var document = new CustomGraphDocument {
            Name = name, NextId = n,
            Vertices = Enumerable.Range(0, n).Select(i => new GraphVertex(i, $"Вершина {i}", groups is null ? 0 : Math.Clamp(groups[i], 0, 255))).ToArray(),
            Edges = list };
        document.Validate();
        string summary = $"{name}: {GraphGeneratorText.Count(n, "вершина", "вершины", "вершин")}, {GraphGeneratorText.Count(list.Length, "ребро", "ребра", "рёбер")}" + (extra is null ? "." : ". " + extra);
        return new(document, positions, hasDepth, summary);
    }

    private static string Num(double x) => x.ToString("0.###", CultureInfo.InvariantCulture);
    private static Vector3[] Ring(int count, float radius, float phase = 0) =>
        Enumerable.Range(0, count).Select(i => new Vector3(MathF.Cos(phase + MathF.Tau * i / count), MathF.Sin(phase + MathF.Tau * i / count), 0) * radius).ToArray();

    // ------------------------------------------------------------------ deterministic families

    private static GeneratedGraph Path(int n, bool flat) =>
        Make($"Путь P{n}", n, Enumerable.Range(0, n - 1).Select(i => new GraphConnection(i, i + 1)), positions: Enumerable.Range(0, n).Select(i => new Vector3(i - (n - 1) / 2f, 0, 0)).ToArray());

    private static GeneratedGraph Cycle(int n) =>
        Make($"Цикл C{n}", n, Enumerable.Range(0, n).Select(i => new GraphConnection(i, (i + 1) % n)), positions: Ring(n, 1));

    private static GeneratedGraph Complete(int n)
    {
        RequireSize(n, (long)n * (n - 1) / 2);
        return Make($"Полный граф K{n}", n, Enumerable.Range(0, n).SelectMany(i => Enumerable.Range(i + 1, n - i - 1).Select(j => new GraphConnection(i, j))), positions: Ring(n, 1));
    }

    private static GeneratedGraph Star(int leaves)
    {
        RequireSize(leaves + 1, leaves);
        var positions = new[] { Vector3.Zero }.Concat(Ring(leaves, 1)).ToArray();
        return Make($"Звезда S{leaves}", leaves + 1, Enumerable.Range(1, leaves).Select(i => new GraphConnection(0, i)), positions: positions);
    }

    private static GeneratedGraph Wheel(int rim)
    {
        RequireSize(rim + 1, 2L * rim);
        var edges = Enumerable.Range(0, rim).SelectMany(i => new[] { new GraphConnection(i, (i + 1) % rim), new GraphConnection(i, rim) });
        return Make($"Колесо W{rim}", rim + 1, edges, positions: Ring(rim, 1).Append(Vector3.Zero).ToArray());
    }

    private static GeneratedGraph Bipartite(int m, int n)
    {
        RequireSize(m + (long)n, (long)m * n);
        var groups = Enumerable.Range(0, m + n).Select(i => i < m ? 0 : 1).ToArray();
        var edges = Enumerable.Range(0, m).SelectMany(i => Enumerable.Range(0, n).Select(j => new GraphConnection(i, m + j)));
        var positions = Enumerable.Range(0, m).Select(i => new Vector3(-1, i - (m - 1) / 2f, 0)).Concat(Enumerable.Range(0, n).Select(j => new Vector3(1, j - (n - 1) / 2f, 0))).ToArray();
        return Make($"Полный двудольный K{m},{n}", m + n, edges, groups, positions);
    }

    private static GeneratedGraph Petersen(int n, int k)
    {
        if (2 * k >= n) throw new ArgumentException($"Шаг звезды: нужно k < n/2, то есть не больше {(n - 1) / 2}. При k = n/2 внутренние рёбра совпадали бы.");
        var edges = new List<GraphConnection>();
        for (int i = 0; i < n; i++) { edges.Add(new(i, (i + 1) % n)); edges.Add(new(i, n + i)); edges.Add(new(n + i, n + (i + k) % n)); }
        var inner = new HashSet<(int, int)>(); var unique = edges.Where(e => inner.Add((Math.Min(e.Source, e.Target), Math.Max(e.Source, e.Target)))).ToArray();
        var groups = Enumerable.Range(0, 2 * n).Select(i => i < n ? 0 : 1).ToArray();
        return Make($"Обобщённый Петерсена GP({n}, {k})", 2 * n, unique, groups, Ring(n, 1).Concat(Ring(n, .5f)).ToArray());
    }

    private static GeneratedGraph Hypercube(int d)
    {
        int n = 1 << d; RequireSize(n, (long)d * n / 2);
        var edges = Enumerable.Range(0, n).SelectMany(v => Enumerable.Range(0, d).Where(bit => (v & (1 << bit)) == 0).Select(bit => new GraphConnection(v, v | (1 << bit))));
        return Make($"Гиперкуб Q{d}", n, edges, Enumerable.Range(0, n).Select(v => BitOperations.PopCount((uint)v)).ToArray());
    }

    private static GeneratedGraph Lattice(int a, int b, int c, bool torus, bool flat)
    {
        long total = (long)a * b * c; RequireSize(total, 3 * total);
        int n = (int)total; var edges = new Edges(n);
        int Id(int x, int y, int z) => x + a * (y + b * z);
        for (int z = 0; z < c; z++) for (int y = 0; y < b; y++) for (int x = 0; x < a; x++)
        {
            int v = Id(x, y, z);
            if (x + 1 < a) edges.Add(v, Id(x + 1, y, z)); else if (torus && a >= 3) edges.Add(v, Id(0, y, z));
            if (y + 1 < b) edges.Add(v, Id(x, y + 1, z)); else if (torus && b >= 3) edges.Add(v, Id(x, 0, z));
            if (z + 1 < c) edges.Add(v, Id(x, y, z + 1)); else if (torus && c >= 3) edges.Add(v, Id(x, y, 0));
        }
        var positions = new Vector3[n];
        bool embedded = torus && c == 1 && !flat && a >= 3 && b >= 3;
        for (int z = 0; z < c; z++) for (int y = 0; y < b; y++) for (int x = 0; x < a; x++)
        {
            if (embedded)
            {
                // Поверхность тора: большая окружность из a вершин, малая — из b.
                float u = MathF.Tau * x / a, w = MathF.Tau * y / b, big = 1.6f, small = .6f;
                positions[Id(x, y, z)] = new((big + small * MathF.Cos(w)) * MathF.Cos(u), (big + small * MathF.Cos(w)) * MathF.Sin(u), small * MathF.Sin(w));
            }
            else positions[Id(x, y, z)] = new(x - (a - 1) / 2f, y - (b - 1) / 2f, flat ? 0 : z - (c - 1) / 2f);
        }
        string size = c == 1 ? $"{a} × {b}" : $"{a} × {b} × {c}";
        return Make($"{(torus ? "Тор" : "Решётка")} {size}", n, edges.List, positions: positions, hasDepth: embedded || c > 1 && !flat);
    }

    private static GeneratedGraph Tree(int branching, int depth, bool flat)
    {
        long total = 0, level = 1;
        for (int d = 0; d <= depth; d++) { total += level; RequireSize(total, total - 1); level = branching == 1 ? 1 : level * branching; if (level > MaxVertices) level = MaxVertices + 1; }
        int n = (int)total; var edges = new List<GraphConnection>(); var groups = new int[n]; var positions = new Vector3[n];
        var counts = new List<int>(); long cursor = 0, width = 1;
        for (int d = 0; d <= depth; d++) { counts.Add((int)width); width = branching == 1 ? 1 : width * branching; }
        int index = 0, previousStart = 0;
        for (int d = 0; d <= depth; d++)
        {
            int start = index;
            for (int i = 0; i < counts[d]; i++, index++)
            {
                groups[index] = d; positions[index] = new(i - (counts[d] - 1) / 2f, -d * 1.5f, 0);
                if (d > 0) edges.Add(new(previousStart + i / branching, index));
            }
            previousStart = start; cursor += counts[d];
        }
        return Make($"Дерево b = {branching}, d = {depth}", n, edges, groups, positions);
    }

    private static GeneratedGraph Kneser(int n, int k, CancellationToken token)
    {
        if (2 * k > n) throw new ArgumentException($"Размер k не должен превышать n/2 ({n / 2}): иначе все подмножества пересекаются и рёбер нет.");
        double count = 1; for (int i = 1; i <= k; i++) count = count * (n - k + i) / i;
        RequireSize((long)Math.Round(count), 0);
        var sets = new List<int>();
        for (int mask = 0; mask < 1 << n; mask++) if (BitOperations.PopCount((uint)mask) == k) sets.Add(mask);
        var edges = new Edges(sets.Count);
        for (int i = 0; i < sets.Count; i++)
        {
            if ((i & 63) == 0) token.ThrowIfCancellationRequested();
            for (int j = i + 1; j < sets.Count; j++) if ((sets[i] & sets[j]) == 0) edges.Add(i, j);
        }
        return Make($"Граф Кнезера KG({n}, {k})", sets.Count, edges.List);
    }

    // ------------------------------------------------------------------ random families

    /// <summary>Перебор успешных испытаний с вероятностью p по линейным номерам 0…total−1 за O(число успехов) (Батагель—Брандес).</summary>
    private static void SkipSample(long total, double p, Random random, CancellationToken token, Action<long> hit)
    {
        if (p <= 0 || total <= 0) return;
        if (p >= 1) { for (long k = 0; k < total; k++) { if ((k & 4095) == 0) token.ThrowIfCancellationRequested(); hit(k); } return; }
        double logq = Math.Log(1 - p); long index = -1, steps = 0;
        while (true)
        {
            if ((++steps & 4095) == 0) token.ThrowIfCancellationRequested();
            index += 1 + (long)Math.Floor(Math.Log(1 - random.NextDouble()) / logq);
            if (index >= total || index < 0) break;
            hit(index);
        }
    }

    private static (int, int) Triangle(long k)
    {
        long v = (long)((1 + Math.Sqrt(1 + 8.0 * k)) / 2);
        while (v * (v - 1) / 2 > k) v--;
        while ((v + 1) * v / 2 <= k) v++;
        return ((int)v, (int)(k - v * (v - 1) / 2));
    }

    private static GeneratedGraph ErdosRenyi(int n, double p, int seed, CancellationToken token)
    {
        double expected = p * n * (n - 1.0) / 2;
        if (expected > MaxEdges * 1.02) throw new ArgumentException($"Ожидается около {expected:N0} рёбер — больше предела {MaxEdges:N0}. Уменьшите p или n.");
        var random = new Random(seed); var edges = new Edges(n);
        SkipSample((long)n * (n - 1) / 2, p, random, token, k => { var (v, w) = Triangle(k); edges.Add(v, w); });
        return Make($"Эрдёш—Реньи G({n}, {Num(p)})", n, edges.List, extra: $"Ожидалось около {expected:N0} рёбер; seed {seed}.");
    }

    private static GeneratedGraph RandomRegular(int n, int d, int seed, CancellationToken token)
    {
        if (d >= n) throw new ArgumentException($"Степень d должна быть меньше числа вершин ({n - 1} или меньше).");
        if (((long)n * d & 1) != 0) throw new ArgumentException("Произведение n·d должно быть чётным: сумма степеней равна удвоенному числу рёбер.");
        RequireSize(n, (long)n * d / 2);
        var edges = new Edges(n);
        for (int i = 0; i < n; i++) for (int s = 1; s <= d / 2; s++) edges.Add(i, (i + s) % n);
        if (d % 2 == 1) for (int i = 0; i < n / 2; i++) edges.Add(i, i + n / 2);
        // Двойные перестановки рёбер сохраняют все степени; простота графа проверяется при каждой замене.
        var list = edges.List.Select(e => (A: e.Source, B: e.Target)).ToArray(); var set = list.Select(e => (long)e.A * n + e.B).ToHashSet();
        var random = new Random(seed); long attempts = 10L * list.Length;
        long Key(int x, int y) => x < y ? (long)x * n + y : (long)y * n + x;
        for (long t = 0; t < attempts; t++)
        {
            if ((t & 8191) == 0) token.ThrowIfCancellationRequested();
            int i = random.Next(list.Length), j = random.Next(list.Length); if (i == j) continue;
            var (a, b) = list[i]; var (c, e) = list[j]; if (random.Next(2) == 0) (c, e) = (e, c);
            if (a == e || c == b || a == c || b == e || set.Contains(Key(a, e)) || set.Contains(Key(c, b))) continue;
            set.Remove(Key(a, b)); set.Remove(Key(c, e)); set.Add(Key(a, e)); set.Add(Key(c, b));
            list[i] = (Math.Min(a, e), Math.Max(a, e)); list[j] = (Math.Min(c, b), Math.Max(c, b));
        }
        return Make($"Случайный {d}-регулярный, n = {n}", n, list.Select(e => new GraphConnection(e.A, e.B)), extra: $"seed {seed}.");
    }

    private static GeneratedGraph BarabasiAlbert(int n, int m, int seed, CancellationToken token)
    {
        if (n <= m) throw new ArgumentException($"Вершин должно быть больше, чем связей новой вершины m ({m}).");
        RequireSize(n, (long)m * (m + 1) / 2 + (long)(n - m - 1) * m);
        var random = new Random(seed); var edges = new Edges(n); var stubs = new List<int>();
        for (int i = 0; i <= m; i++) for (int j = i + 1; j <= m; j++) { edges.Add(i, j); stubs.Add(i); stubs.Add(j); }
        var chosen = new HashSet<int>();
        for (int v = m + 1; v < n; v++)
        {
            if ((v & 255) == 0) token.ThrowIfCancellationRequested();
            chosen.Clear();
            while (chosen.Count < m) chosen.Add(stubs[random.Next(stubs.Count)]);
            foreach (int u in chosen.Order()) { edges.Add(v, u); stubs.Add(v); stubs.Add(u); }
        }
        return Make($"Барабаши—Альберт, n = {n}, m = {m}", n, edges.List, extra: $"seed {seed}.");
    }

    private static GeneratedGraph WattsStrogatz(int n, int k, double beta, int seed, CancellationToken token)
    {
        if (2 * k >= n) throw new ArgumentException($"Соседей с каждой стороны k должно быть меньше n/2 (не больше {(n - 1) / 2}).");
        RequireSize(n, (long)n * k);
        var random = new Random(seed); var edges = new Edges(n); var lattice = new List<(int, int)>();
        for (int i = 0; i < n; i++) for (int s = 1; s <= k; s++) { edges.Add(i, (i + s) % n); lattice.Add((i, (i + s) % n)); }
        var present = edges.List.Select(e => (long)e.Source * n + e.Target).ToHashSet();
        long Key(int x, int y) => x < y ? (long)x * n + y : (long)y * n + x;
        var result = new List<(int, int)>(lattice.Count); int rewired = 0;
        foreach (var (a, b) in lattice)
        {
            if ((result.Count & 1023) == 0) token.ThrowIfCancellationRequested();
            if (random.NextDouble() < beta)
            {
                // Конец b заменяется вершиной, не совпадающей с a и ещё не связанной с ней; если свободных нет — ребро остаётся.
                for (int attempt = 0; attempt < 100; attempt++)
                {
                    int w = random.Next(n);
                    if (w == a || present.Contains(Key(a, w))) continue;
                    present.Remove(Key(a, b)); present.Add(Key(a, w)); result.Add((a, w)); rewired++; goto next;
                }
            }
            result.Add((a, b)); next:;
        }
        return Make($"Уоттс—Строгац, n = {n}, k = {k}, β = {Num(beta)}", n, result.Select(e => new GraphConnection(e.Item1, e.Item2)), positions: Ring(n, 1),
            extra: $"Перенаправлено рёбер: {rewired:N0}; seed {seed}.");
    }

    private static GeneratedGraph BlockModel(int n, int blocks, double inside, double between, int seed, CancellationToken token)
    {
        if (blocks > n) throw new ArgumentException("Групп не может быть больше, чем вершин.");
        var group = Enumerable.Range(0, n).Select(i => (int)((long)i * blocks / n)).ToArray();
        var start = new int[blocks + 1];
        for (int i = 0; i < n; i++) start[group[i] + 1]++;
        for (int g = 0; g < blocks; g++) start[g + 1] += start[g];
        double expected = 0;
        for (int g = 0; g < blocks; g++)
        {
            long size = start[g + 1] - start[g]; expected += inside * size * (size - 1) / 2;
            for (int h = g + 1; h < blocks; h++) expected += between * size * (start[h + 1] - start[h]);
        }
        if (expected > MaxEdges * 1.02) throw new ArgumentException($"Ожидается около {expected:N0} рёбер — больше предела {MaxEdges:N0}. Уменьшите вероятности или n.");
        var random = new Random(seed); var edges = new Edges(n);
        for (int g = 0; g < blocks; g++)
        {
            int baseG = start[g], sizeG = start[g + 1] - start[g];
            SkipSample((long)sizeG * (sizeG - 1) / 2, inside, random, token, k => { var (v, w) = Triangle(k); edges.Add(baseG + v, baseG + w); });
            for (int h = g + 1; h < blocks; h++)
            {
                int baseH = start[h], sizeH = start[h + 1] - start[h];
                SkipSample((long)sizeG * sizeH, between, random, token, k => edges.Add(baseG + (int)(k / sizeH), baseH + (int)(k % sizeH)));
            }
        }
        return Make($"Блочная модель, n = {n}, групп {blocks}", n, edges.List, group, extra: $"Ожидалось около {expected:N0} рёбер; seed {seed}.");
    }

    private static GeneratedGraph Geometric(int n, int dimension, double radius, int seed, bool flat, CancellationToken token)
    {
        var random = new Random(seed); var points = new Vector3[n]; int dims = flat ? 2 : dimension;
        for (int i = 0; i < n; i++) points[i] = new((float)random.NextDouble(), (float)random.NextDouble(), dims == 3 ? (float)random.NextDouble() : 0);
        var cells = new Dictionary<(int, int, int), List<int>>(); float cell = (float)radius;
        (int, int, int) Cell(Vector3 p) => ((int)(p.X / cell), (int)(p.Y / cell), (int)(p.Z / cell));
        for (int i = 0; i < n; i++) { var key = Cell(points[i]); if (!cells.TryGetValue(key, out var list)) cells[key] = list = []; list.Add(i); }
        var edges = new Edges(n); float limit = (float)(radius * radius);
        for (int i = 0; i < n; i++)
        {
            if ((i & 255) == 0) token.ThrowIfCancellationRequested();
            var (cx, cy, cz) = Cell(points[i]);
            for (int dx = -1; dx <= 1; dx++) for (int dy = -1; dy <= 1; dy++) for (int dz = dims == 3 ? -1 : 0; dz <= (dims == 3 ? 1 : 0); dz++)
                if (cells.TryGetValue((cx + dx, cy + dy, cz + dz), out var near))
                    foreach (int j in near) if (j > i && Vector3.DistanceSquared(points[i], points[j]) <= limit) edges.Add(i, j);
        }
        return Make($"Геометрический, n = {n}, r = {Num(radius)}", n, edges.List, positions: points, hasDepth: dims == 3, extra: $"{dims}D; seed {seed}.");
    }
}

internal static class GraphGeneratorText
{
    /// <summary>«1 ребро», «3 ребра», «5 рёбер».</summary>
    public static string Count(int n, string one, string few, string many)
    {
        int tens = n % 100, units = n % 10;
        string word = tens is >= 11 and <= 14 ? many : units == 1 ? one : units is >= 2 and <= 4 ? few : many;
        return $"{n.ToString("N0", CultureInfo.GetCultureInfo("ru-RU"))} {word}";
    }
}
