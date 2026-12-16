namespace FractalExplorerWPF.Models;

internal sealed record SuperformulaPreset(string Name, SuperformulaProfile Profile, int Turns = 1)
{
    internal static readonly SuperformulaPreset Default = new("Морская звезда", new ParametricSurfaceSettings().Longitude);

    internal static readonly SuperformulaPreset[] All =
    [
        Default,
        new("Окружность", new()),
        new("Эллипс", new(4, 2, 2, 2, 1, .6)),
        new("Ромб", new(4, 1, 1, 1)),
        new("Скруглённый квадрат", new(4, 6, 6, 6)),
        new("Пятилистник", new(5, .45, 4, 4)),
        new("Двенадцать лучей", new(12, .28, 1.15, 1.15)),
        new("Чередующиеся лепестки", new(12, .55, 1.2, 1.6, 1, .88)),
        new("Розетка · два оборота", new(7.5, .55, 3.5, 3.5), 2),
        new("Плетение · четыре оборота", new(5.25, .6, 1.3, 1.3), 4)
    ];
}
