using System.Windows;
using System.Windows.Controls;
using FractalExplorerWPF.Models;

namespace FractalExplorerWPF.Controls;

public partial class Quasicrystal3DEditor : UserControl
{
    private bool _loading = true;
    public event EventHandler? SettingsChanged;

    public Quasicrystal3DEditor()
    {
        InitializeComponent();
        ViewBox.ItemsSource = Enum.GetValues<Quasicrystal3DView>().Select(Quasicrystal3DSettings.Name).ToArray();
        AxisBox.ItemsSource = Enum.GetNames<Quasicrystal3DAxis>();
        Load(new());
    }

    internal void Load(Quasicrystal3DSettings settings)
    {
        settings = settings.Normalize();
        _loading = true;
        ViewBox.SelectedIndex = (int)settings.View;
        GapSlider.Value = settings.GapPercent;
        AxisBox.SelectedIndex = (int)settings.Axis;
        SectionSlider.Value = settings.SectionPercent;
        _loading = false;
        UpdatePresentation(settings);
    }

    internal Quasicrystal3DSettings Capture() => new((Quasicrystal3DView)ViewBox.SelectedIndex,
        (int)GapSlider.Value, (Quasicrystal3DAxis)AxisBox.SelectedIndex, (int)SectionSlider.Value);

    private void OnChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        UpdatePresentation(Capture());
        SettingsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void UpdatePresentation(Quasicrystal3DSettings settings)
    {
        bool section = settings.View == Quasicrystal3DView.Section;
        GapPanel.Visibility = section ? Visibility.Collapsed : Visibility.Visible;
        SectionPanel.Visibility = section ? Visibility.Visible : Visibility.Collapsed;
        GapValue.Text = $"{settings.GapPercent}%";
        SectionValue.Text = $"{settings.SectionPercent:+0;−0;0}%";
    }
}
