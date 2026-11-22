using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using FractalExplorerWPF.Controls;
using FractalExplorerWPF.Core.Rendering3D;
using FractalExplorerWPF.Core.WaveMath;
using FractalExplorerWPF.Infrastructure;
using FractalExplorerWPF.Models;
using FractalExplorerWPF.Views;

internal static partial class Program
{
    private static async Task VerifyStandingWavesAsync()
    {
        VerifyCatalogData();
        VerifyCatalogSearch();
        const Fractal3DKind kind = Fractal3DKind.StandingWaves;
        var state = Fractal3DCatalog.CreateDefaultState(kind);
        var wave = new StandingWaveSettings
        {
            Modes = [new(2, 1, 1)],
            View = StandingWaveView.Slice, Axis = StandingWaveAxis.X
        };
        double frequency = StandingWave.Frequency(wave, wave.Modes[0]);
        Check(Math.Abs(frequency - Math.Sqrt(6) / 4) < 1e-12, "Частота моды куба 2×2×2.");
        state.StandingWave = wave;

        EnsureWindowThemeStyles();
        VerifyStandingWaveEditorLayout();
        var window = new Fractal3DWindow(kind);
        try
        {
            window.LoadState(state);
            var editor = (StandingWaveEditor)window.FindName("WaveEditor");
            Check(editor.Visibility == Visibility.Visible, "Панель стоячих волн видима.");
            Check(((FrameworkElement)window.FindName("InitialPreparationLayer")).Visibility == Visibility.Visible,
                "Стоячие волны используют общий экран подготовки.");
            ((Button)editor.FindName("AddButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(editor.Capture().Modes.Length == 2, "Добавление моды.");
            VerifyStandingWaveNumericInput(window, editor);
        }
        finally { window.Close(); }

        var store = new Fractal3DSaveStore(kind);
        state.SaveName = $"Standing waves {Guid.NewGuid():N}";
        state.StandingWave = wave with { Time = .43, Cutaway = true, CutPosition = .31, Resolution = 96 };
        store.Save(state);
        var saved = store.Load().Single(scene => scene.SaveName == state.SaveName).StandingWave!;
        Check(saved.Modes.SequenceEqual(wave.Modes) && (saved with { Modes = state.StandingWave.Modes }) == state.StandingWave,
            "Время, моды и параметры вида переживают сохранение.");
        Check(!ReferenceEquals(state.Clone().StandingWave?.Modes, state.StandingWave.Modes),
            "Копия кадра не делит редактируемый список мод с оригиналом.");

        using var renderer = new Fractal3DRenderer();
        foreach (var preset in Fractal3DCatalog.GetPresets(kind))
        {
            var pixels = Pixels(await renderer.RenderAsync(preset, 144, 120, null, CancellationToken.None));
            Check(HasFractal3DStructure(pixels, 144, 120), $"Видны детали пресета «{preset.SaveName}».");
        }

        byte[] node = await Slice(wave);
        byte[] antinode = await Slice(wave with { CutPosition = .25 });
        byte[] opposite = await Slice(wave with { CutPosition = .25, Time = .5 / frequency });
        byte[] zero = await Slice(wave with { Modes = [new(2, 1, 1, 0)] });
        int nodeError = node.Zip(zero, (left, right) => Math.Abs(left - right)).Max();
        Check(nodeError <= 2, $"Срединное сечение по X совпадает с узлом моды (2,1,1). Разница каналов: {nodeError}.");
        Check(antinode.Zip(zero, (left, right) => Math.Abs(left - right)).Max() > 80 &&
              antinode.Zip(opposite, (left, right) => Math.Abs(left - right)).Max() > 80,
            "Пучность видима, через полпериода знак поля меняется.");
        Console.WriteLine("PASS (standing-waves): frequency, nodal slice, sign change, presets, numeric editor and saves.");

        async Task<byte[]> Slice(StandingWaveSettings settings)
        {
            state.StandingWave = settings;
            state.CameraYaw = 90;
            state.CameraPitch = 0;
            return Pixels(await renderer.RenderAsync(state, 104, 88, null, CancellationToken.None));
        }
    }

    private static void VerifyStandingWaveNumericInput(Fractal3DWindow window, StandingWaveEditor editor)
    {
        var previousCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            var speed = (TextBox)editor.FindName("SpeedBox");
            speed.Text = "1,25";
            Check(NumericInput.TryReadReal(speed.Text, out double liveSpeed) && liveSpeed == 1.25 &&
                  window.CaptureState("wave").StandingWave!.PlaybackSpeed == 1.25,
                "Десятичная запятая применяется и при английской культуре.");

            var mode = StandingWaveModeFields(editor);
            (TextBox Box, string Draft, string Expected, Func<StandingWaveSettings, double> Read)[] cases =
            [
                (mode[0], "2,6", "3", settings => settings.Modes[0].X),
                (mode[1], "2.4999999999999999", "2", settings => settings.Modes[0].Y),
                (mode[2], "1e900", "12", settings => settings.Modes[0].Z),
                (mode[3], "-1", "0", settings => settings.Modes[0].Amplitude),
                (mode[4], "-1e900", "-180", settings => settings.Modes[0].Phase),
                ((TextBox)editor.FindName("LengthXBox"), "9", "4", settings => settings.LengthX),
                ((TextBox)editor.FindName("LengthYBox"), "0", "1", settings => settings.LengthY),
                ((TextBox)editor.FindName("LengthZBox"), "1e900", "4", settings => settings.LengthZ),
                ((TextBox)editor.FindName("TimeBox"), "99999", "10000", settings => settings.Time),
                (speed, "0", "0.01", settings => settings.PlaybackSpeed),
                ((TextBox)editor.FindName("LevelBox"), "2", "1", settings => settings.Level),
                ((TextBox)editor.FindName("NodeWidthBox"), "0.2", "0.15", settings => settings.NodeWidth),
                ((TextBox)editor.FindName("PositionBox"), "-1", "0.01", settings => settings.CutPosition)
            ];
            foreach (var (box, draft, _, _) in cases) box.Text = draft;
            NumericInput.CommitAll(window);
            var captured = window.CaptureState("wave").StandingWave!;
            foreach (var (box, draft, expected, read) in cases)
                Check(box.Text == expected && NumericInput.GetHasNotice(box) &&
                      read(captured) == double.Parse(expected, CultureInfo.InvariantCulture),
                    $"Ввод {draft} исправлен на {expected} в поле и модели, с подсказкой.");

            foreach (string draft in new[] { "NaN", "Infinity", "-Infinity", "abc", "1e-" })
            {
                speed.Text = draft;
                speed.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, speed, null)
                {
                    RoutedEvent = Keyboard.LostKeyboardFocusEvent
                });
                Check(speed.Text == "0.01" && NumericInput.GetMessage(speed).Contains("восстановлено"),
                    $"Черновик {draft} восстанавливает последнее корректное значение при потере фокуса.");
            }
        }
        finally { CultureInfo.CurrentCulture = previousCulture; }
    }

    private static void VerifyStandingWaveEditorLayout()
    {
        var editor = new StandingWaveEditor();
        editor.Load(new StandingWaveSettings { Modes = [new(12, 12, 12, 1.25, -180)], Cutaway = true });
        // Available editor width in the sidebar when the vertical scrollbar is visible.
        const double width = 309;
        editor.Measure(new Size(width, double.PositiveInfinity));
        editor.Arrange(new Rect(0, 0, width, editor.DesiredSize.Height));
        editor.UpdateLayout();

        var compactFields = new[] { "SpeedBox", "LevelBox", "PositionBox" }
            .Select(name => (TextBox)editor.FindName(name));
        foreach (var box in StandingWaveModeFields(editor).Concat(compactFields))
        {
            var host = (ScrollViewer)box.Template.FindName("PART_ContentHost", box);
            var textStart = box.GetRectFromCharacterIndex(0);
            var textEnd = box.GetRectFromCharacterIndex(box.Text.Length - 1, trailingEdge: true);
            var textArea = host.TransformToAncestor(box).TransformBounds(new Rect(host.RenderSize));
            Check(!textStart.IsEmpty && !textEnd.IsEmpty &&
                  textStart.Left >= textArea.Left - 0.5 && textEnd.Right <= textArea.Right + 0.5,
                $"В поле «{System.Windows.Automation.AutomationProperties.GetName(box)}» полностью видно число {box.Text}.");
        }
    }

    private static TextBox[] StandingWaveModeFields(StandingWaveEditor editor)
    {
        var rows = (StackPanel)editor.FindName("ModeRows");
        return ((Grid)rows.Children[0]).Children.OfType<StackPanel>()
            .Select(group => group.Children.OfType<TextBox>().Single()).ToArray();
    }
}
