using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FractalExplorerWPF.Models;
using static FractalExplorerWPF.Core.Rendering.Laboratories.LaboratoryHelpers;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;

namespace FractalExplorerWPF.Core.Rendering.Laboratories;

/// <summary>
/// Бабочка Хофштадтера: двумерный спектр оператора Харпера при
/// рациональном потоке p/q. Зоны рисуются вертикальными отрезками на оси потока;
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
            List<Segment> highlight = BuildHighlight(highlightNumerator, highlightDenominator, state, token);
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
                    var bands = HofstadterSpectrum.Calculate(p, q, token);
                    for (int index = 0; index < bands.Length; index++)
                    {
                        Color color = SegmentColor(mode, state, q, index, bands.Length, alpha, maxDenominator);
                        local.Add(new Segment(alpha, bands[index].Lo, bands[index].Hi, color));
                        if (p != q - p)
                            local.Add(new Segment(1 - alpha, bands[index].Lo, bands[index].Hi, color));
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

    private static List<Segment> BuildHighlight(
        int numerator, int denominator, MathematicalLaboratoryState state, CancellationToken token)
    {
        int g = Gcd(numerator, denominator);
        int p = numerator / g, q = denominator / g;
        double alpha = (double)numerator / denominator;
        var bands = HofstadterSpectrum.Calculate(p, q, token);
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
                double brightness = 1 - Math.Exp(-d * glow * 0.25);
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
        Color guide = Mix(state.BackgroundColor, state.PrimaryColor, 0.42);
        canvas.Line(-1, 0, 1, 0, 1, guide, 0.40);
        canvas.Line(-1, -1, -1, 1, 1, guide, 0.35);
        canvas.Line(0, -1, 0, 1, 1, guide, 0.25);
        canvas.Line(1, -1, 1, 1, 1, guide, 0.25);
        for (int n = 2; n <= 6; n++)
            for (int k = 1; k < n; k++)
            {
                if (Gcd(k, n) != 1) continue;
                double x = 2 * ((double)k / n) - 1;
                canvas.Line(x, -1, x, -0.96, 1, guide, 0.55);
            }

        (double left, double top) = canvas.Map(-1, 1);
        (double right, double bottom) = canvas.Map(1, -1);
        double zero = (top + bottom) / 2;
        double size = Math.Clamp(canvas.Scale / 24, 15, 64);
        Color label = Mix(state.BackgroundColor, state.PrimaryColor, 0.85);
        if (right >= 0 && left < canvas.Width && zero >= 0 && zero < canvas.Height)
            DrawAxisLabel(canvas, "α", right + 4, zero - size - 4, size, label);
        if (left >= 0 && left < canvas.Width && bottom >= 0 && top < canvas.Height)
        {
            double labelX = left >= size + 6 ? left - size - 4 : left + 4;
            DrawAxisLabel(canvas, "E", labelX, top - size - 4, size, label);
        }
    }

    private static void DrawAxisLabel(
        LaboratoryCanvas canvas, string label, double x, double y, double size, Color color)
    {
        var text = new FormattedText(label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), size, Brushes.White, 1);
        int width = (int)Math.Ceiling(text.Width) + 2;
        int height = (int)Math.Ceiling(text.Height);
        int left = (int)Math.Round(Math.Clamp(x, 2, Math.Max(2, canvas.Width - width - 2)));
        int top = (int)Math.Round(Math.Clamp(y, 2, Math.Max(2, canvas.Height - height - 2)));
        var visual = new DrawingVisual();
        using (DrawingContext context = visual.RenderOpen())
            context.DrawText(text, new System.Windows.Point(1, 0));
        var glyph = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        glyph.Render(visual);
        var pixels = new byte[width * height * 4];
        glyph.CopyPixels(pixels, width * 4, 0);
        for (int row = 0; row < height; row++)
            for (int column = 0; column < width; column++)
                canvas.PixelSquare(left + column, top + row, 1, color, pixels[(row * width + column) * 4 + 3] / 255d);
    }

    private static int Gcd(int a, int b)
    {
        a = Math.Abs(a); b = Math.Abs(b);
        while (b != 0) (a, b) = (b, a % b);
        return a;
    }

    private readonly record struct Segment(double Alpha, double Lo, double Hi, Color Color);
}
