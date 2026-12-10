using System.Windows.Media;
using FractalExplorerWPF.Models;
using static FractalExplorerWPF.Core.Rendering.Laboratories.LaboratoryHelpers;
using Color = System.Windows.Media.Color;

namespace FractalExplorerWPF.Core.Rendering.Laboratories;

/// <summary>
/// Бабочка Хофштадтера: двумерный спектр почти-математического оператора при
/// рациональном потоке p/q. Дискриминант Δ₀ — след произведения матриц переноса
/// уравнения Харпера; по формуле Чамберса спектр — это −6 ≤ Δ₀(E) ≤ 2, а края q зон
/// суть корни Δ₀ = 2 и Δ₀ = −6. Зоны рисуются вертикальными отрезками на оси потока;
/// объединение по всем рациональным знаменателям даёт самоподобные крылья.
/// Мировые координаты: x = 2α − 1, y = E/4 (поворот отключён).
/// </summary>
internal static class HofstadterLaboratory
{
    private const int MaxAccumulatorSize = 2048;

    public static void Render(
        LaboratoryCanvas canvas,
        MathematicalLaboratoryState state,
        CancellationToken token,
        IProgress<int>? progress)
    {
        int maxDenominator = Math.Clamp(state.PrimaryValue, 8, 160);
        int highlightDenominator = Math.Clamp(state.SecondaryValue, 0, 160);
        int highlightNumerator = Math.Clamp(state.TertiaryValue, 0, Math.Max(0, highlightDenominator));
        double glow = Math.Clamp(state.Parameter, 0.2, 3);
        int mode = Math.Clamp(state.Mode, 0, 3);
        bool filled = state.Filled;

        progress?.Report(8);
        List<Segment> segments = BuildSegments(maxDenominator, mode, state, token);
        token.ThrowIfCancellationRequested();
        progress?.Report(58);

        int accWidth = Math.Min(canvas.Width, MaxAccumulatorSize);
        int accHeight = Math.Min(canvas.Height, MaxAccumulatorSize);
        double scale = Math.Min(accWidth, accHeight) * 0.5;
        var density = new float[accWidth * accHeight];
        var red = new float[accWidth * accHeight];
        var green = new float[accWidth * accHeight];
        var blue = new float[accWidth * accHeight];

        Rasterize(segments, accWidth, accHeight, scale, state, filled, density, red, green, blue, token);
        if (highlightDenominator > 0)
        {
            List<Segment> highlight = BuildHighlight(highlightNumerator, highlightDenominator, state);
            Rasterize(highlight, accWidth, accHeight, scale, state, filled, density, red, green, blue, token, 3.5);
        }
        token.ThrowIfCancellationRequested();
        progress?.Report(78);

        Colorize(canvas, state, mode, glow, accWidth, accHeight, density, red, green, blue, token, progress);
        token.ThrowIfCancellationRequested();

        if (state.ShowGuides) DrawGuides(canvas, state);
        if (highlightDenominator > 0)
        {
            double alpha = (double)highlightNumerator / highlightDenominator;
            double x = 2 * alpha - 1;
            canvas.Line(x, -1, x, 1, 1.4, state.AccentColor, 0.75);
        }
        progress?.Report(97);
    }

    private static List<Segment> BuildSegments(
        int maxDenominator, int mode, MathematicalLaboratoryState state, CancellationToken token)
    {
        var byDenominator = new List<Segment>[maxDenominator + 1];
        var options = new ParallelOptions
        {
            MaxDegreeOfParallelism = Environment.ProcessorCount,
            CancellationToken = token
        };
        try
        {
            Parallel.For(1, maxDenominator + 1, options, q =>
            {
                var local = new List<Segment>();
                for (int p = 0; p <= q / 2; p++)
                {
                    if (Gcd(p, q) != 1) continue;
                    double alpha = (double)p / q;
                    (double lo, double hi)[] bands = SpectrumBands(p, q, token);
                    for (int index = 0; index < bands.Length; index++)
                    {
                        Color color = SegmentColor(mode, state, q, index, bands.Length, alpha, maxDenominator);
                        local.Add(new Segment(alpha, bands[index].lo, bands[index].hi, color));
                        if (p != q - p)
                            local.Add(new Segment(1 - alpha, bands[index].lo, bands[index].hi, color));
                    }
                }
                byDenominator[q] = local;
            });
        }
        catch (OperationCanceledException)
        {
            token.ThrowIfCancellationRequested();
        }

        var segments = new List<Segment>();
        for (int q = 1; q <= maxDenominator; q++)
            if (byDenominator[q] is not null) segments.AddRange(byDenominator[q]);
        return segments;
    }

