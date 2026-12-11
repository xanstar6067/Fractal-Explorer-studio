using System.Numerics;
using FractalExplorerWPF.Models;
using Tile = FractalExplorerWPF.Core.Rendering3D.QuasicrystalTiling.Tile;
using FaceKey = FractalExplorerWPF.Core.Rendering3D.QuasicrystalTiling.FaceKey;

namespace FractalExplorerWPF.Core.Rendering3D;

internal static class QuasicrystalMesh
{
    private const float Epsilon = 1e-6f;
    private static readonly int[][] Faces =
        [[0, 2, 6, 4], [1, 5, 7, 3], [0, 4, 5, 1], [2, 3, 7, 6], [0, 1, 3, 2], [4, 6, 7, 5]];
    private static readonly (int From, int To)[] Edges =
        (from bit in new[] { 1, 2, 4 } from vertex in Enumerable.Range(0, 8)
         where (vertex & bit) == 0 select (vertex, vertex | bit)).ToArray();

    private static readonly ILookup<FaceKey, Tile> MosaicFaces = IndexFaces(QuasicrystalTiling.Tiles);
    internal static (Tile Prolate, Tile Oblate, Vector3 Normal, Vector3 Center) Pair { get; } = SelectPair();
    private static readonly ILookup<FaceKey, Tile> PairFaces = IndexFaces([Pair.Prolate, Pair.Oblate]);

    internal static TriangleSurfaceMesh Build(Quasicrystal3DSettings settings, CancellationToken token) =>
        TriangleSurfaceMesh.BuildFaceted(Facets(settings, token), token);

    internal static float SectionPosition(int percent) => 3.2f * percent / 100;

    internal static IEnumerable<TriangleSurfaceFacet> Facets(Quasicrystal3DSettings settings, CancellationToken token)
    {
        bool pair = settings.View == Quasicrystal3DView.Tiles;
        bool slice = settings.View == Quasicrystal3DView.Section;
        bool joined = slice || settings.GapPercent == 0;
        IReadOnlyList<Tile> tiles = pair ? [Pair.Prolate, Pair.Oblate] : QuasicrystalTiling.Tiles;
        var faceIndex = pair ? PairFaces : MosaicFaces;
        int axis = (int)settings.Axis;
        float section = SectionPosition(settings.SectionPercent);
        float gap = settings.GapPercent / 100f;
        foreach (var tile in tiles)
        {
            token.ThrowIfCancellationRequested();
            Vector3 center = tile.Center;
            Vector3[] corners = new Vector3[8];
            for (int i = 0; i < corners.Length; i++)
            {
                Vector3 p = QuasicrystalTiling.Position(tile.Corner(i));
                corners[i] = pair ? p - Pair.Center + (tile.Prolate ? -1 : 1) * .44f * gap * Pair.Normal
                    : joined ? p : Vector3.Lerp(p, center, .3f * gap);
            }

            if (slice && corners.All(p => p[axis] >= section - Epsilon)) continue;
            bool intersects = slice && corners.Any(p => p[axis] >= section - Epsilon);
            float color = tile.Prolate ? .6f : .2f;
            for (int i = 0; i < Faces.Length; i++)
            {
                if (joined && faceIndex[tile.Face(i)].Skip(1).Any()) continue;
                Vector3[] face = Faces[i].Select(corner => corners[corner]).ToArray();
                if (!tile.RightHanded) Array.Reverse(face);
                if (intersects && face.All(p => MathF.Abs(p[axis] - section) <= Epsilon)) continue;
                IReadOnlyList<Vector3> visible = intersects ? ClipFace(face, axis, section) : face;
                foreach (var facet in Paint(visible, color, false))
                    yield return facet;
            }

            if (!intersects) continue;
            foreach (var facet in Paint(SectionPolygon(corners, axis, section), color + .2f, true))
                yield return facet;
        }
    }

    private static ILookup<FaceKey, Tile> IndexFaces(IEnumerable<Tile> tiles) =>
        tiles.SelectMany(tile => Enumerable.Range(0, 6), (tile, face) => (Key: tile.Face(face), Tile: tile))
            .ToLookup(item => item.Key, item => item.Tile);

