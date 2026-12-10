using System.Numerics;

namespace FractalExplorerWPF.Core.Rendering3D;

internal static class DodecaSpidronMesh
{
    private const float Shrink = .58f;
    private const int Corners = 10;
    private static readonly float EdgeLift = 1 / MathF.Cos(MathF.PI / 5);
    internal static readonly Vector3 FaceAxis = Vector3.Normalize(new Vector3(0, 1, (1 + MathF.Sqrt(5)) / 2));
    private static readonly (Vector3 Axis, Vector3[] Boundary)[] Faces = CreateFaces();

    internal static TriangleSurfaceMesh Build(int belts, CancellationToken token) =>
        TriangleSurfaceMesh.BuildFaceted(Facets(belts), token);

    internal static IEnumerable<TriangleSurfaceFacet> Facets(int belts)
    {
        foreach (var (axis, boundary) in Faces)
        {
            Vector3 center = axis * ((1 + EdgeLift) / 2);
            Quaternion turn = Quaternion.CreateFromAxisAngle(axis, MathF.PI * .13f);
            Vector3[] ring = boundary;
            for (int level = 0; level < belts; level++)
            {
                var inner = new Vector3[Corners];
                for (int k = 0; k < Corners; k++)
                    inner[k] = center + Shrink * Vector3.Transform(ring[k] - center, turn);

                float depth = 1 - MathF.Pow(Shrink, level);
                for (int k = 0; k < Corners; k++)
                {
                    yield return new(ring[k], ring[(k + 1) % Corners], inner[k], depth, .25f);
                    yield return new(ring[k], inner[k], inner[(k + Corners - 1) % Corners], depth, .75f);
                }
                ring = inner;
            }

            for (int k = 0; k < Corners; k++)
                yield return new(ring[k], ring[(k + 1) % Corners], center, 1, .25f);
        }
    }

    private static (Vector3 Axis, Vector3[] Boundary)[] CreateFaces()
    {
        // The polar dual of the icosahedron: dot(axis, point) = 1 on each face.
        // A vertex belongs to the three planes at the corners of an icosahedral triangle.
        float phi = (1 + MathF.Sqrt(5)) / 2;
        Vector3[] axes = (from a in new[] { -1, 1 } from b in new[] { -phi, phi }
                          from axis in new Vector3[] { new(0, a, b), new(b, 0, a), new(a, b, 0) }
                          select Vector3.Normalize(axis)).ToArray();
        var pentagons = axes.Select(_ => new List<Vector3>(5)).ToArray();
        for (int i = 0; i < axes.Length; i++)
        for (int j = i + 1; j < axes.Length; j++)
        for (int k = j + 1; k < axes.Length; k++)
        {
            if (Vector3.Dot(axes[i], axes[j]) <= 0 ||
                Vector3.Dot(axes[i], axes[k]) <= 0 ||
                Vector3.Dot(axes[j], axes[k]) <= 0) continue;

            Vector3 sum = axes[i] + axes[j] + axes[k];
            Vector3 corner = sum / Vector3.Dot(axes[i], sum);
            pentagons[i].Add(corner);
            pentagons[j].Add(corner);
            pentagons[k].Add(corner);
        }

        var faces = new (Vector3, Vector3[])[axes.Length];
        for (int i = 0; i < axes.Length; i++)
        {
            Vector3 axis = axes[i];
            Vector3 u = Vector3.Normalize(pentagons[i][0] - axis);
            Vector3 v = Vector3.Cross(axis, u);
            Vector3[] ordered = pentagons[i].OrderBy(p => MathF.Atan2(Vector3.Dot(p, v), Vector3.Dot(p, u))).ToArray();
            var boundary = new Vector3[Corners];
            for (int k = 0; k < ordered.Length; k++)
            {
                boundary[2 * k] = ordered[k];
                // Lift the shared midpoint so both vertex sets have the same projected radius.
                // This gives an equilateral and equiangular skew decagon.
                boundary[2 * k + 1] = (ordered[k] + ordered[(k + 1) % ordered.Length]) * (.5f * EdgeLift);
            }
            faces[i] = (axis, boundary);
        }
        return faces;
    }
}
