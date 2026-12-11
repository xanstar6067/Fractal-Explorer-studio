using System.Numerics;

namespace FractalExplorerWPF.Core.Rendering3D;

internal interface ISurfaceBounds
{
    Vector3 Min { get; }
    Vector3 Max { get; }
}

internal static class TriangleSurfaceBvh
{
    internal readonly record struct Triangle(int A, int B, int C, Vector3 Min, Vector3 Max) : ISurfaceBounds
    {
        internal Triangle(int a, int b, int c, Vector3 p, Vector3 q, Vector3 r) :
            this(a, b, c, Vector3.Min(p, Vector3.Min(q, r)), Vector3.Max(p, Vector3.Max(q, r)))
        {
        }
    }

    internal static (Vector4[] Nodes, Vector4[] Triangles) Build(Triangle[] ordered, CancellationToken token)
    {
        var (nodes, leafEnds) = SurfaceBvh<Triangle>.Build(ordered, token);
        var packed = new Vector4[ordered.Length];
        for (int i = 0; i < ordered.Length; i++)
        {
            Triangle triangle = ordered[i];
            packed[i] = new(triangle.A, triangle.B, triangle.C, leafEnds[i] ? 1 : 0);
        }
        return (nodes, packed);
    }
}

/// <summary>Stackless acceleration structure for GPU surface intersections.</summary>
internal static class SurfaceBvh<T> where T : struct, ISurfaceBounds
{
    private const int LeafSize = 4;
    private static readonly IComparer<T>[] AxisComparers = Enumerable.Range(0, 3)
        .Select(axis => Comparer<T>.Create((a, b) =>
            (a.Min[axis] + a.Max[axis]).CompareTo(b.Min[axis] + b.Max[axis]))).ToArray();

    internal static (Vector4[] Nodes, bool[] LeafEnds) Build(T[] ordered, CancellationToken token)
    {
        var nodes = new List<Vector4>(ordered.Length * 2);
        var leafEnds = new bool[ordered.Length];
        BuildNode(0, ordered.Length);
        return (nodes.ToArray(), leafEnds);

        void BuildNode(int start, int count)
        {
            token.ThrowIfCancellationRequested();
            Vector3 min = new(float.PositiveInfinity), max = new(float.NegativeInfinity);
            for (int i = start; i < start + count; i++)
            {
                min = Vector3.Min(min, ordered[i].Min);
                max = Vector3.Max(max, ordered[i].Max);
            }
            int node = nodes.Count;
            var padding = Vector3.Max(Vector3.Abs(min), Vector3.Abs(max)) * 2e-7f;
            nodes.Add(default);
            nodes.Add(new(max + padding, count <= LeafSize ? start : -1));
            if (count > LeafSize)
            {
                Vector3 size = max - min;
                int axis = size.X >= size.Y && size.X >= size.Z ? 0 : size.Y >= size.Z ? 1 : 2;
                Array.Sort(ordered, start, count, AxisComparers[axis]);
                int left = count / 2;
                BuildNode(start, left);
                BuildNode(start + left, count - left);
            }
            else leafEnds[start + count - 1] = true;
            nodes[node] = new(min - padding, nodes.Count / 2);
        }
    }
}

internal readonly record struct TriangleSurfaceFacet(Vector3 A, Vector3 B, Vector3 C, float U, float V);

internal sealed record TriangleSurfaceMesh(Vector4[] Vertices, Vector4[] Triangles, Vector4[] Nodes,
    float Radius, int SkippedSamples = 0)
{
    internal static TriangleSurfaceMesh BuildFaceted(IEnumerable<TriangleSurfaceFacet> facets, CancellationToken token)
    {
        var vertices = new List<Vector4>();
        var triangles = new List<TriangleSurfaceBvh.Triangle>();
        float radius = 0;
        foreach (var (a, b, c, u, v) in facets)
        {
            token.ThrowIfCancellationRequested();
            int index = vertices.Count / 2;
            var shading = new Vector4(Vector3.Normalize(Vector3.Cross(b - a, c - a)), v);
            vertices.Add(new(a, u));
            vertices.Add(shading);
            vertices.Add(new(b, u));
            vertices.Add(shading);
            vertices.Add(new(c, u));
            vertices.Add(shading);
            radius = Math.Max(radius, Math.Max(a.Length(), Math.Max(b.Length(), c.Length())));
            triangles.Add(new(index, index + 1, index + 2, a, b, c));
        }

        var (nodes, packed) = TriangleSurfaceBvh.Build(triangles.ToArray(), token);
        return new(vertices.ToArray(), packed, nodes, radius);
    }
}
