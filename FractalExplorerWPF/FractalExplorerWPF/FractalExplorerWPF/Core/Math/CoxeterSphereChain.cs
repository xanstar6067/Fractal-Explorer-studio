using System.Numerics;

namespace FractalExplorerWPF.Core.CoxeterMath;

internal readonly record struct CoxeterSphere(int Index, double X, double Y, double Z, double Radius)
{
    internal Vector3 Center => new((float)X, (float)Y, (float)Z);
    internal Vector4 Sphere => new(Center, (float)Radius);
}

internal static class CoxeterSphereChain
{
    internal const int HalfLength = 16;
    internal const int ContactSpan = 4;
    private const double MinSelectableRadius = .00001;
    private static readonly double Sqrt2 = Math.Sqrt(2);
    private static readonly double Ratio = (1 + Sqrt2 + Math.Sqrt(2 * Sqrt2 - 1)) / 2;
    private static readonly double Angle = Math.Acos((1 - Sqrt2) / 2);
    private static readonly double Radial = Math.Sqrt((3 * Sqrt2 + 2) / 7);
    private static readonly double Axial = Math.Sqrt(3.0 / 7);
    private const double InversionX = -.15, InversionY = .69, InversionZ = .71;
    private static readonly CoxeterSphere[] Inverted = Enumerable.Range(-HalfLength, 2 * HalfLength + 1)
        .Select(Invert).ToArray();
    private static readonly double CenterX = (Inverted.Min(s => s.X - s.Radius) + Inverted.Max(s => s.X + s.Radius)) / 2;
    private static readonly double CenterY = (Inverted.Min(s => s.Y - s.Radius) + Inverted.Max(s => s.Y + s.Radius)) / 2;
    private static readonly double CenterZ = (Inverted.Min(s => s.Z - s.Radius) + Inverted.Max(s => s.Z + s.Radius)) / 2;
    private static readonly double Scale = 1.65 / Inverted.Max(s =>
        double.Hypot(double.Hypot(s.X - CenterX, s.Y - CenterY), s.Z - CenterZ) + s.Radius);
    private static readonly CoxeterSphere[] BaseChain = Inverted.Select(Frame).ToArray();

    // The dilative rotation also reverses the axial coordinate (Rigby, 1982, §2).
    internal static CoxeterSphere GeometricSphere(int index)
    {
        double radius = Math.Pow(Ratio, index);
        double azimuth = index * Angle;
        double axialSign = (index & 1) == 0 ? 1 : -1;
        return new(index, radius * Radial * Math.Cos(azimuth), radius * Axial * axialSign,
            radius * Radial * Math.Sin(azimuth), radius);
    }

    // Both tails end at finite points after inversion. The center lies outside
    // the balls, so inversion preserves external tangencies and disjoint interiors.
    private static CoxeterSphere Invert(int index)
    {
        var source = GeometricSphere(index);
        double x = source.X - InversionX, y = source.Y - InversionY, z = source.Z - InversionZ;
        double scale = (InversionX * InversionX + InversionY * InversionY + InversionZ * InversionZ)
            / (x * x + y * y + z * z - source.Radius * source.Radius);
        return new(index, InversionX + x * scale, InversionY + y * scale, InversionZ + z * scale, source.Radius * scale);
    }

    private static CoxeterSphere Frame(CoxeterSphere sphere) => new(sphere.Index,
        (sphere.X - CenterX) * Scale, (sphere.Y - CenterY) * Scale,
        (sphere.Z - CenterZ) * Scale, sphere.Radius * Scale);

    internal static CoxeterSphere Sphere(int index) => index is >= -HalfLength and <= HalfLength
        ? BaseChain[index + HalfLength]
        : Frame(Invert(index));

    internal static bool Touches(int first, int second) =>
        Math.Abs(first - second) is > 0 and <= ContactSpan;

    internal static int? NormalizeSelection(int? index) =>
        index is >= -2 * HalfLength and <= 2 * HalfLength && Sphere(index.Value).Radius >= MinSelectableRadius
            ? index : null;

    internal static IEnumerable<CoxeterSphere> Spheres(int? selected)
    {
        int first = Math.Min(-HalfLength, (selected ?? 0) - ContactSpan);
        int last = Math.Max(HalfLength, (selected ?? 0) + ContactSpan);
        for (int index = first; index <= last; index++) yield return Sphere(index);
    }
}