    private static List<Segment> BuildHighlight(int numerator, int denominator, MathematicalLaboratoryState state)
    {
        int g = Gcd(numerator, denominator);
        int p = numerator / g, q = denominator / g;
        double alpha = (double)numerator / denominator;
        (double lo, double hi)[] bands = SpectrumBands(p, q, CancellationToken.None);
        var segments = new List<Segment>();
        foreach ((double lo, double hi) in bands)
            segments.Add(new Segment(alpha, lo, hi, state.AccentColor));
        return segments;
    }

    private static Color SegmentColor(
        int mode, MathematicalLaboratoryState state, int q, int index, int bandCount, double alpha, int maxDenominator)
    {
        double t = mode switch
        {
            1 => (q - 1) / (double)Math.Max(1, maxDenominator - 1) * 0.85,
            2 => bandCount > 1 ? index / (double)(bandCount - 1) : 0.5,
            3 => alpha,
            _ => 0.5
        };
        return mode == 0 ? Color.FromRgb(255, 255, 255) : Palette(state, t);
    }

    private static void Rasterize(
        List<Segment> segments,
        int accWidth, int accHeight, double scale,
        MathematicalLaboratoryState state, bool filled,
        float[] density, float[] red, float[] green, float[] blue,
        CancellationToken token, double weight = 1)
    {
        double centerX = state.ViewCenterX, centerY = state.ViewCenterY, zoom = state.Zoom;
        foreach (Segment segment in segments)
        {
            token.ThrowIfCancellationRequested();
            double worldX = 2 * segment.Alpha - 1;
            int x = (int)Math.Round(accWidth / 2d + (worldX - centerX) * zoom * scale);
            if ((uint)x >= (uint)accWidth) continue;
            double top = accHeight / 2d - (segment.Hi / 4 - centerY) * zoom * scale;
            double bottom = accHeight / 2d - (segment.Lo / 4 - centerY) * zoom * scale;
            int y0 = Math.Max(0, (int)Math.Floor(Math.Min(top, bottom)));
            int y1 = Math.Min(accHeight - 1, (int)Math.Ceiling(Math.Max(top, bottom)));
            if (y1 < y0) continue;
            if (!filled)
            {
                StampEdge(density, red, green, blue, accWidth, accHeight, x, y0, segment.Color, weight);
                StampEdge(density, red, green, blue, accWidth, accHeight, x, y1, segment.Color, weight);
                continue;
            }
            double r = segment.Color.R / 255d, g = segment.Color.G / 255d, b = segment.Color.B / 255d;
            for (int y = y0; y <= y1; y++)
            {
                int offset = y * accWidth + x;
                density[offset] += (float)weight;
                red[offset] += (float)(weight * r);
                green[offset] += (float)(weight * g);
                blue[offset] += (float)(weight * b);
                if (x > 0) Spread(offset - 1, weight * 0.3, r, g, b);
                if (x < accWidth - 1) Spread(offset + 1, weight * 0.3, r, g, b);
            }
        }

        void Spread(int offset, double amount, double r, double g, double b)
        {
            density[offset] += (float)amount;
            red[offset] += (float)(amount * r);
            green[offset] += (float)(amount * g);
            blue[offset] += (float)(amount * b);
        }
    }

    private static void StampEdge(
        float[] density, float[] red, float[] green, float[] blue,
        int accWidth, int accHeight, int x, int y, Color color, double weight)
    {
        double r = color.R / 255d, g = color.G / 255d, b = color.B / 255d;
        for (int dy = -1; dy <= 1; dy++)
        {
            int py = y + dy;
            if ((uint)py >= (uint)accHeight) continue;
            int offset = py * accWidth + x;
            density[offset] += (float)weight;
            red[offset] += (float)(weight * r);
            green[offset] += (float)(weight * g);
            blue[offset] += (float)(weight * b);
        }
    }

