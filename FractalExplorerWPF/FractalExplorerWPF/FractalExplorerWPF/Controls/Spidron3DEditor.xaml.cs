using System.Windows;
using System.Windows.Controls;
using FractalExplorerWPF.Models;

namespace FractalExplorerWPF.Controls;

public partial class Spidron3DEditor : UserControl
{
    private bool _loading = true;
    public event EventHandler? SettingsChanged;

    public Spidron3DEditor()
    {
        InitializeComponent();
        LayoutBox.ItemsSource = Enum.GetValues<Spidron3DLayout>().Select(Spidron3DSettings.Name).ToArray();
        Load(new());
    }

    internal void Load(Spidron3DSettings settings)
    {
        settings = settings.Normalize();
        _loading = true;
        LayoutBox.SelectedIndex = (int)settings.Layout;
        GapSlider.Value = settings.GapPercent;
        _loading = false;
        UpdatePresentation(settings);
    }

    internal Spidron3DSettings Capture() => new((Spidron3DLayout)LayoutBox.SelectedIndex, (int)GapSlider.Value);

    private void OnChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        UpdatePresentation(Capture());
        SettingsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void UpdatePresentation(Spidron3DSettings settings)
    {
        GapPanel.Visibility = settings.Layout == Spidron3DLayout.Single ? Visibility.Collapsed : Visibility.Visible;
        GapValue.Text = $"{settings.GapPercent}%";
    }
}
