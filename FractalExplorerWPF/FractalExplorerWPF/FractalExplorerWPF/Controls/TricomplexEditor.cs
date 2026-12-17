using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using FractalExplorerWPF.Models;

namespace FractalExplorerWPF.Controls;

public sealed class TricomplexEditor : UserControl
{
    private readonly ComboBox[] _axes = new ComboBox[3];
    private readonly TextBox[] _values = new TextBox[5];
    private readonly TextBlock[] _labels = new TextBlock[5];
    private TricomplexSlice _slice = new();
    private bool _loading;
    public event Action? Changed;

    public TricomplexEditor()
    {
        var panel = new StackPanel();
        Content = panel;
        for (int i = 0; i < 3; i++)
        {
            int index = i;
            var box = _axes[i] = new ComboBox { ItemsSource = TricomplexSlice.Names };
            Row("Ось " + "XYZ"[i], box);
            box.SelectionChanged += (_, _) => SelectAxis(index);
        }
        panel.Children.Add(new TextBlock { Text = "Фиксированные координаты", Margin = new Thickness(0,8,0,4) });
        for (int i = 0; i < 5; i++)
        {
            var box = _values[i] = new TextBox { Text = "0" };
            _labels[i] = Row("", box);
            NumericInput.Real(this, box, "Смещение", -2, 2);
            box.TextChanged += (_, _) => { if (!_loading) Changed?.Invoke(); };
        }
        Apply(new());

        TextBlock Row(string name, Control field)
        {
            var row = new DockPanel { Margin = new Thickness(0,2,0,2) };
            var label = new TextBlock { Text = name, Width = 62, VerticalAlignment = VerticalAlignment.Center };
            row.Children.Add(label);
            row.Children.Add(field);
            panel.Children.Add(row);
            return label;
        }
    }

    private void SelectAxis(int index)
    {
        int selected = _axes[index].SelectedIndex;
        if (_loading || selected < 0) return;
        NumericInput.CommitAll(this);
        var previous = Capture();
        int[] axes = previous.Axes;
        int other = Array.IndexOf(axes, selected);
        if (other >= 0) axes[other] = axes[index];
        axes[index] = selected;
        var next = new TricomplexSlice(axes[0], axes[1], axes[2]);
        var old = previous.FixedAxes.Zip(previous.Offsets).ToDictionary();
        Apply(WithOffsets(next, next.FixedAxes.Select(i => old.GetValueOrDefault(i)).ToArray()));
        Changed?.Invoke();
    }

    private static TricomplexSlice WithOffsets(TricomplexSlice s, double[] v) =>
        s with { A = v[0], B = v[1], C = v[2], D = v[3], E = v[4] };

    public TricomplexSlice Capture()
    {
        NumericInput.Prepare(this);
        return WithOffsets(_slice, _values.Select(box => PanelFields.ReadDouble(box, "Смещение", -2, 2)).ToArray());
    }

    public void Apply(TricomplexSlice slice)
    {
        slice.Validate();
        _loading = true;
        _slice = slice;
        foreach (var (box, axis) in _axes.Zip(slice.Axes)) box.SelectedIndex = axis;
        int j = 0;
        foreach (var (axis, value) in slice.FixedAxes.Zip(slice.Offsets))
        {
            _labels[j].Text = TricomplexSlice.Names[axis];
            _values[j++].Text = value.ToString("R", CultureInfo.InvariantCulture);
        }
        _loading = false;
    }
}
