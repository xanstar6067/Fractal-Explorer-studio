using System.Windows;
using System.Windows.Controls;
using FractalExplorerWPF.Controls;
using FractalExplorerWPF.Models;

namespace FractalExplorerWPF.Views;

public partial class MathematicalLaboratoryWindow
{
    private bool IsSuperformula => LaboratoryKind == MathematicalLaboratoryKind.Superformula;
    private TextBox[] _profileFields = [];

    private void ConfigureSuperformula()
    {
        ModeLabel.Text = "Окраска";
        ((FrameworkElement)SecondaryBox.Parent).Visibility = Visibility.Collapsed;
        ((FrameworkElement)TertiaryBox.Parent).Visibility = Visibility.Collapsed;
        SuperformulaPanel.Visibility = Visibility.Visible;
        SuperformulaPresets.ItemsSource = SuperformulaPreset.All;
        var fields = new ParametricFields(this, () =>
        {
            if (_syncing) return;
            ClearSuperformulaPreset();
            ScheduleRender();
        });
        _profileFields = fields.CreateProfileFields(SuperformulaPanel, "Профиль", SuperformulaPreset.Default.Profile, () => true);
    }

    private void ClearSuperformulaPreset()
    {
        SuperformulaPresets.SelectedIndex = -1;
        CustomProfileLabel.Visibility = Visibility.Visible;
    }

    private void LoadSuperformula(SuperformulaProfile profile, int turns)
    {
        ParametricFields.WriteProfile(_profileFields, profile);
        SuperformulaPresets.SelectedItem = SuperformulaPreset.All.FirstOrDefault(p => p.Profile == profile && p.Turns == turns);
        CustomProfileLabel.Visibility = SuperformulaPresets.SelectedIndex < 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SuperformulaPreset_OnChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_syncing && SuperformulaPresets.SelectedItem is SuperformulaPreset preset)
            ApplySuperformula(preset.Profile, preset.Turns);
    }

    private void ApplySuperformula(SuperformulaProfile profile, int turns)
    {
        _syncing = true;
        try
        {
            NumericInput.CommitAll(this);
            PrimaryBox.Text = Format(turns);
            LoadSuperformula(profile, turns);
        }
        finally { _syncing = false; }
        UpdateModeUi();
        ScheduleRender();
    }
}
