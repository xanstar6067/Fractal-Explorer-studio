using FractalExplorerWPF.Controls;
using FractalExplorerWPF.Models;

namespace FractalExplorerWPF.Views;

public partial class TuringWindow
{
    private void InitializeNumericInput()
    {
        NumericInput.Integer(this, GridSizeBox, "Размер сетки", 32, TuringState.MaxGridSize);
        NumericInput.Integer(this, FrameWidthBox, "Ширина кадра", 32, 8192);
        NumericInput.Integer(this, FrameHeightBox, "Высота кадра", () => 32, () =>
            Math.Min(8192, 16_777_216 / NumericInput.ReadIntegerOrLastGood(FrameWidthBox, 1024)));
        NumericInput.Integer(this, SeedBox, "Seed", int.MinValue, int.MaxValue);
        NumericInput.Include(this, ReactionEditor);
    }
}
