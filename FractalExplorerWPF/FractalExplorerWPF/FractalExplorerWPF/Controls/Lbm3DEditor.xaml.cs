using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using FractalExplorerWPF.Core.Rendering3D;
using FractalExplorerWPF.Models;
using static FractalExplorerWPF.Controls.PanelFields;

namespace FractalExplorerWPF.Controls;

public partial class Lbm3DEditor : UserControl, IFractal3DSimulationEditor<Lbm3DSettings>
{
    private readonly IFractal3DSimulationHost _host;
    private bool _loading = true;
    private readonly List<Lbm3DSettings> _atlasHistory = [];
    public event EventHandler? AtlasRequested;

    private void Atlas_OnClick(object sender, RoutedEventArgs e) => AtlasRequested?.Invoke(this, EventArgs.Empty);

    internal void ApplyAtlasResult(Lbm3DSettings result, Lbm3DSettings previous)
    {
        if (result.Field is null || result.Live is not null)
            throw new ArgumentException("Для переноса нужен точный снимок D3Q19.");
        result.Validate();
        Simulation.Restart(result);
        _atlasHistory.Add(previous with { Live = null });
        if (_atlasHistory.Count > 4) _atlasHistory.RemoveAt(0);
        Refresh();
        _host.ShowStatus($"Вариант LBM 3D · шаг {result.Field.Step:N0}. Поток на паузе.");
    }

    private void AtlasUndo_OnClick(object sender, RoutedEventArgs e)
    {
        if (!AtlasUndoButton.IsEnabled || _atlasHistory.Count == 0) return;
        Simulation.Restart(_atlasHistory[^1]);
        _atlasHistory.RemoveAt(_atlasHistory.Count - 1);
        Refresh();
        _host.ShowStatus("Восстановлен предыдущий поток LBM 3D.");
    }

    internal Lbm3DEditor(IFractal3DSimulationHost host)
    {
        InitializeComponent();
        _host = host;
        foreach (var scene in Enum.GetValues<Lbm3DScene>())
            SceneBox.Items.Add(new Lbm3DSettings { Scene = scene }.SceneTitle);
        Simulation = new(host, this, new()
        {
            Title = "LBM 3D",
            Create = (device, s) => new Lbm3DGpuSimulation(device, s),
            Get = state => state.Lbm,
            Set = (state, s) => state.Lbm = s,
            Live = s => s.Live,
            Field = s => s.Field,
            With = (s, live, field) => s with { Live = live, Field = field },
            InitialSteps = s => s.Field is null ? s.WarmupSteps : 0,
            PreparationMessage = s => $"D3Q19 · {s.SceneTitle} · подготовка потока…",
            Time = (frame, s) => $"D3Q19 · {s.Size}³ · шаг {frame?.Step ?? s.Field?.Step ?? 0:N0}",
            ProgressMessage = (done, total) => $"Развитие потока · {done:N0} / {total:N0} шагов"
        });
    }

    internal Fractal3DLiveSimulation<Lbm3DGpuSimulation, Lbm3DSettings, Lbm3DField, Lbm3DVolume> Simulation { get; }
    public FrameworkElement View => this;
    public int StepsPerFrame => (int)StepsSlider.Value;
    public bool IsSearching => false;
    public void CancelSearch() { }
    public bool TryBrush(MouseButtonEventArgs e) => false;

    public void Show(Lbm3DSettings s)
    {
        _loading = true;
        try
        {
            SceneBox.SelectedIndex = (int)s.Scene;
            GridBox.SelectedIndex = s.Size / 32 - 1;
            SpeedBox.Text = s.Speed.ToString("R", CultureInfo.InvariantCulture);
            ViscosityBox.Text = s.Viscosity.ToString("R", CultureInfo.InvariantCulture);
            WarmupBox.Text = s.WarmupSteps.ToString();
            StepsSlider.Value = s.StepsPerFrame;
            ViewBox.SelectedIndex = (int)s.View;
            LevelSlider.Value = s.Level;
            SolidBox.IsChecked = s.ShowSolid;
            CutBox.SelectedIndex = s.CutAxis;
            CutSlider.Value = s.CutPosition;
            PlaneBox.IsChecked = s.PlaneOnly;
            SolidBox.IsEnabled = s.Scene is not (Lbm3DScene.TaylorGreen or Lbm3DScene.Uniform);
            SceneInfo.Text = s.Scene switch
            {
                Lbm3DScene.TaylorGreen => "Периодический куб. По мере затухания вихрей уменьшайте порог.",
                Lbm3DScene.Uniform => "Однородный поток вдоль X. Выберите скорость или карту на срезе.",
                _ => "Поток вдоль X. Оси Y и Z замкнуты. Пробел запускает и останавливает расчёт."
            };
            if (!NumericInput.IsRegistered(SpeedBox))
            {
                NumericInput.Real(this, SpeedBox, "Скорость", .02, .09);
                NumericInput.Real(this, ViscosityBox, "Вязкость", .012, .12);
                NumericInput.Integer(this, WarmupBox, "Подготовка", 0, 3000);
            }
        }
        finally { _loading = false; }
    }

    public Lbm3DSettings CaptureView(Lbm3DSettings applied) => applied with
    {
        View = (Lbm3DView)ViewBox.SelectedIndex, Level = LevelSlider.Value, StepsPerFrame = StepsPerFrame,
        CutAxis = CutBox.SelectedIndex, CutPosition = CutSlider.Value,
        PlaneOnly = PlaneBox.IsChecked == true, ShowSolid = SolidBox.IsChecked == true
    };

    public void Refresh()
    {
        DeviceText.Text = Simulation.Device;
        AtlasButton.IsEnabled = Simulation.Shown is not null && !Simulation.ResetPending &&
            !Simulation.Preparing && !_host.IsSuspended && !_host.IsClosing;
        AtlasUndoButton.IsEnabled = AtlasButton.IsEnabled && !Simulation.Busy && _atlasHistory.Count > 0;
        CutSlider.IsEnabled = PlaneBox.IsEnabled = CutBox.SelectedIndex > 0;
        LevelSlider.IsEnabled = !PlaneBox.IsEnabled || PlaneBox.IsChecked != true;
    }

    private void Restart_OnClick(object sender, RoutedEventArgs e)
    {
        NumericInput.CommitAll(this);
        try
        {
            var s = CaptureView(new Lbm3DSettings
            {
                Size = (GridBox.SelectedIndex + 1) * 32,
                Scene = (Lbm3DScene)SceneBox.SelectedIndex,
                Speed = ReadDouble(SpeedBox, "Скорость", .02, .09),
                Viscosity = ReadDouble(ViscosityBox, "Вязкость", .012, .12),
                WarmupSteps = ReadInt(WarmupBox, "Подготовка", 0, 3000)
            });
            if (s.Scene == Lbm3DScene.Uniform) s = s with { View = Lbm3DView.Speed };
            Simulation.Restart(s);
        }
        catch (Exception exception) { _host.ShowStatus(exception.Message); }
    }

    private void View_OnChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        Simulation.NotifyChanged();
        _host.ScheduleRender();
    }
}
