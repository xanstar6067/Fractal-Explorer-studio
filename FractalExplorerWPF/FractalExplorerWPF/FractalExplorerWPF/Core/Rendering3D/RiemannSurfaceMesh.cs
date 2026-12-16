using FractalExplorerWPF.Models;
using System.Numerics;

namespace FractalExplorerWPF.Core.Rendering3D;

/// <summary>Continuous parametrizations of (z,w) in C², projected to (Re z, height, Im z).</summary>
internal static class RiemannSurfaceMesh
{
    internal const int ColumnsPerSheet = 64, Rows = 64;
    private const double StripHalfWidth = 1.25, MinLogRadius = .06;

    internal static TriangleSurfaceMesh Build(RiemannSurfaceSettings settings, CancellationToken token)
    {
        var s = settings.Normalize();
        var (sin, cos) = Math.SinCos(s.ProjectionDegrees * Math.PI / 180);
        double height = s.HeightPercent / 100.0 * (s.Function switch
        {
            RiemannFunction.Logarithm => 1 / (Math.PI * s.Sheets),
            RiemannFunction.Arcsine => Math.Cosh(StripHalfWidth) / (Math.PI * s.Sheets / 2),
            _ => 1
        });
        Range? columns = s.Sheet == 0 ? null : ((s.Sheet - 1) * ColumnsPerSheet)..(s.Sheet * ColumnsPerSheet);
        return ParametricSurfaceMesh.BuildGrid(s.Sheets * ColumnsPerSheet, Rows, Project, true, token, columns);

        ParametricSurfaceMesh.Sample Project(int i, int j)
        {
            var (z, w) = Evaluate(s, i / (double)ColumnsPerSheet, j / (double)Rows);
            return new(z.Real, height * (cos * w.Real + sin * w.Imaginary), z.Imaginary);
        }
    }

    // The same regular point lies on every displayed sheet. For the sine strips
    // sin(kπ + (−1)^k π/6) = 1/2, including negative branch indices.
    internal static Complex ValueAtHalf(RiemannSurfaceSettings s, int sheet)
    {
        double t = sheet - .5;
        int k = s.FirstBranch + sheet - 1;
        return s.Function switch
        {
            RiemannFunction.Root => Evaluate(s, t, Math.Pow(.5, 1.0 / s.Sheets)).W,
            RiemannFunction.Logarithm => Evaluate(s, t, (.5 - MinLogRadius) / (1 - MinLogRadius)).W,
            _ => Evaluate(s, t + (k % 2 == 0 ? 1 : -1) / 6.0, .5).W
        };
    }

    // t counts sheets continuously, including their common edges. Taking the principal
    // value separately at each vertex would join different branches across a cut.
    internal static (Complex Z, Complex W) Evaluate(RiemannSurfaceSettings s, double t, double v)
    {
        double branch = s.FirstBranch + t - .5;
        switch (s.Function)
        {
            case RiemannFunction.Root:
                double angle = Math.Tau * branch;
                return (Complex.FromPolarCoordinates(Math.Pow(v, s.Sheets), angle),
                        Complex.FromPolarCoordinates(v, angle / s.Sheets));
            case RiemannFunction.Logarithm:
                double r = MinLogRadius + (1 - MinLogRadius) * v; // The puncture at z = 0 is outside the domain.
                double theta = Math.Tau * branch;
                return (Complex.FromPolarCoordinates(r, theta), new(Math.Log(r), theta));
            case RiemannFunction.TwoBranchRoot:
            case RiemannFunction.Arcsine:
                Complex p = new(Math.PI * branch, StripHalfWidth * (2 * v - 1));
                // z = sin p, (i cos p)² = z² − 1. The strip ends meet at z = ±1 for Im p = 0.
                return (Complex.Sin(p), s.Function == RiemannFunction.Arcsine ? p : Complex.ImaginaryOne * Complex.Cos(p));
            default:
                throw new ArgumentOutOfRangeException(nameof(s.Function));
        }
    }
}
