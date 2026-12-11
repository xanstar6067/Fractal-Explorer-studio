using FractalExplorerWPF.Core.DoyleMath;

namespace FractalExplorerWPF.Models;

public sealed record DoyleSpirals3DSettings(int Q = 13, int P = 4, DoyleCircleIndex? Selected = null)
{
    internal static DoyleSpirals3DSettings Default { get; } = new();

    internal DoyleSpirals3DSettings Normalize()
    {
        int q = Math.Clamp(Q, DoylePacking.MinQ, DoylePacking.MaxQ);
        int p = Math.Clamp(P, 1, q / 2);
        return this with
        {
            Q = q,
            P = p,
            Selected = q == Q && p == P && Selected is { } selected
                && DoyleSpherePacking.IsSelectable(DoylePacking.Get(q, p), selected) ? selected : null
        };
    }
}
