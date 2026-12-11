using System.Numerics;

namespace FractalExplorerWPF.Core.Rendering3D;

internal readonly record struct SphereSurface(Vector4 Sphere, float PaletteValue, int Selection) : ISurfaceBounds
{
    public Vector3 Min => new Vector3(Sphere.X, Sphere.Y, Sphere.Z) - new Vector3(Sphere.W);
    public Vector3 Max => new Vector3(Sphere.X, Sphere.Y, Sphere.Z) + new Vector3(Sphere.W);

    internal static double HitDistance(Vector3 origin, Vector3 ray, Vector3 center, float radius)
    {
        // Match the analytic GPU intersection, including the exit when the camera is inside.
        Vector3 offset = center - origin;
        float along = Vector3.Dot(offset, ray);
        Vector3 perpendicular = offset - ray * along;
        double discriminant = (double)radius * radius - Vector3.Dot(perpendicular, perpendicular);
        if (discriminant < 0) return double.PositiveInfinity;
        double chord = Math.Sqrt(discriminant);
        double hit = along - chord;
        if (hit <= 0) hit = along + chord;
        return hit > 0 ? hit : double.PositiveInfinity;
    }
}
