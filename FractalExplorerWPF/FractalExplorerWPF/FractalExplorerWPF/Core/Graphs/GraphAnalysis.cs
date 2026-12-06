using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using FractalExplorerWPF.Models;

namespace FractalExplorerWPF.Core.Graphs;

/// <summary>Общие показатели графа. Даже приближённые значения детерминированы: выборка вершин фиксирована.</summary>
public sealed record GraphSummary(
    int Vertices, int Edges, double Density, double AverageDegree, int MinDegree, int MaxDegree, int Isolated,
    int Components, int LargestComponent, long Triangles, double AverageClustering, double Transitivity, int Degeneracy,
    int Diameter, double AveragePath, bool PathsApproximate, int[] DegreeHistogram);

public sealed record GraphCommunities(int[] Labels, int Count, int NonTrivial, double Modularity, int[] Sizes);

/// <summary>
/// Анализ неизменяемой топологии. Все расчёты ленивые, кэшируются на объекте <see cref="KnownGraph"/> и не зависят
/// от положения вершин. Отменённый расчёт ничего не сохраняет.
/// </summary>
public sealed class GraphAnalysis
{
    /// <summary>До этого числа вершин пути и посредничество считаются точно; дальше — от фиксированной выборки.</summary>
    public const int ExactLimit = 1000;
    public const int PivotCount = 384;
    private readonly int _exactLimit = ExactLimit, _pivotCount = PivotCount;
    private const int Chunks = 4;

    private static readonly ConditionalWeakTable<KnownGraph, GraphAnalysis> Cache = new();
    public static GraphAnalysis Of(KnownGraph graph) => Cache.GetValue(graph, g => new GraphAnalysis(g));

    private readonly KnownGraph _graph;
    private readonly int[][] _adjacency;
    // Расчёт идёт под _lock; чтение готовых значений и IsReady замков не берут, чтобы не задерживать интерфейс.
    private readonly object _lock = new();
    private readonly ConcurrentDictionary<GraphMetric, double[]> _values = new();
    private volatile int[]? _components, _componentSizes;
    private int[]? _pivots;
    private volatile GraphSummary? _summary;
    private volatile GraphCommunities? _communities;
    private (double[] Clustering, long Triangles)? _triangles;
    private int[]? _core;

    /// <summary>Отдельный, некэшируемый анализ с другими порогами — для сверки приближения с точным расчётом.</summary>
    public static GraphAnalysis Create(KnownGraph graph, int exactLimit, int pivotCount) => new(graph, exactLimit, pivotCount);

    private GraphAnalysis(KnownGraph graph, int exactLimit = ExactLimit, int pivotCount = PivotCount)
    {
        _graph = graph; _exactLimit = Math.Max(1, exactLimit); _pivotCount = Math.Max(1, pivotCount);
        _adjacency = graph.Neighbors.Select(n => n.Distinct().Order().ToArray()).ToArray();
    }

    public int Count => _adjacency.Length;
    public bool IsApproximate => Count > _exactLimit;

    // ------------------------------------------------------------------ cached access

    /// <summary>Значение уже рассчитано (дёшево получить без ожидания).</summary>
    public bool IsReady(GraphMetric metric)
    {
        return metric switch {
            GraphMetric.Degree => true,
            GraphMetric.Community => _communities is not null,
            GraphMetric.Component => _components is not null,
            _ => _values.ContainsKey(metric) };
    }

    /// <summary>Исходные значения показателя (степень, число, ранг сообщества и т. п.).</summary>
    public double[] Values(GraphMetric metric, CancellationToken token = default)
    {
        if (_values.TryGetValue(metric, out var cached)) return cached;
        lock (_lock)
        {
            if (_values.TryGetValue(metric, out var ready)) return ready;
            var values = metric switch {
                GraphMetric.Degree => _adjacency.Select(a => (double)a.Length).ToArray(),
                GraphMetric.Coreness => CoreNumbers().Select(c => (double)c).ToArray(),
                GraphMetric.Clustering => Triangles(token).Clustering,
                GraphMetric.PageRank => PageRank(token),
                GraphMetric.Closeness => Closeness(token),
                GraphMetric.Betweenness => Betweenness(token),
                GraphMetric.Community => Communities(token).Labels.Select(c => (double)c).ToArray(),
                GraphMetric.Component => Components().Select(c => (double)c).ToArray(),
                _ => throw new ArgumentOutOfRangeException(nameof(metric)) };
            return _values[metric] = values;
        }
    }

