using System.Numerics;

namespace FractalExplorerWPF.Core.Rendering3D;

internal static class QuasicrystalTiling
{
    internal const float PatchRadius = 4.2f;
    private const float Phi = 1.618033988749895f;
    // Six unoriented fivefold axes of an icosahedron, with unit tile edges.
    private static readonly Vector3[] Directions =
        new Vector3[] { new(1, Phi, 0), new(-1, Phi, 0), new(0, 1, Phi),
            new(0, -1, Phi), new(Phi, 0, 1), new(Phi, 0, -1) }.Select(Vector3.Normalize).ToArray();
    private static readonly float[] Shifts = [.123f, -.071f, .197f, -.217f, .037f, -.163f];

    private static readonly Vector3 Origin = Enumerable.Range(0, 6)
        .Aggregate(Vector3.Zero, (sum, i) => sum + (Shifts[i] + .5f) * Directions[i]);

    // Tile corners and faces share lattice addresses, including across differently oriented tiles.
    // A coordinate n is stored as n + 7 in four bits. Enumeration below keeps all corners in range.
    private const int Zero = 0x777777;
    internal static int Step(int axis) => 1 << (4 * axis);
    internal static Vector3 Position(int lattice)
    {
        Vector3 position = -Origin;
        for (int i = 0; i < 6; i++)
            position += ((lattice >> (4 * i) & 15) - 7) * Directions[i];
        return position;
    }

    internal readonly record struct FaceKey(int Origin, int AxisA, int AxisB);

    internal readonly record struct Tile(int Origin, int A, int B, int C, bool Prolate, bool RightHanded)
    {
        internal int Corner(int mask) => Origin + (mask & 1) * Step(A)
            + ((mask >> 1) & 1) * Step(B) + ((mask >> 2) & 1) * Step(C);

        internal Vector3 Center => (Position(Origin) + Position(Corner(7))) / 2;

        internal FaceKey Face(int index) => (index / 2) switch
        {
            0 => new(Corner(index == 0 ? 0 : 1), B, C),
            1 => new(Corner(index == 2 ? 0 : 2), A, C),
            _ => new(Corner(index == 4 ? 0 : 4), A, B)
        };
    }

    internal static IReadOnlyList<Tile> Tiles { get; } = GeneratePatch();

    private static Tile[] GeneratePatch()
    {
        var tiles = new List<Tile>();
        Span<int> indices = stackalloc int[6];
        float gridRadiusSquared = MathF.Pow((PatchRadius + 1.5f) / 2, 2);
        // An intersection of three planes has one dual rhombohedron. Its remaining three
        // lattice coordinates are the indices of the grid intervals containing the intersection.
        for (int a = 0; a < 4; a++)
        for (int b = a + 1; b < 5; b++)
        for (int c = b + 1; c < 6; c++)
        {
            Vector3 u = Directions[a], v = Directions[b], w = Directions[c];
            float determinant = Vector3.Dot(u, Vector3.Cross(v, w));
            Vector3 da = Vector3.Cross(v, w) / determinant;
            Vector3 db = Vector3.Cross(w, u) / determinant;
            Vector3 dc = Vector3.Cross(u, v) / determinant;

            // After centering, a tile center is 2 * intersection plus a residual of norm <= 1.5.
            // Thus grid indices in [-4, 4] cover every tile accepted by PatchRadius.
            for (int i = -4; i <= 4; i++)
            for (int j = -4; j <= 4; j++)
            for (int k = -4; k <= 4; k++)
            {
                Vector3 point = (i - Shifts[a]) * da + (j - Shifts[b]) * db + (k - Shifts[c]) * dc;
                if (point.LengthSquared() > gridRadiusSquared + 1e-5f) continue;

                for (int axis = 0; axis < 6; axis++)
                    indices[axis] = (int)MathF.Ceiling(Vector3.Dot(point, Directions[axis]) + Shifts[axis]);
                (indices[a], indices[b], indices[c]) = (i, j, k);

                int address = Zero;
                for (int axis = 0; axis < 6; axis++)
                    address += indices[axis] * Step(axis);
                bool prolate = Vector3.Dot(u, v) * Vector3.Dot(u, w) * Vector3.Dot(v, w) > 0;
                var tile = new Tile(address, a, b, c, prolate, determinant > 0);
                if (tile.Center.LengthSquared() <= PatchRadius * PatchRadius)
                    tiles.Add(tile);
            }
        }
        return tiles.ToArray();
    }
}
