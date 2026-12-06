using System.Numerics;
using FractalExplorerWPF.Models;

namespace FractalExplorerWPF.Core.Graphs;

/// <summary>Рекомендуемые силы для динамической модели укладки.</summary>
public readonly record struct GraphForcePreset(double Attraction, double Repulsion, double Centering, double Damping, double Length);

/// <summary>Мгновенные раскладки: спектральная и круговая. Не зависят от WPF и видеокарты, результат детерминирован.</summary>
public static class GraphLayouts
{
    public const int DenseLimit = 200;

    public static GraphForcePreset Recommended(GraphLayoutAlgorithm algorithm) => algorithm == GraphLayoutAlgorithm.ForceAtlas2
        ? new(1, .25, .5, 3, .45)
        : new(2, .035, .12, 3, .45);

    /// <summary>Размер стартового облака, общий для всех способов расположения.</summary>
    public static float Spread(int count) => count <= 64 ? 1 : MathF.Pow(count / 64f, 1f / 3);

    public static GraphParticle[] Create(ForceGraphSettings s, KnownGraph graph, CancellationToken token = default) => s.InitialLayout switch {
        GraphInitialLayout.Spectral => Spectral(graph, s.Flat, s.Seed, token),
        GraphInitialLayout.Circular => Circular(graph, s.Flat, s.Seed),
        _ => throw new ArgumentOutOfRangeException(nameof(s)) };

    // ------------------------------------------------------------------ circular

    /// <summary>Вершины по окружности в порядке номеров; в пространстве — с небольшим детерминированным разбросом по глубине.</summary>
    public static GraphParticle[] Circular(KnownGraph graph, bool flat, int seed)
    {
        int n = graph.Count; var random = new Random(seed);
        float radius = Spread(n) * 1.3f * (n <= 2 ? .5f : 1);
        var result = new GraphParticle[n];
        for (int i = 0; i < n; i++)
        {
            float angle = MathF.Tau * i / Math.Max(n, 1);
            float z = flat ? 0 : (float)(random.NextDouble() * 2 - 1) * radius * .02f;
            result[i] = GraphParticle.At(new Vector3(MathF.Cos(angle), MathF.Sin(angle), 0) * radius + new Vector3(0, 0, z));
        }
        return result;
    }

    // ------------------------------------------------------------------ spectral

    /// <summary>
    /// Координаты — собственные векторы обобщённой задачи L·x = λ·D·x с наименьшими ненулевыми λ (Hall, Koren).
    /// Компоненты связности раскладываются отдельно и размещаются рядом. Для симметричных графов (куб, додекаэдр, цикл)
    /// это точный многогранник; в вырожденном спектре берутся первые собственные векторы в детерминированном порядке.
    /// </summary>
    public static GraphParticle[] Spectral(KnownGraph graph, bool flat, int seed, CancellationToken token = default, int denseLimit = DenseLimit, int? maxIterations = null)
    {
        int n = graph.Count, dims = flat ? 2 : 3;
        var analysis = GraphAnalysis.Of(graph);
        int[] component = analysis.Components(); int[] sizes = analysis.ComponentSizes();
        var members = new List<int>[sizes.Length]; for (int c = 0; c < members.Length; c++) members[c] = new(sizes[c]);
        for (int v = 0; v < n; v++) members[component[v]].Add(v);

        float baseRadius = Spread(n) * 1.3f;
        var local = new Vector3[sizes.Length]; var radii = new float[sizes.Length]; var shapes = new Vector3[sizes.Length][];
        for (int c = 0; c < sizes.Length; c++)
        {
            token.ThrowIfCancellationRequested();
            var shape = EmbedComponent(graph, members[c], dims, denseLimit, maxIterations, token);
            float extent = shape.Length == 0 ? 0 : shape.Max(p => p.Length());
            float radius = Math.Max(.2f, baseRadius * MathF.Cbrt(sizes[c] / (float)n));
            if (sizes[c] == 2) radius = Math.Max(radius, .25f);
            // Одна вершина или совпавшие координаты остаются в центре; иначе облако масштабируется к радиусу компоненты.
            float scale = extent > 1e-9f ? radius / extent : 0;
            shapes[c] = shape.Select(p => p * scale).ToArray(); radii[c] = radius;
        }
        var centers = Pack(radii, flat);
        var random = new Random(seed); var result = new GraphParticle[n];
        float jitter = baseRadius * .01f;
        for (int c = 0; c < sizes.Length; c++)
            for (int i = 0; i < members[c].Count; i++)
            {
                // Совпадающие вершины (например, листья звезды) разводятся малым детерминированным сдвигом.
                var noise = new Vector3((float)(random.NextDouble() * 2 - 1), (float)(random.NextDouble() * 2 - 1), flat ? 0 : (float)(random.NextDouble() * 2 - 1)) * jitter;
                result[members[c][i]] = GraphParticle.At(centers[c] + shapes[c][i] + noise);
            }
        return result;
    }

