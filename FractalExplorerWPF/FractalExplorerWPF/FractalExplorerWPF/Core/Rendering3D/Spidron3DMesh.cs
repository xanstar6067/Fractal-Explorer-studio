using System.Numerics;
using FractalExplorerWPF.Core.SpidronMath;
using FractalExplorerWPF.Models;

namespace FractalExplorerWPF.Core.Rendering3D;

internal static class Spidron3DMesh
{
    private const int Belts = 5;
    private const float MaxExtraSpacing = .8f;
    private static readonly Vector3[] Diagonals =
        (from x in new[] { -1, 1 } from y in new[] { -1, 1 } from z in new[] { -1, 1 }
         select new Vector3(x, y, z)).ToArray();
    private static readonly SpidronFacet[] CubeNest = BuildCubeNest();

    internal static TriangleSurfaceMesh Build(Spidron3DSettings settings, CancellationToken token)
    {
        Vector3[] centers = Centers(settings.Layout);
        var occupied = centers.ToHashSet();
        float spacing = 1 + MaxExtraSpacing * settings.GapPercent / 100;
        Vector3 offset = settings.Layout == Spidron3DLayout.Pair ? new Vector3(spacing / 2) : Vector3.Zero;
        var vertices = new List<Vector4>();
        var triangles = new List<TriangleSurfaceBvh.Triangle>();
        float radius = 0;
        foreach (Vector3 center in centers)
        {
            token.ThrowIfCancellationRequested();
            bool mirrored = (int)center.X % 2 != 0;
            Vector3 position = center * spacing - offset;
            foreach (Vector3 direction in Diagonals)
            {
                // A fully joined internal face is the same surface on both sides.
                if (settings.GapPercent == 0 && occupied.Contains(center + direction)) continue;
                float block = mirrored ? .75f : .5f;
                foreach (var facet in Face(direction, mirrored))
                {
                    Vector3 a = facet.A + position, b = facet.B + position, c = facet.C + position;
                    Vector3 normal = Vector3.Normalize(Vector3.Cross(b - a, c - a));
                    float triangleType = facet.Equilateral ? .5f : .75f;
                    int index = vertices.Count / 2;
                    var shading = new Vector4(normal, triangleType);
                    vertices.Add(new(a, block));
                    vertices.Add(shading);
                    vertices.Add(new(b, block));
                    vertices.Add(shading);
                    vertices.Add(new(c, block));
                    vertices.Add(shading);
                    radius = Math.Max(radius, Math.Max(a.Length(), Math.Max(b.Length(), c.Length())));
                    triangles.Add(new(index, index + 1, index + 2, a, b, c));
                }
            }
        }

        var (nodes, packed) = TriangleSurfaceBvh.Build(triangles.ToArray(), token);
        return new(vertices.ToArray(), packed, nodes, radius);
    }

    internal static Vector3[] Centers(Spidron3DLayout layout) => layout switch
    {
        Spidron3DLayout.Pair => [Vector3.Zero, Vector3.One],
        Spidron3DLayout.Neighbors => [Vector3.Zero, .. Diagonals],
        Spidron3DLayout.Mosaic =>
        [
            .. from x in new[] { -2, 0, 2 } from y in new[] { -2, 0, 2 } from z in new[] { -2, 0, 2 }
               select new Vector3(x, y, z),
            .. Diagonals
        ],
        _ => [Vector3.Zero]
    };

    internal static IEnumerable<SpidronFacet> Face(Vector3 direction, bool mirrored)
    {
        // Point inversion through the face center preserves its projected winding.
        bool reverse = direction.X * direction.Y * direction.Z < 0;
        foreach (var facet in CubeNest)
        {
            Vector3 a = Transform(facet.A), b = Transform(facet.B), c = Transform(facet.C);
            yield return reverse ? facet with { A = a, B = c, C = b } : facet with { A = a, B = b, C = c };
        }

        Vector3 Transform(Vector3 vertex) => direction * (mirrored ? Vector3.One - vertex : vertex);
    }

    private static SpidronFacet[] BuildCubeNest()
    {
        // The Petrie hexagon of a unit cube runs along six edges, making 90° turns.
        // Its projection normal to the body diagonal has radius sqrt(2/3).
        var facets = SpidronGeometry.BuildNestAtTilt(Belts, Math.Asin(1 / Math.Sqrt(3)));
        Vector3 n = Vector3.Normalize(Vector3.One);
        Vector3 x = Vector3.Normalize(new Vector3(1, 1, -2));
        Vector3 y = Vector3.Cross(n, x);
        var midpoint = new Vector3(.5f);
        Vector3[] boundary = [new(1, 1, 0), new(0, 1, 0), new(0, 1, 1),
            new(0, 0, 1), new(1, 0, 1), new(1, 0, 0)];
        var result = new SpidronFacet[facets.Length + 6];
        for (int i = 0; i < facets.Length; i++)
        {
            var facet = facets[i];
            Vector3 a = i < 12 ? boundary[i / 2] : Transform(facet.A);
            Vector3 b = i < 12 && !facet.Equilateral ? boundary[(i / 2 + 1) % 6] : Transform(facet.B);
            result[i] = facet with { A = a, B = b, C = Transform(facet.C) };
        }
        for (int k = 0; k < 6; k++)
        {
            int lastBelt = (Belts - 1) * 12;
            result[facets.Length + k] = new(result[lastBelt + k * 2].C,
                result[lastBelt + (k + 1) % 6 * 2].C, midpoint, k, false);
        }
        return result;

        Vector3 Transform(Vector3 p) => midpoint + p.X * x + p.Y * y + p.Z * n;
    }
}
