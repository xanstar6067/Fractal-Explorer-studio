using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using FractalExplorerWPF.Controls;
using System.IO;
using System.Windows.Media.Imaging;
using FractalExplorerWPF;
using FractalExplorerWPF.Views;
using FractalExplorerWPF.Core.Rendering;
using FractalExplorerWPF.Core.Rendering3D;
using FractalExplorerWPF.Models;
using FractalExplorerWPF.Infrastructure;

internal static partial class Program
{
    private static void InitializeLbmStyles()
    {
        var styles = new Uri("pack://application:,,,/FractalExplorerWPF;component/Theming/ThemeStyles.xaml");
        if (!Application.Current.Resources.MergedDictionaries.Any(d => d.Source == styles))
            Application.Current.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = styles });
        FractalExplorerWPF.Theming.ThemeManager.Initialize(Application.Current);
    }

    private static async Task VerifyLbmGpuAsync()
    {
        using var sandbox = DataSandbox.Create("lbm-gpu");
        using var gpu = new LbmGpuEngine();
        Console.WriteLine(gpu.DeviceName);
        foreach (var width in new[] { 216, 134, 320 })
        foreach (var scene in Enum.GetValues<LbmScene>())
        {
            var cpu = new LbmSimulation(scene, .09f, width);
            cpu.Paint(90, 0, 4, LbmTool.Wall);
            cpu.Paint(115, cpu.Height - 1, 5, LbmTool.CoolDye);
            var flow = new LbmSimulation(cpu.Capture(.09f, .012f, LbmView.Dye));
            foreach (int steps in new[] { 1, 120 })
            {
                cpu.Advance(steps, .085f, .02f);
                gpu.Advance(flow, steps, .085f, .02f, default);
                var left = System.Runtime.InteropServices.MemoryMarshal.Cast<LbmSimulation.Site, float>(cpu.Sites.AsSpan());
                var right = System.Runtime.InteropServices.MemoryMarshal.Cast<LbmSimulation.Site, float>(flow.Sites.AsSpan());
                float max = 0;
                for (int j = 0; j < left.Length; j++) max = Math.Max(max, Math.Abs(left[j] - right[j]));
                Console.WriteLine($"{width} {scene} {flow.Step}: {max:G4}");
                Check(max < .0001 && cpu.Step == flow.Step && cpu.Walls.SequenceEqual(flow.Walls), "GPU field mismatch");
            }
        }
        foreach (int width in new[] { LbmState.MaxWidth, LbmState.MinWidth })
        {
            var limit = new LbmSimulation(LbmScene.Empty, .08f, width);
            gpu.Advance(limit, 1, .08f, .02f, default);
            Check(Math.Abs(limit.Read(limit.Count - 1).X - .08f) < .00001, "Grid limit failed");
        }
        var state = new LbmSimulation(LbmScene.Pair, .09f).Capture(.09f, .012f, LbmView.Dye) with { Backend = LbmBackend.Gpu };
        InitializeLbmStyles();
        var window = new LbmWindow();
        try
        {
            window.LoadState(state);
            window.BackendBox.SelectedIndex = 1;
            Check(window.CaptureState("").Field.SequenceEqual(state.Field), "Switch changed field");
            window.BackendBox.SelectedIndex = 0;
            Check(NumericInput.IsRegistered(window.GridSizeBox), "Unvalidated LBM width");
            window.GridSizeBox.Text = "257";
            window.ApplyGridButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            for (int k = 0; k < 500 && !window.IsEnabled; k++) await Task.Delay(10);
            Check(window.Field.Width == 258 && window.Field.Height == 129 && window.StepButton.IsEnabled &&
                window.CaptureState("").Step == state.Step, "Grid transfer changed pause or step");
            window.StepButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            for (int k = 0; k < 500 && !window.StepButton.IsEnabled; k++) await Task.Delay(10);
            var result = window.CaptureState("");
            Check(result.Step == 1 && result.Backend == LbmBackend.Gpu, "GPU step or fallback");
            await VerifyLbmAtlasAsync(window, result);
            window.BackendBox.SelectedIndex = 1;
            var expected = new LbmSimulation(result);
            expected.Advance(1, result.Speed, result.Viscosity);
            window.StepButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            for (int k = 0; k < 500 && !window.StepButton.IsEnabled; k++) await Task.Delay(10);
            var resumed = window.CaptureState("");
            Check(resumed.Step == 2 && resumed.Backend == LbmBackend.Cpu &&
                expected.Sites.SequenceEqual(new LbmSimulation(resumed).Sites), "GPU to CPU continuation");
        }
        finally { window.Close(); }
        Console.WriteLine("LBM GPU OK");
    }

    private static async Task VerifyLbmAsync(string? output)
    {
        using var sandbox = DataSandbox.Create("lbm");
        VerifyCatalogData();
        var tile = FractalCatalog.Create().Single(i => i.LaunchKey == "Lbm");
        Check(CatalogPreviewLoader.IsRendered(tile) && !CatalogPreviewLoader.UsesGpu(tile), "LBM preview queue");
        var preview = await CatalogPreviewLoader.RenderAsync(tile, default);
        Check(preview.IsFrozen && preview.PixelWidth == CatalogPreviewLoader.RenderedPixelSize, "LBM tile");
        var flow = new LbmSimulation(LbmScene.Empty, .08f);
        flow.Advance(100, .08f, .02f);
        for (int i = 0; i < flow.Count; i++)
        {
            var (rho, u, v, _) = flow.Read(i);
            Check(Math.Abs(rho - 1) < .0001 && Math.Abs(u - .08) < .0001 && Math.Abs(v) < .0001, "Uniform flow drift");
        }
        foreach (var scene in Enum.GetValues<LbmScene>())
        {
            flow = new LbmSimulation(scene, .1f);
            await Task.Run(() => flow.Advance(scene is LbmScene.Cylinder or LbmScene.Screen ? 3200 : 800, .1f, .01f));
            var probe = flow.Read(54 * flow.Width + 100);
            Console.WriteLine($"{scene} {flow.Step}: {probe}");
            if (scene == LbmScene.Cylinder)
            {
                Check(Math.Abs(probe.Y) > .0001, "Missing cylinder wake");
                if (output != null)
                {
                    Directory.CreateDirectory(output);
                    foreach (var view in Enum.GetValues<LbmView>())
                    {
                        var image = LbmRenderer.Render(flow, view, 864, 432, default);
                        var encoder = new PngBitmapEncoder();
                        encoder.Frames.Add(BitmapFrame.Create(image));
                        using var stream = File.Create(Path.Combine(output, $"lbm-{view}.png"));
                        encoder.Save(stream);
                    }
                }
            }
        }
        flow.Paint(70, 50, 5, LbmTool.Wall);
        flow.Paint(90, 50, 5, LbmTool.WarmDye);
        flow.Advance(15, .065f, .04f);
        int center = 50 * flow.Width + 70;
        Check(flow.Solid(center) && flow.Read(center).X == 0 && flow.Read(center + 20).Dye > 0, "Brush");
        var legacy = System.Text.Json.JsonSerializer.Deserialize<LbmState>("{}")!;
        Check(legacy.GridWidth == 216 && new LbmSimulation(legacy with
            { Walls = flow.Walls, Field = flow.Capture(.065f, .04f, LbmView.Dye).Field }).Height == 108, "Legacy grid");
        var enlarged = flow.Resize(432);
        Check(enlarged.Step == flow.Step && enlarged.Solid(100 * 432 + 140) && enlarged.Read(100 * 432 + 180).Dye > 0,
            "Upscale lost wall or dye");
        flow = enlarged.Resize(214);
        Check(flow.Step == enlarged.Step && flow.Solid(50 * 214 + 70) && flow.Read(50 * 214 + 90).Dye > 0,
            "Downscale lost wall or dye");
        center = 50 * flow.Width + 70;
        var state = flow.Capture(.065f, .04f, LbmView.Dye) with { SaveName = "LBM test", Timestamp = DateTime.Now };
        Check(state.GridWidth == 214 && state.Walls.Length == 214 * 107, "Padded walls leaked into checkpoint");
        using var fallback = new LbmExecution(() => throw new InvalidOperationException("No device"));
        var recovered = new LbmSimulation(state);
        fallback.Advance(recovered, LbmBackend.Gpu, 50, state.Speed, state.Viscosity, default);
        var store = new LbmSaveStore();
        var slot = store.Save(state);
        var restored = new LbmSimulation(store.LoadSlots().Slots.Single(s => s.FilePath == slot.FilePath).State);
        flow.Advance(50, state.Speed, state.Viscosity);
        restored.Advance(50, state.Speed, state.Viscosity);
        Check(fallback.Failure != null && recovered.Step == restored.Step &&
            recovered.Sites.SequenceEqual(restored.Sites), "CPU fallback lost field");
        Check(flow.Step == restored.Step && flow.Capture(.065f, .04f, LbmView.Dye).Field.SequenceEqual(
            restored.Capture(.065f, .04f, LbmView.Dye).Field), "Checkpoint mismatch");
        flow.Paint(70, 50, 5, LbmTool.Erase);
        Check(!flow.Solid(center), "Eraser");
        InitializeLbmStyles();
        var window = (LbmWindow)MainWindow.GetWindowFactory("Lbm")!();
        try
        {
            window.LoadState(state);
            await VerifyLbmAtlasAsync(window, state);
            var captured = window.CaptureState("restored");
            Check(captured.Field.SequenceEqual(state.Field) && captured.Walls.SequenceEqual(state.Walls) &&
                captured.Speed == state.Speed && captured.Viscosity == state.Viscosity && captured.View == state.View,
                "Window changed restored parameters");
            foreach (var view in Enum.GetValues<LbmView>())
            {
                var image = await LbmRenderer.RenderAsync(state with { View = view }, 432, 216, default);
                int[] pixels = new int[432 * 216];
                image.CopyPixels(pixels, 432 * 4, 0);
                Check(image.IsFrozen && pixels.Distinct().Count() > 5, $"Empty {view} render");
            }
        }
        finally { window.Close(); }
        Console.WriteLine("LBM OK");
    }

    private static async Task VerifyLbmAtlasAsync(LbmWindow window, LbmState start)
    {
        new System.Windows.Interop.WindowInteropHelper(window).EnsureHandle();
        var atlas = await window.CreateAtlasAsync() ?? throw new InvalidOperationException();
        try
        {
            var steps = (TextBox)atlas.FindName("TrialStepsBox");
            Check(NumericInput.IsRegistered(steps), "Missing trial duration validation.");
            steps.Text = "3";
            await Build();
            var tiles = atlas.TilesPanel.Children.OfType<Button>().ToArray();
            Check(tiles.Length == 9 && tiles.All(tile => tile.IsEnabled), "Incomplete D2Q9 atlas.");
            Click(tiles[0]);
            var trial = await atlas.PrepareSelectionAsync();
            var direct = new LbmSimulation(start);
            using var execution = new LbmExecution();
            execution.Advance(direct, start.Backend, 3, trial.Speed, trial.Viscosity, default);
            Check(execution.Failure == null && trial.Backend == start.Backend, "Unexpected backend");
            Check(trial.Speed != start.Speed && trial.Viscosity != start.Viscosity && trial.View == start.View &&
                Same(trial, direct.Capture(trial.Speed, trial.Viscosity, start.View)), "D2Q9 trial mismatch.");
            int[] pixels = new int[direct.Count], expected = new int[direct.Count];
            ((BitmapSource)atlas.SelectedPreview.Source).CopyPixels(pixels, direct.Width * 4, 0);
            LbmRenderer.Draw(direct, trial.View, expected);
            Check(pixels.SequenceEqual(expected), "D2Q9 preview mismatch.");

            atlas.XAxisBox.SelectedIndex = 2;
            atlas.GridSizeBox.SelectedIndex = 1;
            atlas.MaxImaginaryBox.Text = trial.Viscosity.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
            await Build();
            Check(atlas.TilesPanel.Columns == 4, "Expected four distinct LBM views.");
            var views = new HashSet<LbmView>();
            foreach (var tile in atlas.TilesPanel.Children.OfType<Button>().Take(4))
            {
                Click(tile);
                var result = await atlas.PrepareSelectionAsync();
                Check(views.Add(result.View) && result.Field.SequenceEqual(trial.Field), "View changed the flow.");
            }
            steps.Text = "10000";
            Check(!atlas.ApplyButton.IsEnabled, "Duration edit kept stale selection.");
            var pending = atlas.PrepareSelectionAsync();
            Click(atlas.CancelAtlasButton);
            try { await pending; throw new InvalidOperationException("Trial cancellation failed."); }
            catch (OperationCanceledException) { }
            Check(Same(start, window.CaptureState("cancel")), "Cancelled trial mutated source.");

            steps.Text = "3";
            await Build();
            Click((Button)atlas.TilesPanel.Children[0]);
            bool closed = false;
            atlas.Closed += (_, _) => closed = true;
            Click(atlas.ApplyButton);
            for (int i = 0; !closed && i < 500; i++) await Task.Delay(10);
            Check(closed && Same(window.CaptureState("apply"), trial with { View = LbmView.Curl }) &&
                window.StepButton.IsEnabled, "D2Q9 atlas transfer failed.");
            Click(window.AtlasUndoButton);
            Check(Same(start, window.CaptureState("undo")) && !window.AtlasUndoButton.IsEnabled,
                "Undo lost walls, dye, step or parameters.");
        }
        finally { atlas.Close(); }

        Task Build() => (Task)typeof(ParameterAtlasWindow).GetMethod("BuildAtlasAsync",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(atlas, null)!;
        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        static bool Same(LbmState a, LbmState b) =>
            a.GridWidth == b.GridWidth && a.Step == b.Step && a.Scene == b.Scene && a.Speed == b.Speed && a.Viscosity == b.Viscosity &&
            a.View == b.View && a.Walls.SequenceEqual(b.Walls) && a.Field.SequenceEqual(b.Field);
    }
}
