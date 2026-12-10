using System.Buffers;
using System.Numerics;
using FractalExplorerWPF.Core.SpidronMath;
using FractalExplorerWPF.Models;
using Color = System.Windows.Media.Color;

namespace FractalExplorerWPF.Core.Rendering.Laboratories;

internal static class SpidronLaboratory
{
    private static readonly Vector3 Light = Vector3.Normalize(new Vector3(-.43f, .52f, .74f));

    internal static void Render(LaboratoryCanvas canvas, MathematicalLaboratoryState state, CancellationToken token)
    {
        int belts = System.Math.Clamp(state.PrimaryValue, 1, 8);
        int rings = state.Mode == 1 ? 0 : System.Math.Clamp(state.SecondaryValue, 1, 3);
        double fold = double.IsFinite(state.Parameter) ? System.Math.Clamp(state.Parameter / 100, 0, 1) : 0;
        var facets = SpidronGeometry.BuildNest(belts, fold);
        float zoomToFit = (float)(.92 / (1 + System.Math.Sqrt(3) * rings));
        float tilt = System.Math.Clamp(state.TertiaryValue, 0, 75) * MathF.PI / 180;
        float azimuth = double.IsFinite(state.Rotation) ? (float)(state.Rotation % 360 * System.Math.PI / 180) : 0;
        Matrix4x4 view = Matrix4x4.CreateRotationZ(azimuth) * Matrix4x4.CreateRotationX(tilt);
        Color[] colors = [state.PrimaryColor, state.SecondaryColor, state.AccentColor];
        int count = canvas.Width * canvas.Height;
        float[] depth = ArrayPool<float>.Shared.Rent(count);
        try
        {
            depth.AsSpan(0, count).Fill(float.NegativeInfinity);
            foreach (Vector3 center in SpidronGeometry.Centers(rings, fold))
            foreach (SpidronFacet facet in facets)
            {
                token.ThrowIfCancellationRequested();
                Vector3 normal = Vector3.Normalize(Vector3.Cross(facet.B - facet.A, facet.C - facet.A));
                normal = Vector3.TransformNormal(normal, view);
                float shade = .47f + .55f * MathF.Abs(Vector3.Dot(normal, Light)) + .14f * MathF.Abs(normal.Z);
                Color material = colors[facet.Arm % colors.Length];
                Color face = Shade(material, shade * (facet.Equilateral ? 1f : .89f));
                Color edge = Shade(state.Filled ? face : material, state.Filled ? .48f : 1.07f);
                Rasterize(canvas, depth, Project(facet.A + center), Project(facet.B + center), Project(facet.C + center),
                    face, edge, state.BackgroundColor, state.Filled, state.ShowGuides, token);
            }
        }
        finally
        {
            ArrayPool<float>.Shared.Return(depth);
        }

        Vector3 Project(Vector3 point)
        {
            Vector3 projected = Vector3.Transform(point, view);
            var (x, y) = canvas.Map(zoomToFit * projected.X, zoomToFit * projected.Y);
            return new Vector3((float)x, (float)y, projected.Z);
        }
    }

    private static void Rasterize(
        LaboratoryCanvas canvas, float[] depth, Vector3 a, Vector3 b, Vector3 c,
        Color face, Color edge, Color background, bool filled, bool guides, CancellationToken token)
    {
        float area = Edge(a, b, c.X, c.Y);
        if (area < 0)
        {
            (b, c) = (c, b);
            area = -area;
        }
        if (!(area > 1e-4f)) return;
        int left = (int)MathF.Max(0, MathF.Floor(MathF.Min(a.X, MathF.Min(b.X, c.X))));
        int right = (int)MathF.Min(canvas.Width - 1, MathF.Ceiling(MathF.Max(a.X, MathF.Max(b.X, c.X))));
        int top = (int)MathF.Max(0, MathF.Floor(MathF.Min(a.Y, MathF.Min(b.Y, c.Y))));
        int bottom = (int)MathF.Min(canvas.Height - 1, MathF.Ceiling(MathF.Max(a.Y, MathF.Max(b.Y, c.Y))));
        if (left > right || top > bottom) return;

        float ab = ScreenLength(a, b), bc = ScreenLength(b, c), ca = ScreenLength(c, a);
        float outline = filled ? MathF.Min(1, area / (ab + bc + ca)) : 1;
        float invArea = 1 / area;
        for (int y = top; y <= bottom; y++)
        {
            token.ThrowIfCancellationRequested();
            int i = y * canvas.Width + left;
            for (int x = left; x <= right; x++, i++)
            {
                float wa = Edge(b, c, x + .5f, y + .5f);
                float wb = Edge(c, a, x + .5f, y + .5f);
                float wc = Edge(a, b, x + .5f, y + .5f);
                if (wa < 0 || wb < 0 || wc < 0) continue;

                float z = (wa * a.Z + wb * b.Z + wc * c.Z) * invArea;
                if (z <= depth[i]) continue;
                depth[i] = z;

                Color color = filled ? face : background;
                if (guides || !filled)
                {
                    float distance = MathF.Min(wa / bc, MathF.Min(wb / ca, wc / ab));
                    float coverage = System.Math.Clamp((filled ? .9f : 1.35f) - distance, 0, 1) * outline;
                    color = Mix(color, edge, coverage);
                }
                canvas.SetPixel(x, y, color);
            }
        }
    }

    private static float Edge(Vector3 a, Vector3 b, float x, float y) =>
        (b.X - a.X) * (y - a.Y) - (b.Y - a.Y) * (x - a.X);

    private static float ScreenLength(Vector3 a, Vector3 b) =>
        Vector2.Distance(new Vector2(a.X, a.Y), new Vector2(b.X, b.Y));

    private static Color Shade(Color color, float light) => Color.FromRgb(
        (byte)MathF.Min(255, color.R * light), (byte)MathF.Min(255, color.G * light), (byte)MathF.Min(255, color.B * light));

    private static Color Mix(Color a, Color b, float amount) => Color.FromRgb(
        (byte)(a.R + (b.R - a.R) * amount), (byte)(a.G + (b.G - a.G) * amount), (byte)(a.B + (b.B - a.B) * amount));
}
