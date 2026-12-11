using System.Windows.Media;
using FractalExplorerWPF.Core.DoyleMath;
using FractalExplorerWPF.Models;
using Color = System.Windows.Media.Color;

namespace FractalExplorerWPF.Core.Rendering.Laboratories;

internal static class DoyleLaboratory
{
    internal static void Render(LaboratoryCanvas canvas, MathematicalLaboratoryState state, CancellationToken token)
    {
        var packing = DoylePacking.Get(state.PrimaryValue, state.SecondaryValue);
        DoyleCircleIndex? marked = state.SelectedDoyleCircle is { } index && packing.IsDisplayable(index) ? index : null;
        var neighbors = marked is { } selection ? packing.Neighbors(selection) : [];
        double scale = canvas.Scale * state.Zoom;
        if (!(scale > 0) || !double.IsFinite(scale)) return;
        var (originX, originY) = canvas.Map(0, 0);
        // A circle of center modulus d, radius k*d can reach the viewport only
        // if d*(1+k) reaches its nearest point and d*(1-k) is within its farthest point.
        double near = double.Hypot(originX - Math.Clamp(originX, 0, canvas.Width),
            originY - Math.Clamp(originY, 0, canvas.Height));
        double far = double.Hypot(Math.Max(Math.Abs(originX), Math.Abs(canvas.Width - originX)),
            Math.Max(Math.Abs(originY), Math.Abs(canvas.Height - originY)));
        double ratio = packing.RadiusRatio;
        double minimum = Math.Max(.85 / ratio, (near - 2) / (1 + ratio)) / scale;
        double maximum = (far + 2) / ((1 - ratio) * scale);
        foreach (var circle in packing.Circles(minimum, maximum))
        {
            token.ThrowIfCancellationRequested();
            if (circle.Index == marked || neighbors.Contains(circle.Index)) continue;
            var (arm, count) = packing.ArmColor(circle.Index, state.Mode);
            Color color = RasterDrawing.Lerp(state.PrimaryColor, state.SecondaryColor, count == 1 ? 0 : (double)arm / (count - 1));
            double emphasis = marked == null ? 1 : .47;
            Color stroke = RasterDrawing.Lerp(state.BackgroundColor, color, emphasis * .92);
            Color fill = RasterDrawing.Lerp(state.BackgroundColor, color, emphasis * .36);
            Paint(circle, fill, stroke, 1.15);
        }

        if (marked is not { } center) return;
        var selected = packing.Circle(center);
        Color neighborInk = RasterDrawing.Lerp(state.PrimaryColor, Colors.White, .58);
        foreach (var neighbor in neighbors)
        {
            token.ThrowIfCancellationRequested();
            Paint(packing.Circle(neighbor), RasterDrawing.Lerp(state.BackgroundColor, neighborInk, .43), neighborInk, 2.2);
        }
        Paint(selected, RasterDrawing.Lerp(state.BackgroundColor, state.AccentColor, .66), state.AccentColor, 3.1);
        if (!state.ShowGuides) return;
        foreach (var neighbor in neighbors)
        {
            var contact = selected.ContactWith(packing.Circle(neighbor));
            var (x, y) = canvas.Map(contact.X, contact.Y);
            if (x >= -5 && x <= canvas.Width + 5 && y >= -5 && y <= canvas.Height + 5)
                canvas.Plot(contact.X, contact.Y, Colors.White, 1, 2.6);
        }

        void Paint(DoyleCircle circle, Color fill, Color outline, double thickness)
        {
            var (x, y) = canvas.Map(circle.X, circle.Y);
            double radius = circle.Radius * scale;
            if (!double.IsFinite(x) || !double.IsFinite(y) || !double.IsFinite(radius) || radius < .2) return;
            double closest = double.Hypot(x - Math.Clamp(x, 0, canvas.Width), y - Math.Clamp(y, 0, canvas.Height));
            if (closest > radius + thickness + 1) return;
            double farthest = double.Hypot(Math.Max(Math.Abs(x), Math.Abs(canvas.Width - x)),
                Math.Max(Math.Abs(y), Math.Abs(canvas.Height - y)));
            if (farthest < radius - thickness - 1)
            {
                if (state.Filled) canvas.Clear(fill);
                return;
            }
            if (state.Filled)
                RasterDrawing.DrawCircle(canvas.Pixels, canvas.Width, canvas.Height, x, y, radius, thickness, fill, true);
            RasterDrawing.DrawCircle(canvas.Pixels, canvas.Width, canvas.Height, x, y, radius, thickness, outline, false);
        }
    }
}
