using System.Numerics;
using FractalExplorerWPF.Models;

namespace FractalExplorerWPF.Core.Rendering3D;

/// <summary>Samples the equation domain and builds a stackless BVH for exact GPU triangle intersections.</summary>
internal static class ParametricSurfaceMesh
{
    internal readonly record struct Sample(double X, double Y, double Z)
    {
        public bool IsValid => Valid(X) && Valid(Y) && Valid(Z);
        private static bool Valid(double value) => double.IsFinite(value) && Math.Abs(value) <= ParametricSurfaceSettings.CoordinateLimit;
        public Vector3 ToVector() => new((float)X, (float)Y, (float)Z);
    }

    public static TriangleSurfaceMesh Build(ParametricSurfaceSettings settings, CancellationToken token)
    {
        settings.Validate();
        int nu = settings.USegments, nv = settings.VSegments;
        var domain = settings.ActiveDomain;
        var formulas = settings.Family == ParametricSurfaceFamily.Equations ? settings.Equations.Compile() : null;
        // A superformula separates u and v, so compute each angular profile only once per axis.
        var longitude = formulas is null ? AngularProfile(nu, domain.UMin, domain.UMax, settings.Longitude) : null;
        var latitude = formulas is null ? AngularProfile(nv, domain.VMin, domain.VMax,
            settings.LinkProfiles ? settings.Longitude : settings.Latitude) : null;
        return BuildGrid(nu, nv, SamplePoint, settings.Fit, token);

        Sample SamplePoint(int i, int j)
        {
            if (formulas is not null)
            {
                double u = At(i, nu, domain.UMin, domain.UMax);
                double v = At(j, nv, domain.VMin, domain.VMax);
                return new(Evaluate(formulas[0], u, v), Evaluate(formulas[1], u, v), Evaluate(formulas[2], u, v));
            }
            var (x, z) = longitude![i];
            var (r, y) = latitude![j];
            return new(x * r, y, z * r);
        }

        double Evaluate(Core.NewtonMath.CompiledRealSpaceExpression formula, double u, double v) =>
            formula.Evaluate(u, v, 0, settings.A, settings.B, settings.C);
    }