    private readonly ConcurrentDictionary<GraphMetric, float[]> _normalized = new();

    /// <summary>Значения 0…1 для окраски и размера. Степень сохраняет прежнюю шкалу «степень / максимум». Массив общий — не менять.</summary>
    public float[] Normalized(GraphMetric metric, CancellationToken token = default)
    {
        if (_normalized.TryGetValue(metric, out var cached)) return cached;
        var values = Values(metric, token);
        var result = new float[values.Length];
        if (values.Length == 0) return result;
        switch (metric)
        {
            case GraphMetric.Community or GraphMetric.Component:
                // Номера идут по убыванию размера: крупнейшая группа — начало палитры.
                double last = Math.Max(1, values.Max());
                for (int i = 0; i < result.Length; i++) result[i] = (float)(values[i] / last);
                break;
            case GraphMetric.Closeness:
            {
                double lo = values.Min(), hi = values.Max();
                for (int i = 0; i < result.Length; i++) result[i] = hi - lo < 1e-12 ? 0 : (float)((values[i] - lo) / (hi - lo));
                break;
            }
            default:
            {
                double max = values.Max();
                // Тяжёлые хвосты (PageRank, посредничество) сжимаются корнем, иначе почти все вершины неразличимы.
                bool root = metric is GraphMetric.PageRank or GraphMetric.Betweenness;
                for (int i = 0; i < result.Length; i++)
                {
                    double t = max <= 0 ? 0 : values[i] / max;
                    result[i] = (float)(root ? Math.Sqrt(t) : t);
                }
                break;
            }
        }
        return _normalized[metric] = result;
    }

    /// <summary>Канал цвета: null означает прежнюю окраску по степени. Рассчитывает показатель при первом обращении.</summary>
    public static float[]? ColorChannel(ForceGraphSettings s, KnownGraph graph, CancellationToken token = default) =>
        s.ColorMetric == GraphMetric.Degree ? null : Of(graph).Normalized(s.ColorMetric, token);

    public const float MinimumScale = .5f, MaximumScale = 2.2f;
    /// <summary>Множители радиуса вершин; null — все вершины одного размера. Выбранная вершина увеличивается отдельно.</summary>
    public static float[]? SizeScales(ForceGraphSettings s, KnownGraph graph, CancellationToken token = default)
    {
        if (s.SizeMetric is not { } metric) return null;
        var analysis = Of(graph);
        if (analysis._scales.TryGetValue(metric, out var cached)) return cached;
        var t = analysis.Normalized(metric, token);
        return analysis._scales[metric] = t.Select(v => MinimumScale + (MaximumScale - MinimumScale) * v).ToArray();
    }
    private readonly ConcurrentDictionary<GraphMetric, float[]> _scales = new();

    /// <summary>Место вершины среди всех (1 — наибольшее значение). Равные значения делят одно место.</summary>
    public int Rank(GraphMetric metric, int vertex, CancellationToken token = default)
    {
        var values = Values(metric, token);
        double v = values[vertex]; int better = 0;
        foreach (double x in values) if (x > v + 1e-15) better++;
        return better + 1;
    }

    // ------------------------------------------------------------------ components and cores

    public int[] Components()
    {
        if (_components is { } ready) return ready;
        lock (_lock)
        {
            if (_components is not null) return _components;
            int n = Count; var raw = new int[n]; Array.Fill(raw, -1);
            var sizes = new List<int>(); var queue = new Queue<int>();
            for (int s = 0; s < n; s++)
            {
                if (raw[s] >= 0) continue;
                int id = sizes.Count, size = 0; raw[s] = id; queue.Enqueue(s);
                while (queue.TryDequeue(out int a)) { size++; foreach (int b in _adjacency[a]) if (raw[b] < 0) { raw[b] = id; queue.Enqueue(b); } }
                sizes.Add(size);
            }
            // Нумерация по убыванию размера; при равенстве — по первой вершине (уже в порядке id).
            int[] order = Enumerable.Range(0, sizes.Count).OrderByDescending(i => sizes[i]).ThenBy(i => i).ToArray();
            var rank = new int[sizes.Count]; for (int i = 0; i < order.Length; i++) rank[order[i]] = i;
            _componentSizes = order.Select(i => sizes[i]).ToArray();
            return _components = raw.Select(c => rank[c]).ToArray();
        }
    }
    public int[] ComponentSizes() { Components(); return _componentSizes!; }

