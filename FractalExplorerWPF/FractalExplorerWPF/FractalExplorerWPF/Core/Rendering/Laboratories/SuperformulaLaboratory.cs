using FractalExplorerWPF.Models;
using Color = System.Windows.Media.Color;

namespace FractalExplorerWPF.Core.Rendering.Laboratories;

internal static class SuperformulaLaboratory
{
    private const double Extent = .88;

    internal static void Render(LaboratoryCanvas canvas, MathematicalLaboratoryState state, CancellationToken token)
    {
        var profile = state.Superformula ?? SuperformulaPreset.Default.Profile;
        profile.Validate("Профиль");
        int turns = Math.Clamp(state.PrimaryValue, 1, 8);
        double width = Math.Clamp(state.Parameter, .5, 8);

        // r(-t) = r(t). Симметричная область замыкается без хорды даже при дробном m.
        // Включаем границы четвертей аргумента, чтобы не потерять узкие вершины.
        double end = Math.PI * turns;
        double step = profile.M * turns < 2 ? Math.PI / 2048
            : Math.Tau / (profile.M * Math.Ceiling(4096 / profile.M));
        int count = (int)Math.Ceiling(end / step - 1e-10);
        var radii = new double[count + 1];
        double maximum = 0;
        for (int i = 0; i <= count; i++)
        {
            if (i % 256 == 0) token.ThrowIfCancellationRequested();
            radii[i] = profile.Radius(Angle(i));
            maximum = Math.Max(maximum, radii[i]);
        }
        for (int i = 0; i <= count; i++) radii[i] = Extent * (radii[i] / maximum);

        if (state.Filled && turns == 1)
        {
            // На одном обороте каждому лучу соответствует единственная граница.
            Parallel.For(0, canvas.Height, new ParallelOptions { CancellationToken = token }, y =>
            {
                for (int x = 0; x < canvas.Width; x++)
                {
                    var (u, v) = canvas.Unmap(x + .5, y + .5);
                    double distance = Math.Sqrt(u * u + v * v);
                    if (distance > Extent) continue;
                    double angle = Math.Atan2(v, u);
                    int i = Math.Min((int)(Math.Abs(angle) / step), count - 1);
                    double fraction = (Math.Abs(angle) - Angle(i)) / (Angle(i + 1) - Angle(i));
                    double radius = radii[i] + (radii[i + 1] - radii[i]) * fraction;
                    if (distance > radius || radius <= 0) continue;
                    var ink = Ink(angle, radius);
                    canvas.SetPixel(x, y, RasterDrawing.Lerp(state.BackgroundColor, ink, .08 + .42 * distance / radius));
                }
            });
        }

        if (state.ShowGuides) DrawGrid(canvas, state);
        var previous = Point(-count);
        for (int i = 1 - count; i <= count; i++)
        {
            if (i % 64 == 0) token.ThrowIfCancellationRequested();
            var point = Point(i);
            if (Math.Max(previous.x, point.x) >= -width && Math.Min(previous.x, point.x) <= canvas.Width + width &&
                Math.Max(previous.y, point.y) >= -width && Math.Min(previous.y, point.y) <= canvas.Height + width)
                canvas.ScreenLine(previous.x, previous.y, point.x, point.y, width, Ink(Angle(i), radii[Math.Abs(i)]));
            previous = point;
        }

        double Angle(int i) => Math.Abs(i) == count ? Math.CopySign(end, i) : i * step;

        (double x, double y) Point(int i)
        {
            var (sin, cos) = Math.SinCos(Angle(i));
            double r = radii[Math.Abs(i)];
            return canvas.Map(r * cos, r * sin);
        }

        Color Ink(double angle, double radius)
        {
            if (state.Mode == 2) return state.PrimaryColor;
            double t = state.Mode == 1 ? .5 + .5 * Math.Cos(angle) : radius / Extent;
            return t < .5 ? RasterDrawing.Lerp(state.PrimaryColor, state.SecondaryColor, 2 * t)
                : RasterDrawing.Lerp(state.SecondaryColor, state.AccentColor, 2 * t - 1);
        }
    }

    private static void DrawGrid(LaboratoryCanvas canvas, MathematicalLaboratoryState state)
    {
        var grid = RasterDrawing.Lerp(state.BackgroundColor, state.PrimaryColor, .18);
        for (int ring = 1; ring <= 4; ring++)
            canvas.Circle(0, 0, ring * Extent / 4, .8, grid, false, .45);
        for (int i = 0; i < 12; i++)
        {
            var (sin, cos) = Math.SinCos(i * Math.PI / 6);
            canvas.Line(0, 0, .94 * cos, .94 * sin, .8, grid, .45);
        }
    }
}
