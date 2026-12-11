using System.Numerics;

namespace FractalExplorerWPF.Core.Rendering3D;

internal static class MiuraMesh
{
    internal const int Columns = 10;
    internal const int Rows = 8;
    internal const double ColumnEdge = .74;
    internal const double RowEdge = .76;
    internal const double AcuteAngleDegrees = 64;

    // At the last exactly flat-folded configuration the paper layers coincide.
    // Stop just before it so every fold remains visible in the compact view.
    internal const double MaxTiltDegrees = 63.65;

    internal enum Mark { Edge, Mountain, Valley, Paper }

    internal static Vector3[,] Vertices(int percent)
    {
        double tilt = MaxTiltDegrees * Math.PI / 180 * Math.Clamp(percent, 0, 100) / 100;
        double along = ColumnEdge * Math.Cos(tilt);
        double ridgeHeight = ColumnEdge * Math.Sin(tilt);
        // The signed dot product of the two edges must stay ±a·b·cos(alpha).
        double stagger = RowEdge * Math.Cos(AcuteAngleDegrees * Math.PI / 180) / Math.Cos(tilt);
        double depth = Math.Sqrt(RowEdge * RowEdge - stagger * stagger);
        var points = new Vector3[Columns + 1, Rows + 1];
        for (int j = 0; j <= Rows; j++)
        for (int i = 0; i <= Columns; i++)
        {
            double x = (i - Columns / 2.0) * along + ((j & 1) - .5) * stagger;
            double y = ((i & 1) - .5) * ridgeHeight;
            double z = (j - Rows / 2.0) * depth;
            points[i, j] = new((float)x, (float)y, (float)z);
        }
        return points;
    }

    internal static Mark AlongColumn(int column) => column == 0 || column == Columns ? Mark.Edge
        : (column & 1) == 1 ? Mark.Mountain : Mark.Valley;

    internal static Mark AlongRow(int column, int row) => row == 0 || row == Rows ? Mark.Edge
        : ((column + row) & 1) == 0 ? Mark.Mountain : Mark.Valley;

    internal static TriangleSurfaceMesh Build(int percent, CancellationToken token) =>
        TriangleSurfaceMesh.BuildFaceted(Facets(percent), token);

    internal static IEnumerable<TriangleSurfaceFacet> Facets(int percent)
    {
        var points = Vertices(percent);
        for (int j = 0; j < Rows; j++)
        for (int i = 0; i < Columns; i++)
        {
            Vector3 a = points[i, j], b = points[i, j + 1], c = points[i + 1, j + 1], d = points[i + 1, j];
            Vector3 center = (a + c) / 2;
            const float inset = .048f;
            Vector3 ia = Vector3.Lerp(a, center, inset), ib = Vector3.Lerp(b, center, inset);
            Vector3 ic = Vector3.Lerp(c, center, inset), id = Vector3.Lerp(d, center, inset);
            // The ink is part of each planar face. The paper has no artificial diagonal creases.
            yield return Triangle(ia, ib, ic, Mark.Paper);
            yield return Triangle(ia, ic, id, Mark.Paper);
            yield return Triangle(a, b, ia, AlongColumn(i));
            yield return Triangle(ia, b, ib, AlongColumn(i));
            yield return Triangle(b, c, ib, AlongRow(i, j + 1));
            yield return Triangle(ib, c, ic, AlongRow(i, j + 1));
            yield return Triangle(c, d, ic, AlongColumn(i + 1));
            yield return Triangle(ic, d, id, AlongColumn(i + 1));
            yield return Triangle(d, a, id, AlongRow(i, j));
            yield return Triangle(id, a, ia, AlongRow(i, j));
        }
    }

    private static TriangleSurfaceFacet Triangle(Vector3 a, Vector3 b, Vector3 c, Mark mark) =>
        new(a, b, c, (float)mark / (int)Mark.Paper, 0);
}
