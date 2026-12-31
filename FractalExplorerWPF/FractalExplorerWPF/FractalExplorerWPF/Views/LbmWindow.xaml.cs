using System.Windows;
using Point = System.Windows.Point;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using FractalExplorerWPF.Controls;
using FractalExplorerWPF.Core.Rendering;
using FractalExplorerWPF.Infrastructure;
using FractalExplorerWPF.Models;
using System.Globalization;

namespace FractalExplorerWPF.Views;

public partial class LbmWindow : Window
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private readonly FullscreenToggle _fullscreen = new();
    private readonly CancellationTokenSource _closing = new();
    private WriteableBitmap _image = null!;
    private int[] _pixels = [];
    private readonly List<(int X, int Y, int Radius, LbmTool Tool)> _strokes = [];
    private readonly List<LbmState> _atlasHistory = [];
    private LbmSimulation _flow = null!;
    private LbmExecution _execution = new();
    private LbmBackend Backend => BackendBox.SelectedIndex == 0 ? LbmBackend.Gpu : LbmBackend.Cpu;
    private Task _pending = Task.CompletedTask;
    private bool _ready, _running = true, _visible = true, _closed;
    private Point? _last;
    private LbmTool _tool;
    private string? _error;
    private LbmView View => (LbmView)ViewBox.SelectedIndex;

    public LbmWindow()
    {
        InitializeComponent();
        GridSizeBox.Text = LbmState.DefaultWidth.ToString(CultureInfo.InvariantCulture);
        NumericInput.Integer(this, GridSizeBox, "Ширина сетки", LbmState.MinWidth, LbmState.MaxWidth,
            step: 2, roundFractional: true);
        SceneBox.SelectedIndex = 0;
        _ready = true;
        UpdateBackendHint();
        Restart();
        _timer.Tick += (_, _) =>
        {
            if (_running && _pending.IsCompleted && WindowState != WindowState.Minimized)
                _pending = AdvanceAsync((int)Batch.Value);
        };
        Loaded += (_, _) => _timer.Start();
        Closed += async (_, _) =>
        {
            _closed = true;
            _timer.Stop();
            _closing.Cancel();
            await _pending;
            _execution.Dispose();
            _closing.Dispose();
        };
    }

    private void BackendChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_ready) UpdateBackendHint();
    }

    private void UpdateBackendHint()
    {
        BackendHint.Text = Backend == LbmBackend.Cpu ? "Расчёт на процессоре" :
            _execution.DeviceName ?? "ГП подключится при следующем шаге";
        BackendHint.ToolTip = BackendHint.Text;
    }

    private void Restart()
    {
        InstallFlow(new LbmSimulation((LbmScene)SceneBox.SelectedIndex, (float)Speed.Value, _flow?.Width ?? LbmState.DefaultWidth));
        Present();
    }

    private void InstallFlow(LbmSimulation flow)
    {
        if (_image?.PixelWidth != flow.Width)
        {
            var image = new WriteableBitmap(flow.Width, flow.Height, 96, 96, PixelFormats.Bgr32, null);
            _pixels = new int[flow.Count];
            _image = image;
            Field.Width = flow.Width;
            Field.Height = flow.Height;
            Field.Source = image;
            GridInfo.Text = $"D2Q9   ·   {flow.Width} × {flow.Height}";
            BoundaryHint.Text = $"Поток идёт слева направо. По вертикали поле замкнуто. Ширина зоны входа и выхода — {flow.Buffer} кл. с каждой стороны.";
        }
        GridSizeBox.Text = flow.Width.ToString(CultureInfo.InvariantCulture);
        _flow = flow;
        _last = null;
        _strokes.Clear();
        _error = null;
    }

    private async void ApplyGrid(object sender, RoutedEventArgs e)
    {
        NumericInput.CommitAll(this);
        int width = int.Parse(GridSizeBox.Text, CultureInfo.InvariantCulture);
        if (width == _flow.Width) return;
        bool resume = _running;
        IsEnabled = false;
        SetRunning(false);
        try
        {
            await _pending;
            if (_closed) return;
            var token = _closing.Token;
            Status.Text = $"Перенос потока на сетку {width} × {width / 2}…";
            resume &= _error == null;
            var resized = await Task.Run(() => _flow.Resize(width, token), token);
            if (_closed) return;
            InstallFlow(resized);
            SetRunning(resume);
        }
        catch (OperationCanceledException) when (_closed) { }
        catch (Exception ex)
        {
            GridSizeBox.Text = _flow.Width.ToString(CultureInfo.InvariantCulture);
            _error = $"Не удалось изменить сетку. {ex.Message}";
            SetRunning(false);
        }
        finally { IsEnabled = true; }
    }

    private void Present()
    {
        foreach (var stroke in _strokes) _flow.Paint(stroke.X, stroke.Y, stroke.Radius, stroke.Tool);
        _strokes.Clear();
        LbmRenderer.Draw(_flow, View, _pixels);
        _image.WritePixels(new Int32Rect(0, 0, _image.PixelWidth, _image.PixelHeight), _pixels, _image.PixelWidth * 4, 0);
        Status.Text = _error ?? $"Шаг {_flow.Step:N0}    ·    {(_running ? "Расчёт" : "Пауза")}";
        Legend.Text = View switch
        {
            LbmView.Speed => "От тёмного к светлому · 0 … 0,18 клетки за шаг",
            LbmView.Pressure => "Синий — ниже фонового, красный — выше. Диапазон ±0,0067.",
            LbmView.Dye => "Две краски смешиваются в потоке. На входе постоянно подаются новые полосы.",
            _ => "Голубой — против часовой стрелки, оранжевый — по часовой. Диапазон ±0,01."
        };
    }

    // Only the worker accesses this instance during an advance. A reset replaces the
    // instance, and brushes are queued until the next publication on the dispatcher.
    private async Task AdvanceAsync(int steps)
    {
        var flow = _flow;
        float speed = (float)Speed.Value, viscosity = (float)Viscosity.Value;
        var token = _closing.Token;
        StepButton.IsEnabled = false;
        var backend = Backend;
        try
        {
            await Task.Run(() => _execution.Advance(flow, backend, steps, speed, viscosity, token), token);
            if (flow == _flow) _error = null;
        }
        catch (OperationCanceledException) when (_closed) { return; }
        catch (InvalidOperationException ex)
        {
            if (flow == _flow)
            {
                _error = ex.Message;
                SetRunning(false);
            }
        }
        if (_closed) return;
        if (_execution.Failure is { } reason)
        {
            _execution = new();
            BackendBox.SelectedIndex = 1;
            BackendHint.Text = "ГП недоступен. Расчёт продолжен на ЦП.";
            BackendHint.ToolTip = reason;
        }
        else if (backend == LbmBackend.Gpu && Backend == backend) UpdateBackendHint();
        Present();
        StepButton.IsEnabled = !_running;
    }

    private void SetRunning(bool run)
    {
        _running = run;
        RunButton.Content = run ? "Пауза" : "Пуск";
        StepButton.IsEnabled = !run && _pending.IsCompleted;
        if (_pending.IsCompleted) Present();
    }

    private void ToggleRun(object sender, RoutedEventArgs e) => SetRunning(!_running);
    private void SingleStep(object sender, RoutedEventArgs e)
    {
        if (!_running && _pending.IsCompleted) _pending = AdvanceAsync(1);
    }
    private void Reset(object sender, RoutedEventArgs e) => Restart();
    private void SceneChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_ready) Restart();
    }
    private void ViewChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_ready && _pending.IsCompleted) Present();
    }
    private void ToolChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_ready && ToolBox.SelectedIndex >= 2) ViewBox.SelectedIndex = (int)LbmView.Dye;
    }

    private void StartStroke(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton is not (MouseButton.Left or MouseButton.Right)) return;
        _tool = e.ChangedButton == MouseButton.Right ? LbmTool.Erase : (LbmTool)ToolBox.SelectedIndex;
        if (Field.CaptureMouse()) Stroke(e.GetPosition(Field));
    }

    private void MoveStroke(object sender, MouseEventArgs e)
    {
        if (Field.IsMouseCaptured) Stroke(e.GetPosition(Field));
    }

    private void Stroke(Point point)
    {
        if (point.X < 0 || point.Y < 0 || point.X >= Field.Width || point.Y >= Field.Height)
        {
            _last = null;
            return;
        }
        Point start = _last ?? point;
        int n = Math.Max(1, (int)Math.Ceiling((point - start).Length));
        for (int k = 1; k <= n; k++)
        {
            Point p = start + (point - start) * (k / (double)n);
            _strokes.Add(((int)p.X, (int)p.Y, (int)Radius.Value, _tool));
        }
        _last = point;
        if (_pending.IsCompleted) Present();
    }

    private void EndStroke(object sender, MouseButtonEventArgs e) => Field.ReleaseMouseCapture();
    private void LostStroke(object sender, MouseEventArgs e) => _last = null;

    internal LbmState CaptureState(string name) =>
        _flow.Capture((float)Speed.Value, (float)Viscosity.Value, View) with { Backend = Backend, SaveName = name, Timestamp = DateTime.Now };

    internal void LoadState(LbmState state)
    {
        InstallFlow(new LbmSimulation(state));
        _ready = false;
        BackendBox.SelectedIndex = state.Backend == LbmBackend.Gpu ? 0 : 1;
        UpdateBackendHint();
        SceneBox.SelectedIndex = (int)state.Scene;
        ViewBox.SelectedIndex = (int)state.View;
        Speed.Value = state.Speed;
        Viscosity.Value = state.Viscosity;
        _ready = true;
        SetRunning(false);
    }

    private async Task<bool> FreezeAsync()
    {
        NumericInput.CommitAll(this);
        IsEnabled = false;
        SetRunning(false);
        try { await _pending; }
        finally { IsEnabled = true; }
        return !_closed;
    }

    private async void OpenAtlas(object sender, RoutedEventArgs e)
    {
        if (await CreateAtlasAsync() is { } atlas) atlas.ShowDialog();
    }

    internal async Task<LbmAtlasWindow?> CreateAtlasAsync()
    {
        if (!await FreezeAsync()) return null;
        var previous = CaptureState("atlas");
        var atlas = new LbmAtlasWindow(previous) { Owner = this };
        atlas.ParametersApplied += async (_, _) =>
        {
            try
            {
                var result = await atlas.PrepareSelectionAsync();
                if (_closed) return;
                LoadState(result);
                _atlasHistory.Add(previous);
                if (_atlasHistory.Count > 4) _atlasHistory.RemoveAt(0);
                AtlasUndoButton.IsEnabled = true;
                atlas.Close();
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { Status.Text = $"Не удалось применить вариант LBM · {ex.Message}"; }
        };
        return atlas;
    }

    private async void UndoAtlas(object sender, RoutedEventArgs e)
    {
        if (_atlasHistory.Count == 0 || !await FreezeAsync()) return;
        LoadState(_atlasHistory[^1]);
        _atlasHistory.RemoveAt(_atlasHistory.Count - 1);
        AtlasUndoButton.IsEnabled = _atlasHistory.Count > 0;
    }

    private async void Saves(object sender, RoutedEventArgs e)
    {
        if (!await FreezeAsync()) return;
        SaveManagerWindow.Open(this, new SaveManagerConfiguration<LbmState>
        {
            WindowTitle = "Сохранение/Загрузка · Гидродинамика LBM",
            Store = new LbmSaveStore(),
            CaptureState = CaptureState, LoadState = LoadState,
            CapturePreview = (w, h) => LbmRenderer.Render(_flow, View, w, h, default),
            RenderPreviewAsync = LbmRenderer.RenderAsync,
            GetName = s => s.SaveName, GetTimestamp = s => s.Timestamp,
            GetDetails = s => $"{s.Timestamp:g} · {s.GridWidth} × {s.GridWidth / 2} · шаг {s.Step:N0} · скорость {s.Speed:G3} · ν {s.Viscosity:G3}",
            PreviewHeight = 240
        });
    }

    private async void Export(object sender, RoutedEventArgs e)
    {
        if (!await FreezeAsync()) return;
        var state = CaptureState("export");
        ImageExportManagerWindow.Open(this, new ImageExportConfiguration
        {
            WindowTitle = "Экспорт потока LBM", FileNamePrefix = "lbm",
            InitialWidth = 1728, InitialHeight = 864, HasNativeSsaa = false,
            RenderAsync = (request, token, progress) => LbmRenderer.RenderAsync(state, request.Width, request.Height, token, progress)
        });
    }

    private void TogglePanel(object sender, RoutedEventArgs e) =>
        FractalControlPanel.Toggle(ref _visible, ControlsColumn, ControlsHost, ToggleButton, 320);

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Space && Keyboard.FocusedElement is not ComboBox { IsDropDownOpen: true })
        {
            SetRunning(!_running);
            e.Handled = true;
        }
        else if (e.Key == Key.F11 || e.Key == Key.Escape && _fullscreen.IsActive)
        {
            _fullscreen.Toggle(this);
            e.Handled = true;
        }
    }
}