    private int[] CoreNumbers()
    {
        if (_core is not null) return _core;
        // Batagelj–Zaversnik: O(V + E).
        int n = Count; var degree = _adjacency.Select(a => a.Length).ToArray();
        int max = n == 0 ? 0 : degree.Max();
        var bin = new int[max + 2];
        foreach (int d in degree) bin[d]++;
        int start = 0; for (int d = 0; d <= max; d++) { int c = bin[d]; bin[d] = start; start += c; }
        var position = new int[n]; var vertex = new int[n];
        for (int v = 0; v < n; v++) { position[v] = bin[degree[v]]++; vertex[position[v]] = v; }
        for (int d = max; d >= 1; d--) bin[d] = bin[d - 1]; bin[0] = 0;
        for (int i = 0; i < n; i++)
        {
            int v = vertex[i];
            foreach (int u in _adjacency[v])
            {
                if (degree[u] <= degree[v]) continue;
                int du = degree[u], pu = position[u], pw = bin[du], w = vertex[pw];
                if (u != w) { position[u] = pw; position[w] = pu; vertex[pu] = w; vertex[pw] = u; }
                bin[du]++; degree[u]--;
            }
        }
        return _core = degree;
    }

    // ------------------------------------------------------------------ triangles

    private (double[] Clustering, long Triangles) Triangles(CancellationToken token)
    {
        if (_triangles is { } ready) return ready;
        int n = Count; var triangles = new long[n];
        // Ориентация от меньшей степени к большей даёт O(E·√E) без перебора всех пар соседей.
        int[] rank = Enumerable.Range(0, n).OrderBy(v => _adjacency[v].Length).ThenBy(v => v).ToArray();
        var order = new int[n]; for (int i = 0; i < n; i++) order[rank[i]] = i;
        var forward = new int[n][];
        for (int v = 0; v < n; v++) forward[v] = _adjacency[v].Where(u => order[u] > order[v]).ToArray();
        var mark = new int[n]; Array.Fill(mark, -1);
        long total = 0;
        for (int u = 0; u < n; u++)
        {
            if ((u & 255) == 0) token.ThrowIfCancellationRequested();
            foreach (int v in forward[u]) mark[v] = u;
            foreach (int v in forward[u])
                foreach (int w in forward[v])
                    if (mark[w] == u) { triangles[u]++; triangles[v]++; triangles[w]++; total++; }
        }
        var clustering = new double[n];
        for (int v = 0; v < n; v++) { long d = _adjacency[v].Length; clustering[v] = d < 2 ? 0 : 2.0 * triangles[v] / (d * (d - 1)); }
        var result = (clustering, total);
        _triangles = result; return result;
    }

    // ------------------------------------------------------------------ PageRank

    private double[] PageRank(CancellationToken token)
    {
        int n = Count; const double damping = .85;
        if (n == 0) return [];
        var rank = new double[n]; Array.Fill(rank, 1.0 / n);
        var next = new double[n];
        for (int iteration = 0; iteration < 200; iteration++)
        {
            token.ThrowIfCancellationRequested();
            double dangling = 0;
            for (int v = 0; v < n; v++) if (_adjacency[v].Length == 0) dangling += rank[v];
            double basis = (1 - damping) / n + damping * dangling / n;
            Array.Fill(next, basis);
            for (int v = 0; v < n; v++)
            {
                var neighbors = _adjacency[v]; if (neighbors.Length == 0) continue;
                double share = damping * rank[v] / neighbors.Length;
                foreach (int u in neighbors) next[u] += share;
            }
            double change = 0; for (int v = 0; v < n; v++) change += Math.Abs(next[v] - rank[v]);
            (rank, next) = (next, rank);
            if (change < 1e-12) break;
        }
        return rank;
    }

    // ------------------------------------------------------------------ pivots, closeness, betweenness

    /// <summary>Фиксированный набор источников: все вершины или равномерная выборка плюс по одной вершине каждой компоненты.</summary>
    private int[] Pivots()
    {
        if (_pivots is not null) return _pivots;
        int n = Count;
        if (n <= _exactLimit) return _pivots = Enumerable.Range(0, n).ToArray();
        var set = new SortedSet<int>();
        for (int i = 0; i < _pivotCount; i++) set.Add((int)((long)i * n / _pivotCount));
        var components = Components(); var seen = new HashSet<int>();
        foreach (int c in set) seen.Add(components[c]);
        for (int v = 0; v < n; v++) if (seen.Add(components[v])) set.Add(v);
        return _pivots = [.. set];
    }

