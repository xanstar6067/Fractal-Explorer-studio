namespace FractalExplorerWPF.Core.Rendering.Laboratories;

/// <summary>Границы зон оператора Харпера на квадратной решётке.</summary>
internal static class HofstadterSpectrum
{
    /// <summary>Зоны для несократимого потока p/q, в порядке возрастания энергии.</summary>
    public static (double Lo, double Hi)[] Calculate(int p, int q, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (q == 1) return [(-4, 4)];

        // По формуле Чамберса края зон достигаются при совпадающих экстремумах
        // двух фаз Блоха: (qθ, qk) = (0, 0) и (π, π) по модулю 2π.
        var edges = new double[2 * q];
        CollectEdges(p, q, periodic: true, edges.AsSpan(0, q), token);
        CollectEdges(p, q, periodic: false, edges.AsSpan(q, q), token);
        Array.Sort(edges);

        // У чётного q центральные зоны точно касаются в нуле.
        if (q % 2 == 0) edges[q - 1] = edges[q] = 0;
        var bands = new (double Lo, double Hi)[q];
        for (int i = 0; i < q; i++)
            bands[i] = (edges[2 * i], edges[2 * i + 1]);
        return bands;
    }

    private static void CollectEdges(int p, int q, bool periodic, Span<double> edges, CancellationToken token)
    {
        // Для антипериодической матрицы берём θ = π p'/q, где p' нечётно и равно p
        // по модулю q. Тогда потенциал симметричен относительно отражения n → q−1−n.
        int oddNumerator = p % 2 == 0 ? p - q : p;
        double phase = periodic ? 0 : Math.PI * oddNumerator / q;
        Span<int> indices = stackalloc int[q];
        Span<double> weights = stackalloc double[q];
        Span<double> diagonal = stackalloc double[q];
        Span<double> offDiagonalSquared = stackalloc double[q];
        int edgeCount = 0;
        for (int parity = 1; parity >= -1; parity -= 2)
        {
            // Суммы и разности отражённых узлов сворачивают цикл в две цепочки.
            // У каждой цепочки своя вещественная симметричная трёхдиагональная матрица.
            weights.Clear();
            offDiagonalSquared.Clear();
            int size = 0;
            for (int i = 0; i < q; i++)
            {
                int reflected = periodic ? (q - i) % q : q - 1 - i;
                if (i > reflected || (i == reflected && parity < 0)) continue;
                double weight = i == reflected ? 1 : Math.Sqrt(0.5);
                indices[i] = indices[reflected] = size;
                weights[i] = weight;
                weights[reflected] = weight * parity;
                diagonal[size++] = 2 * Math.Cos(Math.Tau * (p * i % q) / q + phase);
            }

            for (int i = 0; i < q; i++)
            {
                int next = (i + 1) % q;
                double coupling = weights[i] * weights[next];
                if (coupling == 0) continue;
                if (next == 0 && !periodic) coupling = -coupling;
                int left = indices[i], right = indices[next];
                if (left == right) diagonal[left] += 2 * coupling;
                else offDiagonalSquared[Math.Min(left, right)] += coupling;
            }

            for (int i = 0; i < size - 1; i++)
                offDiagonalSquared[i] *= offDiagonalSquared[i];
            BisectEigenvalues(diagonal[..size], offDiagonalSquared[..size], edges.Slice(edgeCount, size),
                -4, 4, token, 0, size);
            edgeCount += size;
        }
    }

    private static void BisectEigenvalues(ReadOnlySpan<double> diagonal, ReadOnlySpan<double> offDiagonalSquared,
        Span<double> eigenvalues, double lo, double hi, CancellationToken token, int first, int last)
    {
        while (first < last)
        {
            token.ThrowIfCancellationRequested();
            double middle = (lo + hi) / 2;
            if (hi - lo <= 1e-13)
            {
                eigenvalues[first..last].Fill(middle);
                return;
            }

            // Число отрицательных ведущих элементов LDLᵀ даёт число собственных
            // значений ниже пробной энергии, включая их кратности.
            int count = 0;
            double pivot = diagonal[0] - middle;
            for (int i = 0; ; i++)
            {
                if (Math.Abs(pivot) < 1e-100) pivot = -1e-100;
                if (pivot < 0) count++;
                if (i + 1 == diagonal.Length) break;
                pivot = diagonal[i + 1] - middle - offDiagonalSquared[i] / pivot;
            }

            if (count <= first) lo = middle;
            else if (count >= last) hi = middle;
            else
            {
                BisectEigenvalues(diagonal, offDiagonalSquared, eigenvalues, lo, middle, token, first, count);
                lo = middle;
                first = count;
            }
        }
    }
}
