using FractalExplorerWPF.Controls;
using FractalExplorerWPF.Models;

namespace FractalExplorerWPF.Views;

public partial class MathematicalLaboratoryWindow
{
    private void InitializeNumericInput()
    {
        bool percolation = LaboratoryKind == MathematicalLaboratoryKind.Percolation;
        bool hofstadter = LaboratoryKind == MathematicalLaboratoryKind.Hofstadter;
        NumericInput.Integer(this, PrimaryBox, _definition.PrimaryLabel, _definition.PrimaryMinimum, _definition.PrimaryMaximum, roundFractional: percolation);
        NumericInput.Integer(this, SecondaryBox, _definition.SecondaryLabel, () => _definition.SecondaryMinimum,
            () => IsDoyle ? NumericInput.ReadIntegerOrLastGood(PrimaryBox, _definition.PrimaryMinimum) / 2 : _definition.SecondaryMaximum,
            active: IsSpidron ? () => ModeBox.SelectedIndex == 0 : null, roundFractional: percolation);
        NumericInput.Integer(this, TertiaryBox, _definition.TertiaryLabel, () => _definition.TertiaryMinimum,
            () =>
            {
                int denominator = hofstadter ? NumericInput.ReadIntegerOrLastGood(SecondaryBox, 0) : 0;
                return denominator > 0 ? denominator : _definition.TertiaryMaximum;
            }, roundFractional: percolation);
        NumericInput.Real(this, ParameterBox, _definition.ParameterLabel, _definition.ParameterMinimum, _definition.ParameterMaximum, clampOverflow: percolation);
        NumericInput.Real(this, RotationBox, IsSpidron ? "Азимут" : "Поворот", -1000000, 1000000);
    }
}