    private static int Bfs(int[][] adjacency, int source, int[] distance, int[] queue)
    {
        Array.Fill(distance, -1); distance[source] = 0; queue[0] = source; int head = 0, tail = 1;
        while (head < tail)
        {
            int a = queue[head++];
            foreach (int b in adjacency[a]) if (distance[b] < 0) { distance[b] = distance[a] + 1; queue[tail++] = b; }
        }
        return tail;
    }

    private double[] Closeness(CancellationToken token)
    {
        int n = Count; var pivots = Pivots(); var components = Components(); var sizes = ComponentSizes();
        var sum = new double[n]; var count = new int[n];
        RunChunks(pivots, token, (chunk, sources) =>
        {
            var distance = new int[n]; var queue = new int[n];
            var localSum = new double[n]; var localCount = new int[n];
            foreach (int s in sources)
            {
                token.ThrowIfCancellationRequested();
                int reached = Bfs(_adjacency, s, distance, queue);
                for (int i = 1; i < reached; i++) { int v = queue[i]; localSum[v] += distance[v]; localCount[v]++; }
                // Расстояние от источника до самого себя в среднее не входит (цикл начинается с i = 1).
            }
            return (localSum, localCount);
        }, (a, b) => { for (int v = 0; v < n; v++) { sum[v] += a[v]; count[v] += b[v]; } });
        var result = new double[n];
        for (int v = 0; v < n; v++)
        {
            int reach = sizes[components[v]];
            if (reach <= 1 || count[v] == 0) continue;
            double mean = sum[v] / count[v];
            // Вассерман—Фауст: доля достижимых вершин, делённая на среднее расстояние до них.
            result[v] = (double)(reach - 1) / Math.Max(1, n - 1) / mean;
        }
        return result;
    }

    private double[] Betweenness(CancellationToken token)
    {
        int n = Count; var pivots = Pivots(); var total = new double[n];
        RunChunks(pivots, token, (chunk, sources) =>
        {
            var distance = new int[n]; var order = new int[n]; var sigma = new double[n]; var delta = new double[n];
            var local = new double[n];
            foreach (int s in sources)
            {
                token.ThrowIfCancellationRequested();
                Array.Fill(distance, -1); Array.Clear(sigma); Array.Clear(delta);
                distance[s] = 0; sigma[s] = 1; order[0] = s; int head = 0, tail = 1;
                while (head < tail)
                {
                    int a = order[head++];
                    foreach (int b in _adjacency[a])
                    {
                        if (distance[b] < 0) { distance[b] = distance[a] + 1; order[tail++] = b; }
                        if (distance[b] == distance[a] + 1) sigma[b] += sigma[a];
                    }
                }
                for (int i = tail - 1; i > 0; i--)
                {
                    int w = order[i];
                    double coefficient = (1 + delta[w]) / sigma[w];
                    foreach (int v in _adjacency[w]) if (distance[v] == distance[w] - 1) delta[v] += sigma[v] * coefficient;
                    local[w] += delta[w];
                }
            }
            return (local, 0);
        }, (a, _) => { for (int v = 0; v < n; v++) total[v] += a[v]; });
        // Неориентированный граф считает каждую пару дважды; выборка пересчитывается на все источники; шкала 0…1.
        double scale = (double)n / pivots.Length * .5;
        double pairs = n > 2 ? (n - 1.0) * (n - 2) / 2 : 1;
        for (int v = 0; v < n; v++) total[v] = total[v] * scale / pairs;
        return total;
    }

    /// <summary>Источники делятся между четырьмя фрагментами независимо от числа ядер: сумма всегда считается в одном порядке.</summary>
    private static void RunChunks<TValue, TCount>(int[] sources, CancellationToken token, Func<int, int[], (TValue, TCount)> work, Action<TValue, TCount> merge)
    {
        var parts = new (TValue, TCount)[Chunks];
        int degree = Math.Clamp(Environment.ProcessorCount / 2, 1, Chunks);
        Parallel.For(0, Chunks, new ParallelOptions { MaxDegreeOfParallelism = degree, CancellationToken = token }, chunk =>
        {
            var mine = sources.Where((_, i) => i % Chunks == chunk).ToArray();
            parts[chunk] = work(chunk, mine);
        });
        foreach (var (a, b) in parts) merge(a, b);
    }

