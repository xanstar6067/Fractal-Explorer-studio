using FractalExplorerWPF.Core.Quantum;
using FractalExplorerWPF.Models;
using Color = System.Windows.Media.Color;
using static FractalExplorerWPF.Core.Rendering.RasterDrawing;

namespace FractalExplorerWPF.Core.Rendering.Laboratories;

internal static class SchrodingerLaboratory
{
    internal static void Render(LaboratoryCanvas canvas, MathematicalLaboratoryState state,
        CancellationToken token, IProgress<int>? progress, SchrodingerSimulation? simulation)
    {
        using var temporary = simulation == null ? new SchrodingerSimulation() : null;
        simulation ??= temporary!;
        simulation.Calculate(state, token, progress);
        int n = simulation.Size;
        double radius = simulation.Radius;
        var colors = Colorize(state, simulation, token);

        // Аффинное отображение холста. Интерполируем уже окрашенные узлы, чтобы
        // переход фазы через ±π не давал ложной полосы.
        var (x0, y0) = canvas.Unmap(.5, .5);
        var (x1, y1) = canvas.Unmap(1.5, .5);
        double dx = radius * (x1 - x0), dy = radius * (y1 - y0);
        double border = Math.Min(1, radius / (canvas.Scale * state.Zoom));
        Color frame = Lerp(state.BackgroundColor, state.PrimaryColor, .48);
        for (int y = 0; y < canvas.Height; y++)
        {
            token.ThrowIfCancellationRequested();
            double left = (x0 + 1) * radius + y * dy;
            double top = (y0 + 1) * radius - y * dx;
            for (int x = 0; x < canvas.Width; x++)
            {
                double u = left + x * dx, v = top + x * dy;
                if (u < 0 || u > n - 1 || v < 0 || v > n - 1) continue;
                if (u < border || v < border || u > n - 1 - border || v > n - 1 - border)
                {
                    canvas.SetPixel(x, y, frame);
                    continue;
                }
                int col = (int)u, row = (int)v, i = row * n + col;
                double fx = u - col, fy = v - row;
                Color a = colors[i], b = colors[i + 1], c = colors[i + n], d = colors[i + n + 1];
                int index = (y * canvas.Width + x) * 4;
                canvas.Pixels[index] = Blend(a.B, b.B, c.B, d.B, fx, fy);
                canvas.Pixels[index + 1] = Blend(a.G, b.G, c.G, d.G, fx, fy);
                canvas.Pixels[index + 2] = Blend(a.R, b.R, c.R, d.R, fx, fy);
            }
            if (y % 64 == 0) progress?.Report(80 + 18 * y / canvas.Height);
        }
    }

    private static byte Blend(byte a, byte b, byte c, byte d, double x, double y) =>
        (byte)Math.Round((a + (b - a) * x) * (1 - y) + (c + (d - c) * x) * y);

    private static Color[] Colorize(MathematicalLaboratoryState state, SchrodingerSimulation simulation, CancellationToken token)
    {
        var wave = simulation.Wave;
        var potential = simulation.Potential;
        var colors = new Color[wave.Length];
        var settings = state.Schrodinger!;
        Color primary = state.PrimaryColor, secondary = state.SecondaryColor, accent = state.AccentColor;
        double scale = 1 / Math.Sqrt(simulation.Peak);
        for (int i = 0; i < wave.Length; i++)
        {
            if ((i & 16383) == 0) token.ThrowIfCancellationRequested();
            double re = wave[i].Real * scale, im = wave[i].Imaginary * scale;
            double density = re * re + im * im;
            double brightness = state.Filled ? Math.Log(1 + 100 * density) / Math.Log(101) : density;
            Color color;
            switch (settings.Display)
            {
                case WaveDisplay.Phase:
                    double phase = (Math.Atan2(im, re) / Math.Tau + .5) * 3;
                    color = phase < 1 ? Lerp(primary, secondary, phase)
                        : phase < 2 ? Lerp(secondary, accent, phase - 1) : Lerp(accent, primary, phase - 2);
                    break;
                case WaveDisplay.Real:
                case WaveDisplay.Imaginary:
                    double value = settings.Display == WaveDisplay.Real ? re : im;
                    color = value >= 0 ? primary : secondary;
                    brightness = state.Filled ? Math.Sqrt(Math.Abs(value)) : Math.Abs(value);
                    break;
                default:
                    color = Lerp(primary, accent, Math.Clamp((brightness - .55) / .45, 0, 1));
                    break;
            }
            Color pixel = Lerp(state.BackgroundColor, color, Math.Min(1, brightness));
            if (state.ShowGuides && potential[i] > 0)
            {
                double opacity = state.Mode == (int)QuantumPotential.Oscillator
                    ? .14 * potential[i] / settings.Height : .6;
                pixel = Lerp(pixel, secondary, opacity * (1 - .7 * brightness));
            }
            colors[i] = pixel;
        }
        return colors;
    }

}
