using System.Numerics;

namespace FractalExplorerWPF.Core.SpidronMath;

internal readonly record struct SpidronFacet(Vector3 A, Vector3 B, Vector3 C, int Arm, bool Equilateral);

internal static class SpidronGeometry
{
    private const double MaxTilt = 40 * System.Math.PI / 180;
    private static readonly double Sqrt3 = System.Math.Sqrt(3);

    internal static SpidronFacet[] BuildNest(int belts, double fold) =>
        BuildNestAtTilt(belts, MaxTilt * fold);

    internal static SpidronFacet[] BuildNestAtTilt(int belts, double tilt)
    {
        var facets = new SpidronFacet[12 * belts];
        double side = 1;
        double radius = System.Math.Cos(tilt), sine = System.Math.Sin(tilt), angle = 0;
        Vector3[] outer = Ring(side, radius, sine, angle);
        for (int belt = 0; belt < belts; belt++)
        {
            // The tip of a 30°–30°–120° triangle rotates about its base edge.
            // Requiring the next inner edge to have length side/√3 gives cos(u) = 2 − 1/radius.
            double cosU = 2 - 1 / radius;
            double sinU = System.Math.Sqrt(System.Math.Max(0, 1 - cosU * cosU));
            double x = (3 * radius - cosU) / (2 * Sqrt3);
            double y = sine * sinU / (2 * Sqrt3);
            side /= Sqrt3;
            angle += System.Math.PI / 6 + System.Math.Atan2(y, x);
            sine = radius * sinU;
            radius = System.Math.Sqrt(1 - sine * sine);
            Vector3[] inner = Ring(side, radius, sine, angle);
            for (int k = 0; k < 6; k++)
            {
                int arm = (k + belt) % 6;
                facets[12 * belt + 2 * k] = new(outer[k], outer[(k + 1) % 6], inner[k], arm, false);
                facets[12 * belt + 2 * k + 1] = new(outer[k], inner[k], inner[(k + 5) % 6], arm, true);
            }
            outer = inner;
        }
        return facets;
    }

    internal static IEnumerable<Vector3> Centers(int rings, double fold)
    {
        double radius = System.Math.Cos(MaxTilt * fold);
        for (int q = -rings; q <= rings; q++)
        for (int r = System.Math.Max(-rings, -q - rings); r <= System.Math.Min(rings, -q + rings); r++)
        {
            // Alternating heights match on both ends of a shared edge.
            yield return new Vector3((float)(1.5 * radius * q), (float)(Sqrt3 * radius * (r + 0.5 * q)), 0);
        }
    }

    private static Vector3[] Ring(double side, double radius, double sine, double angle)
    {
        var ring = new Vector3[6];
        float height = (float)(side * sine / 2);
        for (int k = 0; k < ring.Length; k++)
        {
            double a = angle + k * (System.Math.PI / 3);
            ring[k] = new Vector3(
                (float)(side * radius * System.Math.Cos(a)), (float)(side * radius * System.Math.Sin(a)),
                k % 2 == 0 ? height : -height);
        }
        return ring;
    }
}