    // ------------------------------------------------------------------ summary

    public GraphSummary Summary(CancellationToken token = default)
    {
        if (_summary is { } ready) return ready;
        lock (_lock)
        {
            if (_summary is not null) return _summary;
            int n = Count, m = _graph.Edges.Length;
            var degrees = _adjacency.Select(a => a.Length).ToArray();
            var components = Components(); var sizes = ComponentSizes();
            var (clustering, triangles) = Triangles(token);
            long wedges = degrees.Sum(d => (long)d * (d - 1) / 2);
            // Диаметр и средний путь — по самой большой компоненте; для крупных сетей — от выборки источников.
            int giant = sizes[0], diameter = 0; double pathSum = 0; long pathCount = 0;
            var distance = new int[n]; var queue = new int[n];
            var sources = Pivots().Where(v => components[v] == 0).ToArray();
            if (giant > 1 && sources.Length == 0) sources = [Array.IndexOf(components, 0)];
            foreach (int s in sources)
            {
                token.ThrowIfCancellationRequested();
                int reached = Bfs(_adjacency, s, distance, queue);
                for (int i = 1; i < reached; i++) { int d = distance[queue[i]]; pathSum += d; pathCount++; if (d > diameter) diameter = d; }
            }
            if (n > _exactLimit)
            {
                // Двойной обход улучшает нижнюю оценку диаметра: от самой дальней вершины.
                int far = sources.Length == 0 ? 0 : sources[0];
                for (int round = 0; round < 3; round++)
                {
                    token.ThrowIfCancellationRequested();
                    int reached = Bfs(_adjacency, far, distance, queue);
                    far = queue[reached - 1]; diameter = Math.Max(diameter, distance[far]);
                }
            }
            var histogram = new int[(n == 0 ? 0 : degrees.Max()) + 1];
            foreach (int d in degrees) histogram[d]++;
            var core = CoreNumbers();
            return _summary = new GraphSummary(n, m, n < 2 ? 0 : 2.0 * m / ((double)n * (n - 1)), n == 0 ? 0 : 2.0 * m / n,
                n == 0 ? 0 : degrees.Min(), n == 0 ? 0 : degrees.Max(), degrees.Count(d => d == 0), sizes.Length, giant, triangles,
                n == 0 ? 0 : clustering.Average(), wedges == 0 ? 0 : 3.0 * triangles / wedges, n == 0 ? 0 : core.Max(),
                diameter, pathCount == 0 ? 0 : pathSum / pathCount, n > _exactLimit, histogram);
        }
    }

    // ------------------------------------------------------------------ Louvain

    public GraphCommunities Communities(CancellationToken token = default)
    {
        if (_communities is { } ready) return ready;
        lock (_lock) return _communities ??= Louvain(token);
    }

    private GraphCommunities Louvain(CancellationToken token)
    {
        int n = Count; long edgeCount = _graph.Edges.Length;
        if (n == 0) return new([], 0, 0, 0, []);
        // Уровень: списки соседей с весами, петли хранятся отдельно (каждая — вес w, вносит 2w в степень).
        var level = new Level(_adjacency.Select(a => a.ToArray()).ToArray(), _adjacency.Select(a => a.Select(_ => 1.0).ToArray()).ToArray(), new double[n]);
        var membership = Enumerable.Range(0, n).ToArray();
        double twoM = 2.0 * edgeCount;
        if (edgeCount > 0)
            for (int pass = 0; pass < 32; pass++)
            {
                token.ThrowIfCancellationRequested();
                var community = LocalMoving(level, twoM, token, out bool moved);
                if (!moved && pass > 0) break;
                // Пересчёт в плотные номера и агрегация сообществ в вершины следующего уровня.
                var dense = new Dictionary<int, int>(); var map = new int[community.Length];
                for (int v = 0; v < community.Length; v++) { if (!dense.TryGetValue(community[v], out int id)) dense[community[v]] = id = dense.Count; map[v] = id; }
                for (int i = 0; i < n; i++) membership[i] = map[membership[i]];
                if (dense.Count == level.Count) break;
                level = Aggregate(level, map, dense.Count);
                if (!moved) break;
            }
        // Номера по убыванию размера, одиночные вершины и небольшие группы — в конце.
        var sizesRaw = new Dictionary<int, int>(); foreach (int c in membership) sizesRaw[c] = sizesRaw.GetValueOrDefault(c) + 1;
        var first = new Dictionary<int, int>(); for (int v = 0; v < n; v++) first.TryAdd(membership[v], v);
        int[] order = sizesRaw.Keys.OrderByDescending(c => sizesRaw[c]).ThenBy(c => first[c]).ToArray();
        var final = new Dictionary<int, int>(); for (int i = 0; i < order.Length; i++) final[order[i]] = i;
        var labels = membership.Select(c => final[c]).ToArray();
        var sizes = order.Select(c => sizesRaw[c]).ToArray();
        return new(labels, sizes.Length, sizes.Count(s => s > 1), Modularity(labels, sizes.Length), sizes);
    }

