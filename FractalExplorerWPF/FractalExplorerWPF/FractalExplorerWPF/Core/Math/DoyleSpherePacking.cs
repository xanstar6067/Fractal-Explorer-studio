using System.Numerics;
using FractalExplorerWPF.Models;

namespace FractalExplorerWPF.Core.DoyleMath;

internal readonly record struct DoyleSphere(DoyleCircleIndex Index, double X, double Y, double Z, double Radius)
{
    internal Vector3 Center => new((float)X, (float)Y, (float)Z);
}

internal sealed class DoyleSpherePacking
{
    private const double Extent = 250;
    private const double MinSelectableRadius = .00001;
    internal DoylePacking Planar { get; }
    internal DoyleSphere[] Spheres { get; }
    internal IReadOnlySet<DoyleCircleIndex> Neighbors { get; }

    internal DoyleSpherePacking(DoyleSpirals3DSettings settings)
    {
        Planar = DoylePacking.Get(settings.Q, settings.P);
        var spheres = Planar.Circles(1 / Extent, Extent).ToDictionary(circle => circle.Index, Lift);
        var neighbors = new HashSet<DoyleCircleIndex>();
        if (settings.Selected is { } selected)
        {
            spheres.TryAdd(selected, Lift(Planar.Circle(selected)));
            foreach (var neighbor in Planar.Neighbors(selected))
            {
                neighbors.Add(neighbor);
                spheres.TryAdd(neighbor, Lift(Planar.Circle(neighbor)));
            }
        }
        Spheres = spheres.Values.ToArray();
        Neighbors = neighbors;
    }

    internal static DoyleSphere Lift(DoyleCircle circle)
    {
        // Start with balls centered on the xz plane. Invert about (0,1,0) with
        // inversion radius sqrt(2), so that the plane becomes the unit sphere.
        // Since the planar balls avoid the inversion center, their interiors
        // stay disjoint and every external contact stays an external contact.
        double d = 1 + circle.X * circle.X + circle.Y * circle.Y - circle.Radius * circle.Radius;
        double scale = 2 / d;
        return new(circle.Index, circle.X * scale, 1 - scale, circle.Y * scale, circle.Radius * scale);
    }

    internal static bool IsSelectable(DoylePacking planar, DoyleCircleIndex index) =>
        planar.IsDisplayable(index) && Lift(planar.Circle(index)).Radius >= MinSelectableRadius;

    internal DoyleCircleIndex? Pick(Vector3 origin, Vector3 ray)
    {
        double distance = double.PositiveInfinity;
        DoyleSphere? closest = null;
        foreach (var sphere in Spheres)
        {
            // Use the very same float sphere positions as the GPU. Shift the ray
            // origin to its closest approach before testing even the smallest balls.
            Vector3 offset = sphere.Center - origin;
            double along = Vector3.Dot(offset, ray);
            Vector3 perpendicular = offset - ray * (float)along;
            double radius = (float)sphere.Radius;
            double discriminant = radius * radius - Vector3.Dot(perpendicular, perpendicular);
            if (discriminant < 0) continue;
            double chord = Math.Sqrt(discriminant);
            double hit = along - chord;
            if (hit <= 0) hit = along + chord;
            if (hit <= 0 || hit >= distance) continue;
            closest = sphere;
            distance = hit;
        }
        return closest is { Radius: >= MinSelectableRadius } sphereHit ? sphereHit.Index : null;
    }
}
