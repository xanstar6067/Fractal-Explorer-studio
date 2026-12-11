namespace FractalExplorerWPF.Models;

public enum Quasicrystal3DView
{
    Tiles,
    Mosaic,
    Section
}

public enum Quasicrystal3DAxis
{
    X,
    Y,
    Z
}

public sealed record Quasicrystal3DSettings(
    Quasicrystal3DView View = Quasicrystal3DView.Mosaic,
    int GapPercent = 0,
    Quasicrystal3DAxis Axis = Quasicrystal3DAxis.Y,
    int SectionPercent = 0)
{
    internal Quasicrystal3DSettings Normalize() => this with
    {
        View = Enum.IsDefined(View) ? View : Quasicrystal3DView.Mosaic,
        GapPercent = Math.Clamp(GapPercent, 0, 100),
        Axis = Enum.IsDefined(Axis) ? Axis : Quasicrystal3DAxis.Y,
        SectionPercent = Math.Clamp(SectionPercent, -100, 100)
    };

    internal static string Name(Quasicrystal3DView view) => view switch
    {
        Quasicrystal3DView.Tiles => "Две плитки",
        Quasicrystal3DView.Section => "Срез",
        _ => "Мозаика"
    };
}
