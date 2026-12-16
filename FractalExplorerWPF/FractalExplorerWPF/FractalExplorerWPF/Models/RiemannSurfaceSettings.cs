namespace FractalExplorerWPF.Models;

public enum RiemannFunction { Root, Logarithm, TwoBranchRoot, Arcsine }

/// <summary>Sheet 0 shows the connected surface. 1…Sheets select strips in traversal order.</summary>
public sealed record RiemannSurfaceSettings(
    RiemannFunction Function = RiemannFunction.Root, int Sheets = 3, int Sheet = 0,
    int ProjectionDegrees = 30, int HeightPercent = 80, bool ShowGrid = false)
{
    internal const int MaxSheets = 8, MinHeight = 20, MaxHeight = 180;

    internal static string Name(RiemannFunction function) => function switch
    {
        RiemannFunction.Root => "Корень n-й степени · wⁿ = z",
        RiemannFunction.Logarithm => "Логарифм · w = log z",
        RiemannFunction.TwoBranchRoot => "Две точки ветвления · w² = z² − 1",
        RiemannFunction.Arcsine => "Арксинус · sin w = z",
        _ => throw new ArgumentOutOfRangeException(nameof(function))
    };

    internal int MinSheets => Function == RiemannFunction.Root ? 2 : 1;
    internal int FirstBranch => Function is RiemannFunction.Logarithm or RiemannFunction.Arcsine ? -(Sheets / 2) : 0;
    internal string SheetName(int sheet) => sheet == 0 ? $"Все листы ({Sheets})" : $"Лист {sheet}  ·  k = {FirstBranch + sheet - 1}";

    // At Re(log z) or Im(arcsin z) some sheets project onto exactly the same triangles.
    internal int MinAngle => Function == RiemannFunction.Logarithm ? 5 : 0;
    internal int MaxAngle => Function == RiemannFunction.Arcsine ? 85 : 90;

    internal RiemannSurfaceSettings Normalize()
    {
        if (!Enum.IsDefined(Function)) throw new ArgumentException("Неизвестная функция поверхности Римана.");
        int sheets = Function == RiemannFunction.TwoBranchRoot ? 2 : Math.Clamp(Sheets, MinSheets, MaxSheets);
        return this with
        {
            Sheets = sheets,
            Sheet = Sheet >= 1 && Sheet <= sheets ? Sheet : 0,
            ProjectionDegrees = Math.Clamp(ProjectionDegrees, MinAngle, MaxAngle),
            HeightPercent = Math.Clamp(HeightPercent, MinHeight, MaxHeight)
        };
    }
}
