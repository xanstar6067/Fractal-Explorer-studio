using System.Numerics;
using FractalExplorerWPF.Models;

namespace FractalExplorerWPF.Core;

/// <summary>Медленная склейка. Нормировка 0, ∞, 1. Вторая орбита хранится в карте 1/z.</summary>
internal static class JuliaMating
{
    internal const int InitialSteps = 2;
    internal const int Capacity = JuliaMatingSettings.MaxStage + InitialSteps;
    internal const double Radius = 256;
    private const int Substeps = 24;

    private static bool Escapes(Complex c)
    {
        Complex z = 0;
        for (int i = 0; i < 512; i++)
        {
            z = z * z + c;
            if (z.Magnitude > 2) return true;
        }
        return false;
    }

    // В каждой строке — критические значения x, y (в своих картах) для перехода
    // к предыдущей стадии. На ГП строки читаются в обратном порядке.
    internal static Vector4[] Build(JuliaMatingSettings pair)
    {
        pair.Validate();
        Complex a = new(pair.RealA, pair.ImagA), b = new(pair.RealB, pair.ImagB);
        string? outside = Escapes(a) ? "A" : Escapes(b) ? "B" : null;
        if (outside != null)
            throw new ArgumentException($"Точка {outside} вне множества Мандельброта. Выберите точку внутри.");

        int count = pair.Stage + InitialSteps;
        var path = new Vector4[Capacity];
        var first = new Complex[Substeps, count];
        var second = new Complex[Substeps, count];
        for (int j = 0; j < Substeps; j++)
        {
            double scale = Math.Pow(Radius, -Math.Pow(.5, (double)j / Substeps));
            Complex u = 0, v = 0;
            for (int k = 0; k < count; k++)
            {
                u = u * u + a;
                v = v * v + b;
                first[j, k] = u * scale;
                second[j, k] = v * scale;
            }
        }

        for (int n = 0; n < count; n++)
        {
            Complex x = first[0, 0], y = second[0, 0];
            if ((1 - x * y).Magnitude < 1e-5 || (1 - x).Magnitude < 1e-6 || (1 - y).Magnitude < 1e-6)
                throw Degenerate();
            path[n] = new((float)x.Real, (float)x.Imaginary, (float)y.Real, (float)y.Imaginary);
            // Следим за ветвью корня вдоль непрерывного пути. При j=0 предыдущая
            // точка ещё лежит в последней строке старого уровня.
            for (int j = 0; j < Substeps; j++)
            {
                int prev = (j + Substeps - 1) % Substeps;
                x = first[j, 0];
                y = second[j, 0];
                for (int k = 0; k < count - n - 1; k++)
                {
                    first[j, k] = Lift(first[j, k + 1], x, y, first[prev, k]);
                    second[j, k] = Lift(second[j, k + 1], y, x, second[prev, k]);
                }
            }
        }
        return path;
    }

    private static Complex Lift(Complex value, Complex x, Complex y, Complex previous)
    {
        Complex root = Complex.Sqrt((value - x) * (1 - y) / ((1 - y * value) * (1 - x)));
        if (!double.IsFinite(root.Magnitude) || root.Magnitude > 1e5) throw Degenerate();
        return root.Real * previous.Real + root.Imaginary * previous.Imaginary < 0 ? -root : root;
    }

    private static ArgumentException Degenerate() =>
        new("Склейка вырождается. Уменьшите стадию или выберите другую пару Жюлиа.");
}