    /// <summary>Рядом с самой большой компонентой по спирали квадратных ячеек укладываются остальные.</summary>
    private static Vector3[] Pack(float[] radii, bool flat)
    {
        var centers = new Vector3[radii.Length];
        if (radii.Length <= 1) return centers;
        float cell = 2 * radii.Skip(1).Max() + .25f;
        float clear = radii[0] + cell * .6f;
        int placed = 1;
        foreach (var (x, y) in Spiral())
        {
            if (placed >= radii.Length) break;
            var position = new Vector3(x * cell, y * cell, 0);
            if (position.Length() < clear + radii[placed] - cell * .5f) continue;
            centers[placed++] = position;
        }
        return centers;

        static IEnumerable<(int, int)> Spiral()
        {
            yield return (0, 0);
            for (int ring = 1; ; ring++)
            {
                for (int x = -ring; x < ring; x++) yield return (x, -ring);
                for (int y = -ring; y < ring; y++) yield return (ring, y);
                for (int x = ring; x > -ring; x--) yield return (x, ring);
                for (int y = ring; y > -ring; y--) yield return (-ring, y);
            }
        }
    }

    private static Vector3[] EmbedComponent(KnownGraph graph, List<int> vertices, int dims, int denseLimit, int? maxIterations, CancellationToken token)
    {
        int m = vertices.Count; var result = new Vector3[m];
        if (m == 1) return result;
        if (m == 2) { result[0] = new(-1, 0, 0); result[1] = new(1, 0, 0); return result; }
        var index = new Dictionary<int, int>(m); for (int i = 0; i < m; i++) index[vertices[i]] = i;
        var neighbors = vertices.Select(v => graph.Neighbors[v].Where(index.ContainsKey).Select(u => index[u]).Distinct().ToArray()).ToArray();
        int k = Math.Min(dims, m - 1);
        // S = D^{-1/2} A D^{-1/2}: наибольшие собственные значения после тривиального 1 дают наименьшие λ = 1 − μ.
        var inverseRoot = neighbors.Select(a => 1 / Math.Sqrt(Math.Max(1, a.Length))).ToArray();
        double[][] vectors = m <= denseLimit ? DenseTop(neighbors, inverseRoot, k, token) : SubspaceTop(neighbors, inverseRoot, k, maxIterations, token);
        for (int c = 0; c < vectors.Length; c++)
        {
            // Знак собственного вектора произволен: фиксируем его по наибольшему по модулю элементу.
            double[] v = vectors[c]; int big = 0;
            for (int i = 1; i < m; i++) if (Math.Abs(v[i]) > Math.Abs(v[big]) + 1e-12) big = i;
            double sign = v[big] < 0 ? -1 : 1;
            for (int i = 0; i < m; i++)
            {
                float value = (float)(sign * v[i] * inverseRoot[i]); // x = D^{-1/2} v
                result[i] = c switch { 0 => result[i] with { X = value }, 1 => result[i] with { Y = value }, _ => result[i] with { Z = value } };
            }
        }
        return result;
    }

    private static double[][] DenseTop(int[][] neighbors, double[] inverseRoot, int count, CancellationToken token)
    {
        int m = neighbors.Length; var a = new double[m, m];
        for (int i = 0; i < m; i++) foreach (int j in neighbors[i]) a[i, j] = inverseRoot[i] * inverseRoot[j];
        var (values, vectors) = Jacobi(a, token);
        // Столбец 0 после сортировки по убыванию — тривиальный вектор √d (значение 1); берём следующие.
        int[] order = Enumerable.Range(0, m).OrderByDescending(i => values[i]).ThenBy(i => i).ToArray();
        return Enumerable.Range(1, count).Select(r => Enumerable.Range(0, m).Select(i => vectors[i, order[r]]).ToArray()).ToArray();
    }

    /// <summary>Циклический метод Якоби для симметричной матрицы.</summary>
    private static (double[] Values, double[,] Vectors) Jacobi(double[,] a, CancellationToken token)
    {
        int m = a.GetLength(0); var v = new double[m, m]; for (int i = 0; i < m; i++) v[i, i] = 1;
        for (int sweep = 0; sweep < 60; sweep++)
        {
            token.ThrowIfCancellationRequested();
            double off = 0; for (int p = 0; p < m; p++) for (int q = p + 1; q < m; q++) off += a[p, q] * a[p, q];
            if (off < 1e-26) break;
            for (int p = 0; p < m - 1; p++)
                for (int q = p + 1; q < m; q++)
                {
                    double apq = a[p, q]; if (Math.Abs(apq) < 1e-300) continue;
                    double theta = (a[q, q] - a[p, p]) / (2 * apq);
                    double t = Math.Sign(theta == 0 ? 1 : theta) / (Math.Abs(theta) + Math.Sqrt(theta * theta + 1));
                    double c = 1 / Math.Sqrt(t * t + 1), s = t * c;
                    for (int r = 0; r < m; r++)
                    {
                        double arp = a[r, p], arq = a[r, q];
                        a[r, p] = c * arp - s * arq; a[r, q] = s * arp + c * arq;
                    }
                    for (int r = 0; r < m; r++)
                    {
                        double apr = a[p, r], aqr = a[q, r];
                        a[p, r] = c * apr - s * aqr; a[q, r] = s * apr + c * aqr;
                    }
                    for (int r = 0; r < m; r++)
                    {
                        double vrp = v[r, p], vrq = v[r, q];
                        v[r, p] = c * vrp - s * vrq; v[r, q] = s * vrp + c * vrq;
                    }
                }
        }
        var values = new double[m]; for (int i = 0; i < m; i++) values[i] = a[i, i];
        return (values, v);
    }