    private static (Tile, Tile, Vector3, Vector3) SelectPair()
    {
        foreach (var group in MosaicFaces.OrderBy(face => QuasicrystalTiling.Position(face.Key.Origin).LengthSquared()))
        {
            var adjacent = group.ToArray();
            if (adjacent.Length != 2 || adjacent[0].Prolate == adjacent[1].Prolate) continue;
            var prolate = adjacent[0].Prolate ? adjacent[0] : adjacent[1];
            var oblate = adjacent[0].Prolate ? adjacent[1] : adjacent[0];
            var key = group.Key;
            Vector3 origin = QuasicrystalTiling.Position(key.Origin);
            Vector3 a = QuasicrystalTiling.Position(key.Origin + QuasicrystalTiling.Step(key.AxisA)) - origin;
            Vector3 b = QuasicrystalTiling.Position(key.Origin + QuasicrystalTiling.Step(key.AxisB)) - origin;
            Vector3 normal = Vector3.Normalize(Vector3.Cross(a, b));
            if (Vector3.Dot(normal, oblate.Center - prolate.Center) < 0) normal = -normal;
            return (prolate, oblate, normal, (prolate.Center + oblate.Center) / 2);
        }
        throw new InvalidOperationException("В мозаике не найдена пара плиток с общей гранью.");
    }

    private static List<Vector3> ClipFace(Vector3[] face, int axis, float section)
    {
        var polygon = new List<Vector3>(5);
        Vector3 a = face[^1];
        foreach (Vector3 b in face)
        {
            if (Crosses(a, b, axis, section)) AddUnique(polygon, Intersect(a, b, axis, section));
            if (b[axis] <= section + Epsilon)
                AddUnique(polygon, MathF.Abs(b[axis] - section) <= Epsilon ? OnPlane(b, axis, section) : b);
            a = b;
        }
        return polygon;
    }

    private static Vector3[] SectionPolygon(Vector3[] corners, int axis, float section)
    {
        var polygon = new List<Vector3>(6);
        foreach (Vector3 p in corners)
            if (MathF.Abs(p[axis] - section) <= Epsilon) AddUnique(polygon, OnPlane(p, axis, section));
        foreach (var (from, to) in Edges)
        {
            Vector3 a = corners[from], b = corners[to];
            if (Crosses(a, b, axis, section)) AddUnique(polygon, Intersect(a, b, axis, section));
        }
        if (polygon.Count < 3) return [];
        Vector3 center = Centroid(polygon);
        int u = (axis + 1) % 3, v = (axis + 2) % 3;
        return polygon.OrderBy(p => MathF.Atan2(p[v] - center[v], p[u] - center[u])).ToArray();
    }

    private static bool Crosses(Vector3 a, Vector3 b, int axis, float section) =>
        MathF.Min(a[axis], b[axis]) < section - Epsilon && MathF.Max(a[axis], b[axis]) > section + Epsilon;

    private static Vector3 Intersect(Vector3 a, Vector3 b, int axis, float section)
    {
        // Use the same endpoint order on both sides of any shared lattice edge.
        if (a[axis] > b[axis]) (a, b) = (b, a);
        return OnPlane(Vector3.Lerp(a, b, (section - a[axis]) / (b[axis] - a[axis])), axis, section);
    }

    private static Vector3 OnPlane(Vector3 point, int axis, float section)
    {
        point[axis] = section;
        return point;
    }

    private static void AddUnique(List<Vector3> polygon, Vector3 point)
    {
        if (!polygon.Any(p => Vector3.DistanceSquared(p, point) <= Epsilon * Epsilon)) polygon.Add(point);
    }

    private static Vector3 Centroid(IReadOnlyList<Vector3> polygon) =>
        polygon.Aggregate(Vector3.Zero, (sum, p) => sum + p) / polygon.Count;

    private static IEnumerable<TriangleSurfaceFacet> Paint(IReadOnlyList<Vector3> polygon, float color, bool cap)
    {
        if (polygon.Count < 3) yield break;
        Vector3 center = Centroid(polygon);
        float inset = cap ? .08f : .055f;
        float surface = cap ? 1 : 0;
        for (int i = 0; i < polygon.Count; i++)
        {
            Vector3 a = polygon[i], b = polygon[(i + 1) % polygon.Count];
            if (Vector3.Cross(a - center, b - center).LengthSquared() < 1e-14f) continue;
            Vector3 innerA = Vector3.Lerp(a, center, inset), innerB = Vector3.Lerp(b, center, inset);
            yield return new(center, innerA, innerB, color, surface);
            yield return new(innerA, a, b, 0, surface);
            yield return new(innerA, b, innerB, 0, surface);
        }
    }
}