    // Fit and UVs always use the full domain. Restricting the displayed columns
    // isolates a sheet in place, without changing its scale or palette coordinates.
    internal static TriangleSurfaceMesh BuildGrid(int nu, int nv, Func<int, int, Sample> sample,
        bool fit, CancellationToken token, Range? visibleColumns = null)
    {
        int stride = nu + 1;
        var (first, count) = (visibleColumns ?? Range.All).GetOffsetAndLength(nu);
        var samples = new Sample[stride * (nv + 1)];
        int skipped = 0;
        Sample low = new(double.PositiveInfinity, double.PositiveInfinity, double.PositiveInfinity);
        Sample high = new(double.NegativeInfinity, double.NegativeInfinity, double.NegativeInfinity);

        for (int j = 0; j <= nv; j++)
        {
            token.ThrowIfCancellationRequested();
            for (int i = 0; i <= nu; i++)
            {
                Sample point = sample(i, j);
                samples[j * stride + i] = point;
                if (!point.IsValid) { skipped++; continue; }
                low = new(Math.Min(low.X, point.X), Math.Min(low.Y, point.Y), Math.Min(low.Z, point.Z));
                high = new(Math.Max(high.X, point.X), Math.Max(high.Y, point.Y), Math.Max(high.Z, point.Z));
            }
        }
        if (skipped == samples.Length)
            throw new ArgumentException("В выбранной области нет допустимых точек поверхности. Проверьте формулы, границы и коэффициенты.");

        var center = new Sample((low.X + high.X) * .5, (low.Y + high.Y) * .5, (low.Z + high.Z) * .5);
        double width = Math.Max(high.X - low.X, Math.Max(high.Y - low.Y, high.Z - low.Z));
        if (width == 0) throw new ArgumentException("Все точки поверхности совпадают.");
        var points = new Vector3[samples.Length];
        var normals = new Vector3[samples.Length];
        for (int i = 0; i < samples.Length; i++)
        {
            Sample p = samples[i];
            if (!p.IsValid) continue;
            points[i] = fit
                ? new(Fit(p.X, center.X), Fit(p.Y, center.Y), Fit(p.Z, center.Z))
                : p.ToVector();
        }

        var triangles = new List<TriangleSurfaceBvh.Triangle>(2 * count * nv);
        for (int j = 0; j < nv; j++)
        {
            token.ThrowIfCancellationRequested();
            for (int i = first; i < first + count; i++)
            {
                int a = j * stride + i, b = a + 1, c = a + stride, d = c + 1;
                // Omit the whole cell around an undefined sample, without stretching a triangle across the hole.
                if (!samples[a].IsValid || !samples[b].IsValid || !samples[c].IsValid || !samples[d].IsValid) continue;
                Add(a, c, b);
                Add(b, c, d);
            }
        }
        if (triangles.Count == 0)
            throw new ArgumentException("Уравнения вырождаются в линию или точку либо не дают связных участков. Проверьте формулы и область.");

        float tolerance = (float)((fit ? 2.25 : width) * 1e-6);
        for (int j = 0; j <= nv; j++) Weld(j * stride, j * stride + nu);
        for (int i = 0; i <= nu; i++) Weld(i, nv * stride + i);

        var vertices = new Vector4[samples.Length * 2];
        float radius = 0;
        for (int j = 0; j <= nv; j++)
        for (int i = 0; i <= nu; i++)
        {
            int id = j * stride + i;
            vertices[id * 2] = new(points[id], i / (float)nu);
            vertices[id * 2 + 1] = new(Unit(normals[id]), j / (float)nv);
            if (samples[id].IsValid) radius = Math.Max(radius, points[id].Length());
        }

        var (nodes, packed) = TriangleSurfaceBvh.Build(triangles.ToArray(), token);
        return new(vertices, packed, nodes, radius, skipped);

        float Fit(double value, double middle) => (float)((value - middle) / width * 2.25);

        void Add(int a, int b, int c)
        {
            Vector3 p = points[a], q = points[b], r = points[c];
            Vector3 cross = Vector3.Cross(Unit(q - p), Unit(r - p));
            if (cross.LengthSquared() < 1e-14f) return;
            Vector3 normal = Vector3.Normalize(cross);
            normals[a] += normal;
            normals[b] += normal;
            normals[c] += normal;
            triangles.Add(new(a, b, c, p, q, r));
        }

        void Weld(int a, int b)
        {
            // Coincident ends are smoothed only if their tangent planes agree. The mesh
            // always retains the original domain and UVs, including open or twisted seams.
            if (samples[a].IsValid && samples[b].IsValid && Vector3.Distance(points[a], points[b]) <= tolerance &&
                Vector3.Dot(Unit(normals[a]), Unit(normals[b])) > .8f)
                normals[a] = normals[b] = normals[a] + normals[b];
        }
    }

    private static double At(int i, int count, double min, double max) =>
        i == count ? max : min + (max - min) * (i / (double)count);

    private static (double Cos, double Sin)[] AngularProfile(int count, double min, double max, SuperformulaProfile profile)
    {
        var result = new (double, double)[count + 1];
        for (int i = 0; i <= count; i++)
        {
            double t = At(i, count, min, max);
            double r = profile.Radius(t);
            var (sin, cos) = Math.SinCos(t);
            result[i] = (r * (Math.Abs(cos) < 1e-15 ? 0 : cos), r * (Math.Abs(sin) < 1e-15 ? 0 : sin));
        }
        return result;
    }

    private static Vector3 Unit(Vector3 value)
    {
        Vector3 a = Vector3.Abs(value);
        float max = Math.Max(a.X, Math.Max(a.Y, a.Z));
        return max > 0 ? Vector3.Normalize(value / max) : Vector3.Zero;
    }
}
