using FractalExplorerWPF.Models;

namespace FractalExplorerWPF.Controls;

public partial class Excitable3DEditor
{
    private void InitializeNumericInput()
    {
        if (NumericInput.IsRegistered(ExSizeBox)) return;
        NumericInput.Integer(this, ExSizeBox, "Сетка", 32, 128);
        NumericInput.Real(this, ExABox, "Параметр A", () => ReactionBounds.MinA, () => ReactionBounds.MaxA);
        NumericInput.Real(this, ExBBox, "Параметр B", () => ReactionBounds.MinB, () => ReactionBounds.MaxB);
        NumericInput.Real(this, ExEpsilonBox, "ε", .005, .5);
        NumericInput.Real(this, ExMu1Box, "μ₁", .01, .5, active: () => ExModelBox.SelectedIndex == 3);
        NumericInput.Real(this, ExMu2Box, "μ₂", .1, 1, active: () => ExModelBox.SelectedIndex == 3);
        NumericInput.Real(this, ExDuBox, "Диффузия U", .01, 2);
        NumericInput.Real(this, ExDvBox, "Диффузия V", 0, 1);
        NumericInput.Real(this, ExSpacingBox, "Шаг сетки", .25, 2);
        NumericInput.Real(this, ExDtBox, "Шаг времени", () => .0001, TimeStepLimit);
        NumericInput.Integer(this, ExWarmupBox, "Подготовка", 0, 20000);
    }

    private Excitable3DModel SelectedModel => (Excitable3DModel)Math.Max(0, ExModelBox.SelectedIndex);
    private (double MinA, double MaxA, double MinB, double MaxB) ReactionBounds => Excitable3DSettings.ReactionBounds(SelectedModel);

    private double TimeStepLimit()
    {
        var settings = Simulation.Settings;
        double epsilon = NumericInput.ReadRealOrLastGood(ExEpsilonBox, settings.Epsilon);
        double diffusion = Math.Max(NumericInput.ReadRealOrLastGood(ExDuBox, settings.DiffusionU),
            NumericInput.ReadRealOrLastGood(ExDvBox, settings.DiffusionV));
        double spacing = NumericInput.ReadRealOrLastGood(ExSpacingBox, settings.Spacing);
        double squaredSpacing = spacing * spacing;
        double maxDt = Math.Min(.02, Math.Min(Excitable3DSettings.ReactionTimeStepLimit(SelectedModel, epsilon),
            Excitable3DSettings.DiffusionLimit * squaredSpacing / diffusion));
        return maxDt * diffusion / squaredSpacing > Excitable3DSettings.DiffusionLimit ? Math.BitDecrement(maxDt) : maxDt;
    }
}
