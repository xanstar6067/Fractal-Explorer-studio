namespace FractalExplorerWPF.Models;

public enum Spidron3DLayout
{
    Single,
    Pair,
    Neighbors,
    Mosaic
}

public sealed record Spidron3DSettings(Spidron3DLayout Layout = Spidron3DLayout.Single, int GapPercent = 35)
{
    internal Spidron3DSettings Normalize() => this with
    {
        Layout = Enum.IsDefined(Layout) ? Layout : Spidron3DLayout.Single,
        GapPercent = Math.Clamp(GapPercent, 0, 100)
    };

    internal static string Name(Spidron3DLayout layout) => layout switch
    {
        Spidron3DLayout.Pair => "Стык двух блоков",
        Spidron3DLayout.Neighbors => "Блок и восемь соседей",
        Spidron3DLayout.Mosaic => "Мозаика · 35 блоков",
        _ => "Один блок"
    };

    internal static double CameraDistance(Spidron3DLayout layout) => layout switch
    {
        Spidron3DLayout.Pair => 7.1,
        Spidron3DLayout.Neighbors => 11.6,
        Spidron3DLayout.Mosaic => 16.8,
        _ => 4.1
    };
}
