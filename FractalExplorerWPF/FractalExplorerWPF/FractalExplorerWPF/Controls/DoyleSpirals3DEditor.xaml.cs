using System.Windows.Controls;
using FractalExplorerWPF.Core.DoyleMath;
using FractalExplorerWPF.Models;

namespace FractalExplorerWPF.Controls;

public partial class DoyleSpirals3DEditor : System.Windows.Controls.UserControl
{
    private bool _loading = true;
    private DoyleSpirals3DSettings _settings = DoyleSpirals3DSettings.Default;

    public event EventHandler? Changed;

    public DoyleSpirals3DEditor()
    {
        InitializeComponent();
        DoyleQBox.ItemsSource = Enumerable.Range(DoylePacking.MinQ, DoylePacking.MaxQ - DoylePacking.MinQ + 1);
        Load(_settings);
    }

    internal DoyleSpirals3DSettings Capture() => _settings;

    internal void Load(DoyleSpirals3DSettings settings)
    {
        _loading = true;
        _settings = settings.Normalize();
        DoyleQBox.SelectedItem = _settings.Q;
        DoylePBox.ItemsSource = Enumerable.Range(1, _settings.Q / 2);
        DoylePBox.SelectedItem = _settings.P;
        UpdateHint();
        _loading = false;
    }

    internal void Select(DoyleCircleIndex? index)
    {
        if (_settings.Selected == index) return;
        _settings = _settings with { Selected = index };
        UpdateHint();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void OnArmsChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || DoyleQBox.SelectedItem is not int q) return;
        int p = DoylePBox.SelectedItem is int choice ? Math.Min(choice, q / 2) : _settings.P;
        if ((q, p) == (_settings.Q, _settings.P)) return;
        Load(new(q, p));
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void UpdateHint() => SelectionHint.Text = _settings.Selected is null
        ? $"Рукавов в третьем семействе: {_settings.Q - _settings.P}. Щёлкните по шару, чтобы увидеть его соседей."
        : "Выбранный шар золотой, шесть касающихся соседей голубые. Щёлкните по фону, чтобы снять выделение.";
}