    /// <summary>Подпространственная итерация для (S + I)/2 без тривиального вектора с завершающим приведением Рэлея—Ритца.</summary>
    private static double[][] SubspaceTop(int[][] neighbors, double[] inverseRoot, int count, int? maxIterations, CancellationToken token)
    {
        int m = neighbors.Length; long edges = neighbors.Sum(a => (long)a.Length);
        int cap = maxIterations ?? (int)Math.Clamp(300_000_000L / Math.Max(1, edges * count * 2), 60, 1000);
        var trivial = neighbors.Select(a => Math.Sqrt(Math.Max(1, a.Length))).ToArray();
        double norm = Math.Sqrt(trivial.Sum(x => x * x)); for (int i = 0; i < m; i++) trivial[i] /= norm;
        var q = new double[count][];
        for (int c = 0; c < count; c++)
        {
            var random = new Random(7919 * (c + 1)); q[c] = new double[m];
            for (int i = 0; i < m; i++) q[c][i] = random.NextDouble() * 2 - 1;
        }
        Orthonormalize(q, trivial);
        var next = new double[count][]; for (int c = 0; c < count; c++) next[c] = new double[m];
        for (int iteration = 0; iteration < cap; iteration++)
        {
            if ((iteration & 7) == 0) token.ThrowIfCancellationRequested();
            for (int c = 0; c < count; c++) { Multiply(neighbors, inverseRoot, q[c], next[c]); for (int i = 0; i < m; i++) next[c][i] = .5 * (next[c][i] + q[c][i]); }
            Orthonormalize(next, trivial);
            // Подпространство сошлось, когда новые столбцы лежат в оболочке прежних.
            double drift = 0;
            for (int c = 0; c < count; c++)
            {
                double inside = 0; for (int d = 0; d < count; d++) { double dot = Dot(next[c], q[d]); inside += dot * dot; }
                drift = Math.Max(drift, 1 - inside);
            }
            (q, next) = (next, q);
            if (drift < 1e-14) break;
        }
        // Рэлей—Ритц: собственные пары матрицы H = Qᵀ S Q внутри найденного подпространства.
        var h = new double[count, count]; var sq = new double[m];
        for (int c = 0; c < count; c++) { Multiply(neighbors, inverseRoot, q[c], sq); for (int d = 0; d < count; d++) h[d, c] = Dot(q[d], sq); }
        for (int c = 0; c < count; c++) for (int d = c + 1; d < count; d++) h[c, d] = h[d, c] = .5 * (h[c, d] + h[d, c]);
        var (values, vectors) = Jacobi(h, token);
        int[] order = Enumerable.Range(0, count).OrderByDescending(i => values[i]).ThenBy(i => i).ToArray();
        return order.Select(r =>
        {
            var v = new double[m];
            for (int d = 0; d < count; d++) for (int i = 0; i < m; i++) v[i] += vectors[d, r] * q[d][i];
            return v;
        }).ToArray();
    }

    private static void Multiply(int[][] neighbors, double[] inverseRoot, double[] x, double[] y)
    {
        for (int i = 0; i < neighbors.Length; i++)
        {
            double sum = 0; foreach (int j in neighbors[i]) sum += x[j] * inverseRoot[j];
            y[i] = sum * inverseRoot[i];
        }
    }

    private static double Dot(double[] a, double[] b) { double s = 0; for (int i = 0; i < a.Length; i++) s += a[i] * b[i]; return s; }

    private static void Orthonormalize(double[][] vectors, double[] trivial)
    {
        for (int c = 0; c < vectors.Length; c++)
        {
            for (int pass = 0; pass < 2; pass++)
            {
                double t = Dot(vectors[c], trivial); for (int i = 0; i < trivial.Length; i++) vectors[c][i] -= t * trivial[i];
                for (int d = 0; d < c; d++) { double dot = Dot(vectors[c], vectors[d]); for (int i = 0; i < trivial.Length; i++) vectors[c][i] -= dot * vectors[d][i]; }
            }
            double norm = Math.Sqrt(Dot(vectors[c], vectors[c]));
            if (norm < 1e-300) { vectors[c][c % vectors[c].Length] = 1; norm = 1; }
            for (int i = 0; i < vectors[c].Length; i++) vectors[c][i] /= norm;
        }
    }
}
