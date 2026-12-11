using System.Collections.Concurrent;
using FractalExplorerWPF.Models;

namespace FractalExplorerWPF.Core.DoyleMath;

internal readonly record struct DoyleCircle(DoyleCircleIndex Index, double X, double Y, double Radius)
{
    internal LaboratoryPoint ContactWith(DoyleCircle other)
    {
        double fraction = Radius / (Radius + other.Radius);
        return new(X + (other.X - X) * fraction, Y + (other.Y - Y) * fraction);
    }
}

internal sealed class DoylePacking
{
    internal const int MinQ = 4;
    internal const int MaxQ = 24;
    internal const string ArmRangeMessage = "Число крутых рукавов P должно быть от 1 до половины Q.";
    private static readonly ConcurrentDictionary<(int Q, int P), DoylePacking> Cache = new();
    private readonly double _radialStep;
    private readonly double _angleA;
    private readonly double _angleB;

    private DoylePacking(int q, int p)
    {
        (Q, P) = (q, p);
        // A and B have logarithmic scales q*t and p*t. Close one turn on the
        // quotient lattice by enforcing q*arg(B) - p*arg(A) = 2*pi.
        double lower = 0, upper = 4;
        for (int i = 0; i < 56; i++)
        {
            double step = (lower + upper) / 2;
            var (a, b, _) = FitAngles(q, p, step);
            if (q * b - p * a < Math.Tau) lower = step;
            else upper = step;
        }
        _radialStep = (lower + upper) / 2;
        (_angleA, _angleB, RadiusRatio) = FitAngles(q, p, _radialStep);
    }

    internal int Q { get; }
    internal int P { get; }
    internal double RadiusRatio { get; }

    internal static DoylePacking Get(int q, int p)
    {
        if (q is < MinQ or > MaxQ || p < 1 || p > q / 2)
            throw new ArgumentOutOfRangeException(nameof(p), ArmRangeMessage);
        return Cache.GetOrAdd((q, p), key => new DoylePacking(key.Q, key.P));
    }

    private static (double A, double B, double Radius) FitAngles(int q, int p, double step)
    {
        // Tangency for a multiplier exp(x + i*theta) requires
        // cos(theta/2) = sqrt(1 - RadiusRatio^2) * cosh(x/2).
        double coshA = Math.Cosh(q * step / 2);
        double relativeB = Math.Cosh(p * step / 2) / coshA;
        double relativeDifference = Math.Cosh((q - p) * step / 2) / coshA;
        double lower = 0, upper = 1;
        // The turning angle of B is the sum of those of A and B/A. At either
        // end the residual has opposite signs, and it increases on this branch.
        if (2 * p == q) lower = 1; // The Q arms become radial lines here.
        for (int i = 0; i < 54; i++)
        {
            double h = (lower + upper) / 2;
            if (Math.Acos(h * relativeB) < Math.Acos(h) + Math.Acos(h * relativeDifference)) lower = h;
            else upper = h;
        }
        double cosine = (lower + upper) / 2;
        double normalized = cosine / coshA;
        return (2 * Math.Acos(cosine), 2 * Math.Acos(cosine * relativeB), Math.Sqrt(1 - normalized * normalized));
    }

    internal DoyleCircle Circle(DoyleCircleIndex index)
    {
        double length = Math.Exp(_radialStep * (Q * (double)index.Level + P * (double)index.Arm));
        double angle = _angleA * index.Level + _angleB * index.Arm;
        return new(index, length * Math.Cos(angle), length * Math.Sin(angle), RadiusRatio * length);
    }

    // B^Q = A^P, so moving past the last arm changes the level by P.
    private DoyleCircleIndex Wrap(int level, int arm) => arm switch
    {
        < 0 => new(level - P, arm + Q),
        _ when arm >= Q => new(level + P, arm - Q),
        _ => new(level, arm)
    };

    internal DoyleCircleIndex[] Neighbors(DoyleCircleIndex index)
    {
        var (level, arm) = index;
        return [Wrap(level + 1, arm), Wrap(level, arm + 1), Wrap(level - 1, arm + 1),
            Wrap(level - 1, arm), Wrap(level, arm - 1), Wrap(level + 1, arm - 1)];
    }

    internal IEnumerable<DoyleCircle> Circles(double minDistance, double maxDistance)
    {
        if (!double.IsFinite(maxDistance) || !(maxDistance >= minDistance && minDistance > 0)) yield break;
        double minLog = Math.Log(minDistance) / _radialStep;
        double maxLog = Math.Log(maxDistance) / _radialStep;
        for (int arm = 0; arm < Q; arm++)
        {
            int first = (int)Math.Ceiling((minLog - P * arm) / Q - 1e-10);
            int last = (int)Math.Floor((maxLog - P * arm) / Q + 1e-10);
            for (int level = first; level <= last; level++)
                yield return Circle(new(level, arm));
        }
    }

    internal bool IsDisplayable(DoyleCircleIndex index) => (uint)index.Arm < (uint)Q &&
        Circle(index) is { Radius: > 0 and < double.PositiveInfinity };

    internal DoyleCircleIndex? HitTest(LaboratoryPoint point, double unitsPerPixel)
    {
        if (!(unitsPerPixel > 0) || !double.IsFinite(unitsPerPixel)) return null;
        double distance = double.Hypot(point.X, point.Y);
        double tolerance = 1.5 * unitsPerPixel;
        double min = Math.Max((distance - tolerance) / (1 + RadiusRatio), .85 * unitsPerPixel / RadiusRatio);
        double max = (distance + tolerance) / (1 - RadiusRatio);
        DoyleCircleIndex? best = null;
        double closest = double.PositiveInfinity;
        foreach (var circle in Circles(min, max))
        {
            double fromCenter = double.Hypot(point.X - circle.X, point.Y - circle.Y);
            double outside = fromCenter - circle.Radius;
            if (outside > Math.Min(tolerance, circle.Radius * .22) || outside >= closest) continue;
            closest = outside;
            best = circle.Index;
        }
        return best;
    }

    internal (int Index, int Count) ArmColor(DoyleCircleIndex index, int mode) => mode switch
    {
        1 => (Modulo(index.Level + index.Arm, Q - P), Q - P),
        2 => (Modulo(index.Level, P), P),
        _ => (index.Arm, Q)
    };

    private static int Modulo(int value, int modulus) => (value % modulus + modulus) % modulus;
}
