using FractalExplorerWPF.Controls;
using FractalExplorerWPF.Core.DoyleMath;
using FractalExplorerWPF.Core.Rendering3D;
using FractalExplorerWPF.Models;

namespace FractalExplorerWPF.Views;

public partial class MathematicalLaboratoryWindow
{
    private void InitializeNumericInput()
    {
        bool percolation = LaboratoryKind == MathematicalLaboratoryKind.Percolation;
        NumericInput.Integer(this, PrimaryBox, _definition.PrimaryLabel, _definition.PrimaryMinimum, _definition.PrimaryMaximum, roundFractional: percolation);
        NumericInput.Integer(this, SecondaryBox, _definition.SecondaryLabel, _definition.SecondaryMinimum, _definition.SecondaryMaximum,
            active: IsSpidron ? () => ModeBox.SelectedIndex == 0 : null, roundFractional: percolation);
        if (IsDoyle)
            NumericInput.Pair(this, PrimaryBox, SecondaryBox,
                (q, p) => int.TryParse(q, out int total) && int.TryParse(p, out int tight) && tight <= total / 2,
                DoylePacking.ArmRangeMessage);
        NumericInput.Integer(this, TertiaryBox, _definition.TertiaryLabel, _definition.TertiaryMinimum, _definition.TertiaryMaximum, roundFractional: percolation);
        NumericInput.Real(this, ParameterBox, _definition.ParameterLabel, _definition.ParameterMinimum, _definition.ParameterMaximum, clampOverflow: percolation);
        NumericInput.Real(this, RotationBox, IsSpidron ? "Азимут" : "Поворот", -1000000, 1000000);
    }
}
