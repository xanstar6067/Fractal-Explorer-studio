namespace FractalExplorerWPF.Models;

internal sealed record HamiltonianWebPreset(int Order, string Name, double Kick)
{
    public void Apply(DynamicSystemState state)
    {
        state.WebSymmetryOrder = Order;
        state.HamiltonianK = Kick;
        state.CenterX = state.CenterY = 0;
        state.Zoom = 1;
    }
}

internal static class HamiltonianWebPresets
{
    public static IReadOnlyList<HamiltonianWebPreset> All { get; } =
    [
        new(4, "q = 4 · квадратная сеть", 1.5),
        new(6, "q = 6 · гексагональная сеть", 1.3),
        new(5, "q = 5 · квазикристаллическая сеть", .9)
    ];
}
