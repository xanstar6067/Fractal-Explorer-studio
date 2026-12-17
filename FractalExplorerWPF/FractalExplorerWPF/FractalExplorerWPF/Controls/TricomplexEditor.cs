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
    private readonly TextBox[] _angles = new TextBox[28];
    public event Action? AtlasRequested;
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
        var atlas = new Button { Content = "Атлас параметров", Margin = new Thickness(0,8,0,6) };
        atlas.Click += (_, _) => AtlasRequested?.Invoke();
        panel.Children.Add(atlas);
        panel.Children.Add(new TextBlock { Text = "Повороты 8D в порядке сверху вниз", TextWrapping = TextWrapping.Wrap });
        var rotations = new StackPanel();
        panel.Children.Add(new ScrollViewer { Content = rotations, MaxHeight = 210,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        for (int i = 0; i < _angles.Length; i++)
        {
            var box = _angles[i] = new TextBox { Text = "0" };
            Row(TricomplexSlice.PlaneName(i) + ", °", box, rotations);
            NumericSpinner.SetIsEnabled(box, true);
            NumericInput.Real(this, box, "Угол", -180, 180);
            box.TextChanged += (_, _) => { if (!_loading) Changed?.Invoke(); };
        }
        var reset = new Button { Content = "Обнулить углы", Margin = new Thickness(0,4,0,0) };
        reset.Click += (_, _) =>
        {
            NumericInput.CommitAll(this);
            Apply(Capture() with { Angles = new TricomplexSlice().Angles });
            Changed?.Invoke();
        };
        panel.Children.Add(reset);
        Apply(new());

        TextBlock Row(string name, Control field, StackPanel? parent = null)
        {
            var row = new DockPanel { Margin = new Thickness(0,2,0,2) };
            var label = new TextBlock { Text = name, Width = parent == null ? 62 : 112, VerticalAlignment = VerticalAlignment.Center };
            row.Children.Add(label);
            row.Children.Add(field);
            (parent ?? panel).Children.Add(row);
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
        var next = previous with { X = axes[0], Y = axes[1], Z = axes[2] };
        var old = previous.FixedAxes.Zip(previous.Offsets).ToDictionary();
        Apply(next.WithValues(next.FixedAxes.Select(i => old.GetValueOrDefault(i)).ToArray(), previous.Angles));
        Changed?.Invoke();
    }

    public TricomplexSlice Capture()
    {
        NumericInput.Prepare(this);
        return _slice.WithValues(_values.Select(box => PanelFields.ReadDouble(box, "Смещение", -2, 2)).ToArray(),
            _angles.Select(box => PanelFields.ReadDouble(box, "Угол", -180, 180)));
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
        foreach (var (box, angle) in _angles.Zip(slice.Angles))
            box.Text = angle.ToString("R", CultureInfo.InvariantCulture);
        _loading = false;
    }
}