    private static void Colorize(
        LaboratoryCanvas canvas, MathematicalLaboratoryState state, int mode, double glow,
        int accWidth, int accHeight,
        float[] density, float[] red, float[] green, float[] blue,
        CancellationToken token, IProgress<int>? progress)
    {
        int completedRows = 0;
        int reportStep = Math.Max(1, canvas.Height / 16);
        var options = new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount };
        Parallel.For(0, canvas.Height, options, (y, loopState) =>
        {
            if (token.IsCancellationRequested) { loopState.Stop(); return; }
            int ay = Math.Min(accHeight - 1, y * accHeight / canvas.Height);
            for (int x = 0; x < canvas.Width; x++)
            {
                int ax = Math.Min(accWidth - 1, x * accWidth / canvas.Width);
                int offset = ay * accWidth + ax;
                double d = density[offset];
                if (d <= 1e-5)
                {
                    canvas.SetPixel(x, y, state.BackgroundColor);
                    continue;
                }
                double brightness = 1 - Math.Exp(-d * glow * 0.02);
                Color hue = mode == 0
                    ? Palette(state, Math.Clamp(d * 0.015, 0, 1))
                    : Color.FromRgb(
                        (byte)Math.Clamp(red[offset] / d * 255, 0, 255),
                        (byte)Math.Clamp(green[offset] / d * 255, 0, 255),
                        (byte)Math.Clamp(blue[offset] / d * 255, 0, 255));
                canvas.SetPixel(x, y, Mix(state.BackgroundColor, hue, brightness));
            }
            int done = Interlocked.Increment(ref completedRows);
            if (!token.IsCancellationRequested && (done % reportStep == 0 || done == canvas.Height))
                progress?.Report(78 + done * 18 / canvas.Height);
        });
    }

    private static void DrawGuides(LaboratoryCanvas canvas, MathematicalLaboratoryState state)
    {
        Color guide = Mix(state.AccentColor, state.PrimaryColor, 0.4);
        canvas.Line(-1, 0, 1, 0, 1, guide, 0.45);
        canvas.Line(-1, -1, -1, 1, 1, guide, 0.3);
        canvas.Line(0, -1, 0, 1, 1, guide, 0.3);
        canvas.Line(1, -1, 1, 1, 1, guide, 0.3);
        for (int n = 2; n <= 6; n++)
            for (int k = 1; k < n; k++)
            {
                double x = 2 * ((double)k / n) - 1;
                canvas.Line(x, -1, x, -0.93, 1.2, state.AccentColor, 0.6);
            }
    }

    /// <summary>
    /// Зоны двумерного спектра при потоке p/q. По формуле Чамберса
    /// Δ(E, θ) = Δ₀(E) + 2 − 2cos(qθ), поэтому E входит в спектр iff |Δ₀(E) + 2| ≤ 4,
    /// то есть −6 ≤ Δ₀(E) ≤ 2. Края зон — корни Δ₀(E) = 2 и Δ₀(E) = −6.
    /// </summary>
    private static (double lo, double hi)[] SpectrumBands(int p, int q, CancellationToken token)
    {
        double[] cosines = new double[q];
        for (int n = 0; n < q; n++)
            cosines[n] = 2 * Math.Cos(2 * Math.PI * p * n / q);
        int samples = 32 * q + 64;
        var edges = new List<double>(2 * q);
        CollectRoots(cosines, 2, edges, samples, token);
        CollectRoots(cosines, -6, edges, samples, token);
        edges.Sort();
        var bands = new List<(double, double)>();
        for (int i = 0; i + 1 < edges.Count; i += 2)
            if (edges[i + 1] - edges[i] > 1e-9)
                bands.Add((edges[i], edges[i + 1]));
        return bands.Count == 0 ? [(-4, 4)] : bands.ToArray();
    }

    private static void CollectRoots(double[] cosines, double target, List<double> roots, int samples, CancellationToken token)
    {
        const double lo = -4, hi = 4;
        double previousE = lo;
        double previousF = Discriminant(cosines, lo) - target;
        for (int i = 1; i <= samples; i++)
        {
            token.ThrowIfCancellationRequested();
            double e = lo + (hi - lo) * i / samples;
            double f = Discriminant(cosines, e) - target;
            if (previousF == 0) AddRoot(roots, previousE);
            if ((previousF < 0 && f > 0) || (previousF > 0 && f < 0))
            {
                double a = previousE, b = e, fa = previousF;
                for (int iteration = 0; iteration < 64 && b - a > 1e-13; iteration++)
                {
                    double m = (a + b) / 2;
                    double fm = Discriminant(cosines, m) - target;
                    if (fa * fm <= 0) b = m;
                    else { a = m; fa = fm; }
                }
                AddRoot(roots, (a + b) / 2);
            }
            previousE = e;
            previousF = f;
        }
        if (previousF == 0) AddRoot(roots, previousE);
    }

    private static void AddRoot(List<double> roots, double value)
    {
        foreach (double existing in roots)
            if (Math.Abs(existing - value) < 1e-8) return;
        roots.Add(value);
    }

    /// <summary>След произведения матриц переноса уравнения Харпера при θ = 0.</summary>
    private static double Discriminant(double[] cosines, double energy)
    {
        double a = 1, b = 0, c = 0, d = 1;
        foreach (double cosine in cosines)
        {
            double v = energy - cosine;
            double nextA = v * a - c;
            double nextB = v * b - d;
            c = a; d = b;
            a = nextA; b = nextB;
        }
        return a + d;
    }

    private static int Gcd(int a, int b)
    {
        a = Math.Abs(a); b = Math.Abs(b);
        while (b != 0) (a, b) = (b, a % b);
        return a;
    }

    private readonly record struct Segment(double Alpha, double Lo, double Hi, Color Color);
}
