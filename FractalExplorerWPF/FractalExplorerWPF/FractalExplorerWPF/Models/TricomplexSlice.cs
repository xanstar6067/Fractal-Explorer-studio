using System.Collections.Immutable;

namespace FractalExplorerWPF.Models;

// Биты индекса задают множители i₁, i₂, i₃. Смещения идут по свободным индексам по возрастанию.
public sealed record TricomplexSlice(int X = 0, int Y = 1, int Z = 2,
    double A = 0, double B = 0, double C = 0, double D = 0, double E = 0)
{
    internal static readonly string[] Names = ["1", "i₁", "i₂", "i₁i₂", "i₃", "i₁i₃", "i₂i₃", "i₁i₂i₃"];
    internal int[] Axes => [X, Y, Z];
    internal double[] Offsets => [A, B, C, D, E];
    internal IEnumerable<int> FixedAxes => Enumerable.Range(0, 8).Except(Axes);

    internal static readonly (int I, int J)[] Planes =
        (from i in Enumerable.Range(0, 7) from j in Enumerable.Range(i + 1, 7 - i) select (i, j)).ToArray();
    internal static string PlaneName(int index)
    {
        var (i, j) = Planes[index];
        return $"{Names[i]} ↔ {Names[j]}";
    }

    public ImmutableArray<double> Angles { get; init; } = ImmutableArray.CreateRange(new double[28]);

    internal TricomplexSlice WithValues(double[] offsets, IEnumerable<double> angles)
    {
        var values = angles.ToImmutableArray();
        return this with { A = offsets[0], B = offsets[1], C = offsets[2], D = offsets[3], E = offsets[4],
            Angles = Angles.SequenceEqual(values) ? Angles : values };
    }

    // Повороты Гивенса в порядке (0,1), (0,2), …, (6,7).
    internal void Rotate(double[] v)
    {
        for (int k = 0; k < Planes.Length; k++)
        {
            double angle = Angles[k];
            if (angle == 0) continue;
            var (i, j) = Planes[k];
            var (sin, cos) = angle switch
            {
                90 => (1d, 0d), -90 => (-1d, 0d), 180 or -180 => (0d, -1d),
                _ => Math.SinCos(angle * (Math.PI / 180))
            };
            (v[i], v[j]) = (cos * v[i] - sin * v[j], sin * v[i] + cos * v[j]);
        }
    }

    internal void Validate()
    {
        if (Angles.IsDefault || Angles.Length != Planes.Length || Angles.Any(a => !double.IsFinite(a) || Math.Abs(a) > 180))
            throw new ArgumentException("Нужны 28 углов от −180° до 180°.");
        if (Axes.Any(i => (uint)i >= 8) || Axes.Distinct().Count() != 3 ||
            Offsets.Any(v => !double.IsFinite(v) || Math.Abs(v) > 2))
            throw new ArgumentException("Нужны три разные оси и смещения от −2 до 2.");
    }
}
