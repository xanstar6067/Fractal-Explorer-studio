using FractalExplorerWPF.Core.Rendering3D;
using FractalExplorerWPF.Models;
using System.Windows;
using System.Windows.Controls;

namespace FractalExplorerWPF.Controls;

public partial class RiemannSurfaceEditor : UserControl
{
    private bool _loading = true;
    public event EventHandler? SettingsChanged;

    public RiemannSurfaceEditor()
    {
        InitializeComponent();
        FunctionBox.ItemsSource = Enum.GetValues<RiemannFunction>().Select(RiemannSurfaceSettings.Name).ToArray();
        HeightSlider.Minimum = RiemannSurfaceSettings.MinHeight;
        HeightSlider.Maximum = RiemannSurfaceSettings.MaxHeight;
        Load(new());
    }

    internal void Load(RiemannSurfaceSettings settings)
    {
        var s = settings.Normalize();
        _loading = true;
        try
        {
            FunctionBox.SelectedIndex = (int)s.Function;
            BranchHint.Text = s.Function switch
            {
                RiemannFunction.Root => "Один обход нуля ведёт на следующий лист. Через n оборотов значение w повторяется.",
                RiemannFunction.Logarithm => "Каждый обход нуля добавляет 2πi. Показан фрагмент бесконечной поверхности.",
                RiemannFunction.TwoBranchRoot => "Обход любой из точек −1 и +1 меняет знак корня. Обход обеих возвращает исходное значение.",
                _ => "Ветви сходятся в точках −1 и +1. Каждый следующий лист продолжает арксинус через один из разрезов."
            };
            CountPanel.Visibility = s.Function == RiemannFunction.TwoBranchRoot ? Visibility.Collapsed : Visibility.Visible;
            CountCaption.Text = s.Function == RiemannFunction.Root ? "Степень n" : "Листов";
            CountBox.ItemsSource = Enumerable.Range(s.MinSheets, RiemannSurfaceSettings.MaxSheets - s.MinSheets + 1);
            CountBox.SelectedItem = s.Sheets;
            SheetBox.ItemsSource = Enumerable.Range(0, s.Sheets + 1).Select(s.SheetName).ToArray();
            SheetBox.SelectedIndex = s.Sheet;
            AngleSlider.Minimum = s.MinAngle;
            AngleSlider.Maximum = s.MaxAngle;
            AngleSlider.Value = s.ProjectionDegrees;
            LeftLimit.Text = s.MinAngle == 0 ? "Re w" : $"{s.MinAngle}°";
            RightLimit.Text = s.MaxAngle == 90 ? "Im w" : $"{s.MaxAngle}°";
            HeightSlider.Value = s.HeightPercent;
            GridBox.IsChecked = s.ShowGrid;
            UpdateLabels();
            ShowValues(s);
        }
        finally { _loading = false; }
    }

    internal RiemannSurfaceSettings Capture() => new((RiemannFunction)FunctionBox.SelectedIndex,
        (int)CountBox.SelectedItem, SheetBox.SelectedIndex, (int)AngleSlider.Value,
        (int)HeightSlider.Value, GridBox.IsChecked == true);

    private void FunctionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || FunctionBox.SelectedIndex < 0) return;
        var function = (RiemannFunction)FunctionBox.SelectedIndex;
        int angle = function switch
        {
            RiemannFunction.Logarithm => 90,
            RiemannFunction.Arcsine => 0,
            _ => 30
        };
        Load(Capture() with { Function = function, ProjectionDegrees = angle, Sheet = 0 });
        SettingsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void CountChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || CountBox.SelectedItem is null) return;
        Load(Capture() with { Sheet = 0 });
        SettingsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        UpdateLabels();
        if (sender == SheetBox) ShowValues(Capture());
        SettingsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ShowValues(RiemannSurfaceSettings s)
    {
        BranchValues.Text = string.Join(Environment.NewLine, Enumerable.Range(1, s.Sheets).Select(sheet =>
        {
            var w = RiemannSurfaceMesh.ValueAtHalf(s, sheet);
            string marker = sheet == s.Sheet ? "→" : " ";
            string value = Math.Abs(w.Imaginary) < 1e-10 ? $"{w.Real:0.######}" :
                Math.Abs(w.Real) < 1e-10 ? $"{w.Imaginary:0.######}i" :
                $"{w.Real:0.######} {(w.Imaginary < 0 ? '−' : '+')} {Math.Abs(w.Imaginary):0.######}i";
            return $"{marker} k = {s.FirstBranch + sheet - 1,2}   {value}";
        }));
    }

    private void UpdateLabels()
    {
        AngleLabel.Text = $"{AngleSlider.Value:0}°";
        HeightLabel.Text = $"{HeightSlider.Value:0}%";
    }
}
