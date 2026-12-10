using FractalExplorerWPF.Models;

namespace FractalExplorerWPF.Core.Rendering;

internal static class HamiltonianMapRenderer
{
    public const double MaxKick = 12;

    // Starts in several stochastic layers of each web. The initial conditions are
    // independent of the viewport, so zooming or exporting does not change the orbits.
    private static readonly (double X, double Y)[] SquareStarts =
        [(-2.14259, -4.54894), (3.69715, 5.80624), (1.05561, 1.11495), (-5.01376, .89589)];
    private static readonly (double X, double Y)[] HexagonalStarts =
        [(-.48076, -6.04947), (.03578, -5.50967), (-2.33167, -3.39205), (4.36059, 3.78878)];
    private static readonly (double X, double Y)[] QuasiperiodicStarts =
        [(-3.17264, 2.45952), (-5.82535, -5.85112), (6.37606, 5.91392), (-6.51336, 4.26206)];

    public static int MaxIterations(DynamicSystemKind kind) =>
        kind == DynamicSystemKind.ChirikovStandardMap ? 50_000 : 2_000_000;

    public static (double X, double Y) ViewSpans(DynamicSystemState state, double width, double height)
    {
        double span = (state.Kind == DynamicSystemKind.ChirikovStandardMap ? 6.65 : 28) / state.Zoom;
        double shortSide = Math.Max(1, Math.Min(width, height));
        return (span * width / shortSide, span * height / shortSide);
    }

    internal static void StepStandard(ref double angle, ref double momentum, double kick)
    {
        momentum = WrapAngle(momentum + kick * Math.Sin(angle));
        angle = WrapAngle(angle + momentum);
    }

    internal static void StepWeb(ref double u, ref double v, double kick, double sine, double cosine)
    {
        double sheared = u + kick * Math.Sin(v);
        u = sheared * cosine + v * sine;
        v = -sheared * sine + v * cosine;
    }

    public static byte[] Render(DynamicSystemState state, int width, int height,
        CancellationToken token, IProgress<int>? progress)
    {
        token.ThrowIfCancellationRequested();
        bool standard = state.Kind == DynamicSystemKind.ChirikovStandardMap;
        double kick = state.HamiltonianK;
        if (!(kick >= 0 && kick <= MaxKick) || state.Iterations < 1 || state.Iterations > MaxIterations(state.Kind))
            throw new InvalidOperationException("Проверьте силу толчка K и число шагов на орбиту.");
        (double spanX, double spanY) = ViewSpans(state, width, height);
        if (width < 1 || height < 1 || !double.IsFinite(state.CenterX) || !double.IsFinite(state.CenterY) ||
            !(spanX > 0) || !(spanY > 0) || !double.IsFinite(spanX) || !double.IsFinite(spanY))
            throw new InvalidOperationException("Проверьте центр и масштаб фазового портрета.");

        int[] density = new int[checked(width * height)];
        double scaleX = width / spanX, scaleY = height / spanY;
        double left = state.CenterX - spanX / 2, top = state.CenterY + spanY / 2;
        var (sine, cosine) = (0d, 0d);
        (double X, double Y)[] starts;
        if (standard)
        {
            // Stagger initial angles across the momentum rows so that the sample
            // includes distinct invariant curves even at K = 0.
            const int rows = 32, columns = 8;
            starts = new (double, double)[rows * columns];
            for (int i = 0; i < starts.Length; i++)
            {
                int row = i / columns, column = i % columns;
                starts[i] = (Math.Tau * ((column + .37) / columns - .5),
                    Math.Tau * ((row + (column + .5) / columns) / rows - .5));
            }
        }
        else
        {
            var seeds = state.WebSymmetryOrder switch
            {
                4 => SquareStarts,
                6 => HexagonalStarts,
                5 => QuasiperiodicStarts,
                _ => throw new InvalidOperationException("Выберите порядок симметрии q = 4, 6 или 5.")
            };
            (sine, cosine) = state.WebSymmetryOrder == 4 ? (1, 0) : Math.SinCos(Math.Tau / state.WebSymmetryOrder);
            starts = [.. seeds, .. seeds.Select(point => (-point.X, -point.Y))];
        }

        int lastProgress = -1;
        long totalSteps = (long)starts.Length * state.Iterations;
        for (int orbit = 0; orbit < starts.Length; orbit++)
        {
            (double x, double y) = starts[orbit];
            for (int step = 0; step < state.Iterations; step++)
            {
                if ((step & 4095) == 0)
                {
                    token.ThrowIfCancellationRequested();
                    int percentage = (int)(((long)orbit * state.Iterations + step) * 95 / totalSteps);
                    if (percentage > lastProgress) { lastProgress = percentage; progress?.Report(percentage); }
                }

                if (standard) StepStandard(ref x, ref y, kick);
                else StepWeb(ref x, ref y, kick, sine, cosine);
                double pixelX = (x - left) * scaleX, pixelY = (top - y) * scaleY;
                if (pixelX >= 0 && pixelX < width && pixelY >= 0 && pixelY < height)
                    density[(int)pixelY * width + (int)pixelX]++;
            }
        }
        byte[] pixels = AttractorDensityColorizer.Colorize(density, state.BackgroundColor,
            state.FractalColor, null, standard ? .65 : .5, token);
        progress?.Report(100);
        return pixels;
    }

    private static double WrapAngle(double value)
    {
        double wrapped = value % Math.Tau;
        if (wrapped >= Math.PI) return wrapped - Math.Tau;
        if (wrapped < -Math.PI) return wrapped + Math.Tau;
        return wrapped;
    }
}
