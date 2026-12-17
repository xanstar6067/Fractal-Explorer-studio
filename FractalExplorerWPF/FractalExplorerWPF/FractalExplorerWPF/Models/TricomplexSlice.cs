namespace FractalExplorerWPF.Models;

// Биты индекса задают множители i₁, i₂, i₃. Смещения идут по свободным индексам по возрастанию.
public sealed record TricomplexSlice(int X = 0, int Y = 1, int Z = 2,
    double A = 0, double B = 0, double C = 0, double D = 0, double E = 0)
{
    internal static readonly string[] Names = ["1", "i₁", "i₂", "i₁i₂", "i₃", "i₁i₃", "i₂i₃", "i₁i₂i₃"];
    internal int[] Axes => [X, Y, Z];
    internal double[] Offsets => [A, B, C, D, E];
    internal IEnumerable<int> FixedAxes => Enumerable.Range(0, 8).Except(Axes);

    internal void Validate()
    {
        if (Axes.Any(i => (uint)i >= 8) || Axes.Distinct().Count() != 3 ||
            Offsets.Any(v => !double.IsFinite(v) || Math.Abs(v) > 2))
            throw new ArgumentException("Нужны три разные оси и смещения от −2 до 2.");
    }
}
