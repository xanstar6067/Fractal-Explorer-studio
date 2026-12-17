using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Image = System.Windows.Controls.Image;
using FractalExplorerWPF.Core.Rendering;
using FractalExplorerWPF.Core;
using FractalExplorerWPF.Models;
using FractalExplorerWPF.Views;

namespace FractalExplorerWPF.Controls;

public sealed class JuliaMatingEditor : UserControl
{
    private readonly TextBox[] _coordinates = [new(), new(), new(), new()];
    private readonly Slider _stage = new() { Minimum = 0, Maximum = JuliaMatingSettings.MaxStage,
        TickFrequency = 1, IsSnapToTickEnabled = true, SmallChange = 1, LargeChange = 1 };
    private readonly TextBlock _caption = new() { Margin = new Thickness(0, 8, 0, 2) };
    private readonly TextBlock _note = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12 };
    private readonly Image[] _previews = [new(), new()];
    private JuliaMatingSettings? _previewPair;
    private CancellationTokenSource? _previewCts;
    private string? _error;
    internal JuliaMatingSettings? Current { get; private set; }
    private bool _loading;
    public event Action? Changed;

    public JuliaMatingEditor()
    {
        var panel = new StackPanel();
        Content = panel;
        var previews = new UniformGrid { Columns = 2 };
        panel.Children.Add(previews);
        Unloaded += (_, _) => { _previewCts?.Cancel(); _previewPair = null; };
        Loaded += (_, _) => { if (Current != null) RefreshPreviews(Current); };
        AddConstant("A", 0);
        AddConstant("B", 2);
        var swap = new Button { Content = "Поменять A и B местами", Margin = new Thickness(0, 6, 0, 0) };
        swap.Click += (_, _) =>
        {
            NumericInput.CommitAll(this);
            Apply(ReadPair().Swap());
            Changed?.Invoke();
        };
        panel.Children.Add(swap);
        panel.Children.Add(_caption);
        panel.Children.Add(_stage);
        panel.Children.Add(_note);
        Apply(new());
        for (int i = 0; i < 4; i++)
        {
            bool real = i % 2 == 0;
            NumericInput.Real(this, _coordinates[i], real ? "Re C" : "Im C", real ? -2 : -1.2, real ? 1 : 1.2);
            _coordinates[i].TextChanged += (_, _) => OnEdit();
        }
        _stage.ValueChanged += (_, _) => OnEdit();

        void AddConstant(string name, int offset)
        {
            var tile = new StackPanel();
            var preview = _previews[offset / 2];
            preview.Height = 78;
            tile.Children.Add(preview);
            tile.Children.Add(new TextBlock { Text = $"Выбрать {name}", HorizontalAlignment = HorizontalAlignment.Center });
            var pick = new Button { Content = tile, ToolTip = $"Выбрать {name} на карте Мандельброта",
                Padding = new Thickness(2), Margin = new Thickness(2, 4, 2, 4) };
            pick.Click += (_, _) => Pick(name, offset);
            previews.Children.Add(pick);
            for (int j = 0; j < 2; j++)
            {
                var row = new DockPanel { Margin = new Thickness(0, 2, 0, 0) };
                row.Children.Add(new TextBlock { Text = (j == 0 ? "Re " : "Im ") + name, Width = 48,
                    VerticalAlignment = VerticalAlignment.Center });
                row.Children.Add(_coordinates[offset + j]);
                panel.Children.Add(row);
            }
        }
    }

    private async void RefreshPreviews(JuliaMatingSettings p)
    {
        var coordinates = p with { Stage = 0 };
        if (!IsLoaded || _previewPair == coordinates) return;
        _previewPair = coordinates;
        _previewCts?.Cancel();
        using var cts = _previewCts = new();
        try
        {
            await Task.Delay(90, cts.Token);
            var pair = await Task.Run(() =>
            {
                var state = new MandelbrotState { Variant = MandelbrotVariant.Julia, Iterations = 64,
                    Palette = new() { Colors = [Colors.MidnightBlue, Colors.SteelBlue, Colors.White], ColorPeriod = 22 } };
                byte[] Render(double x, double y) => JuliaParameterAtlasRenderer.Render(state,
                    (decimal)x, (decimal)y, 144, 108, cts.Token);
                return new[] { Render(p.RealA, p.ImagA), Render(p.RealB, p.ImagB) };
            }, cts.Token);
            if (cts.IsCancellationRequested) return;
            for (int i = 0; i < pair.Length; i++)
                _previews[i].Source = BitmapSource.Create(144, 108, 96, 96, PixelFormats.Bgra32, null, pair[i], 144 * 4);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested) { }
        catch (Exception error)
        {
            if (cts.IsCancellationRequested) return;
            _previewPair = null;
            foreach (var image in _previews) image.Source = null;
            _note.Text = "Не удалось построить миниатюры. " + error.Message;
        }
        finally { if (_previewCts == cts) _previewCts = null; }
    }

    private void Pick(string name, int offset)
    {
        NumericInput.CommitAll(this);
        var p = ReadPair();
        var picker = new JuliaConstantPickerWindow(MandelbrotVariant.Mandelbrot,
            (decimal)(offset == 0 ? p.RealA : p.RealB), (decimal)(offset == 0 ? p.ImagA : p.ImagB))
            { Owner = Window.GetWindow(this), Title = $"Julia Mating · выбор {name}" };
        picker.ConstantApplied += (_, _) =>
        {
            var next = offset == 0
                ? p with { RealA = (double)picker.SelectedReal, ImagA = (double)picker.SelectedImaginary }
                : p with { RealB = (double)picker.SelectedReal, ImagB = (double)picker.SelectedImaginary };
            Apply(next);
            Changed?.Invoke();
        };
        picker.ShowDialog();
    }

    private void OnEdit()
    {
        if (_loading) return;
        Current = null;
        if (!_coordinates.All(NumericInput.IsValid)) return;
        UpdateNote(ReadPair());
        Changed?.Invoke();
    }

    private void UpdateNote(JuliaMatingSettings p)
    {
        _caption.Text = $"Стадия склейки   {p.Stage} / {JuliaMatingSettings.MaxStage}";
        _error = null;
        RefreshPreviews(p);
        try { JuliaMating.Build(p); }
        catch (ArgumentException error) { _error = error.Message; }
        Current = _error == null ? p : null;
        _note.Text = _error ?? "Показано конечное приближение. Для параметров из сопряжённых ветвей предельная склейка может вырождаться.";
    }

    public JuliaMatingSettings Capture()
    {
        var pair = ReadPair();
        if (pair != Current) UpdateNote(pair);
        return Current ?? throw new InvalidOperationException(_error);
    }

    private JuliaMatingSettings ReadPair()
    {
        NumericInput.Prepare(this);
        return new(PanelFields.ReadDouble(_coordinates[0], "Re A", -2, 1),
            PanelFields.ReadDouble(_coordinates[1], "Im A", -1.2, 1.2),
            PanelFields.ReadDouble(_coordinates[2], "Re B", -2, 1),
            PanelFields.ReadDouble(_coordinates[3], "Im B", -1.2, 1.2), (int)_stage.Value);
    }

    public void Apply(JuliaMatingSettings pair)
    {
        pair.Validate();
        _loading = true;
        double[] values = [pair.RealA, pair.ImagA, pair.RealB, pair.ImagB];
        for (int i = 0; i < values.Length; i++)
            _coordinates[i].Text = values[i].ToString("R", CultureInfo.InvariantCulture);
        _stage.Value = pair.Stage;
        _loading = false;
        UpdateNote(pair);
    }
}
