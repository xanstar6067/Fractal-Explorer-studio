using System.Windows;
using System.Windows.Controls;
using FractalExplorerWPF.Models.Fractal3DModes;

namespace FractalExplorerWPF.Controls;

public partial class MiuraEditor : UserControl
{
    private bool _loading = true;
    public event EventHandler? FoldChanged;

    public MiuraEditor()
    {
        InitializeComponent();
        Load(MiuraOrigamiMode.DefaultFold);
    }

    internal int FoldPercent => (int)FoldSlider.Value;

    internal void Load(int percent)
    {
        _loading = true;
        FoldSlider.Value = Math.Clamp(percent, 0, 100);
        FoldValue.Text = $"{FoldPercent}%";
        _loading = false;
    }

    private void OnFoldChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading) return;
        FoldValue.Text = $"{FoldPercent}%";
        FoldChanged?.Invoke(this, EventArgs.Empty);
    }
}