    private sealed record Level(int[][] Neighbors, double[][] Weights, double[] Loops)
    {
        public int Count => Neighbors.Length;
        public double Strength(int v) { double s = 2 * Loops[v]; foreach (double w in Weights[v]) s += w; return s; }
    }

    private static int[] LocalMoving(Level level, double twoM, CancellationToken token, out bool movedAny)
    {
        int n = level.Count; var community = Enumerable.Range(0, n).ToArray();
        var strength = new double[n]; for (int v = 0; v < n; v++) strength[v] = level.Strength(v);
        var total = (double[])strength.Clone();
        var linked = new double[n]; var stamp = new int[n]; var touched = new List<int>(); int tick = 0;
        movedAny = false;
        for (int round = 0; round < 50; round++)
        {
            token.ThrowIfCancellationRequested();
            bool moved = false;
            for (int v = 0; v < n; v++)
            {
                int current = community[v]; tick++;
                touched.Clear(); stamp[current] = tick; linked[current] = 0; touched.Add(current);
                var neighbors = level.Neighbors[v]; var weights = level.Weights[v];
                for (int i = 0; i < neighbors.Length; i++)
                {
                    int c = community[neighbors[i]];
                    if (stamp[c] != tick) { stamp[c] = tick; linked[c] = 0; touched.Add(c); }
                    linked[c] += weights[i];
                }
                total[current] -= strength[v];
                // Выигрыш = связь с сообществом − tot·k / (2m). Остаться — вариант по умолчанию; порядок перебора задан порядком соседей.
                int best = current; double bestGain = linked[current] - total[current] * strength[v] / twoM;
                foreach (int c in touched)
                {
                    double gain = linked[c] - total[c] * strength[v] / twoM;
                    if (gain > bestGain + 1e-12) { best = c; bestGain = gain; }
                }
                total[best] += strength[v];
                if (best != current) { community[v] = best; moved = true; movedAny = true; }
            }
            if (!moved) break;
        }
        return community;
    }

    private static Level Aggregate(Level level, int[] map, int count)
    {
        var edges = new Dictionary<(int, int), double>(); var loops = new double[count];
        for (int v = 0; v < level.Count; v++)
        {
            int a = map[v]; loops[a] += level.Loops[v];
            for (int i = 0; i < level.Neighbors[v].Length; i++)
            {
                int b = map[level.Neighbors[v][i]]; double w = level.Weights[v][i];
                if (a == b) loops[a] += w / 2; // каждая внутренняя связь встречается с обеих сторон
                else edges[(a, b)] = edges.GetValueOrDefault((a, b)) + w;
            }
        }
        var lists = new List<(int, double)>[count]; for (int i = 0; i < count; i++) lists[i] = [];
        foreach (var ((a, b), w) in edges.OrderBy(e => e.Key)) lists[a].Add((b, w));
        return new(lists.Select(l => l.Select(e => e.Item1).ToArray()).ToArray(), lists.Select(l => l.Select(e => e.Item2).ToArray()).ToArray(), loops);
    }

    private double Modularity(int[] labels, int count)
    {
        double m = _graph.Edges.Length; if (m == 0) return 0;
        var inside = new double[count]; var degree = new double[count];
        foreach (var e in _graph.Edges) { degree[labels[e.A]]++; degree[labels[e.B]]++; if (labels[e.A] == labels[e.B]) inside[labels[e.A]]++; }
        double q = 0;
        for (int c = 0; c < count; c++) q += inside[c] / m - Math.Pow(degree[c] / (2 * m), 2);
        return q;
    }
}
