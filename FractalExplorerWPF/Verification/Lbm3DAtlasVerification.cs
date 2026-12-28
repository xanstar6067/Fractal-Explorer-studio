using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using FractalExplorerWPF.Controls;
using FractalExplorerWPF.Core.Rendering3D;
using FractalExplorerWPF.Models;
using FractalExplorerWPF.Views;

internal static partial class Program
{
    private static async Task VerifyLbm3DAtlasAsync()
    {
        using var sandbox = DataSandbox.Create("Lbm3DAtlas");
        EnsureWindowThemeStyles();
        const Fractal3DKind kind = Fractal3DKind.Lbm3D;
        var state = Fractal3DCatalog.CreateDefaultState(kind);
        foreach (var scene in Enum.GetValues<Lbm3DScene>())
        foreach (var (axis, plane) in new[] { (0, false), (1, false), (3, true) })
        {
            state.Lbm = new Lbm3DSettings
            {
                Scene = scene, CutAxis = axis, PlaneOnly = plane, Size = 32,
                Speed = .061234567890123456, Viscosity = .031234567890123456
            };
            var atlas = new Lbm3DAtlasWindow(state);
            try
            {
                var copy = state.Clone();
                atlas.ApplySelectionTo(copy);
                Check(copy.Lbm == state.Lbm, "LBM atlas rounded the starting point.");
                int count = scene is Lbm3DScene.TaylorGreen or Lbm3DScene.Uniform ? 3 : 4;
                if (axis != 0 && !plane) count++;
                Check(Boxes(atlas).Length == count && Boxes(atlas).All(NumericInput.IsRegistered) &&
                    NumericInput.IsRegistered(E<TextBox>(atlas, "TrialStepsBox")), "Unexpected active LBM axes or validation.");
            }
            finally { atlas.Close(); }
        }

        state.Lbm = new Lbm3DSettings { Size = 32, Scene = Lbm3DScene.Sphere };
        using var renderer = new Fractal3DRenderer();
        using var direct = new Lbm3DGpuSimulation(renderer.DeviceHost, state.Lbm);
        direct.Advance(7, CancellationToken.None);
        var original = direct.ReadCheckpoint(direct.Publish());
        state.Lbm = state.Lbm with { Field = original };
        var main = new Fractal3DWindow(kind);
        Lbm3DAtlasWindow? grid = null;
        try
        {
            new System.Windows.Interop.WindowInteropHelper(main).EnsureHandle();
            Set(main, "_suspended", true);
            main.LoadState(state);
            var editor = SimulationEditor<Lbm3DEditor>(main);
            var live = editor.Simulation;
            await Wait(() => !live.Busy);
            Set(main, "_suspended", false);
            live.Resume();
            await ShowFrame();
            E<TextBox>(editor, "SpeedBox").Text = ".02";
            grid = (Lbm3DAtlasWindow)Invoke(main, "CreateLbmAtlas")!;
            var before = main.CaptureState("atlas");
            Check(!live.Running && before.Lbm.Speed == state.Lbm.Speed, "Draft speed changed the starting flow.");
            E<TextBox>(grid, "TrialStepsBox").Text = "3";
            await Build(grid);
            var tiles = Tiles(grid);
            Check(tiles.Length == 9 && tiles.All(b => b.IsEnabled), "Expected nine D3Q19 previews.");
            Click(tiles[0]);
            var selected = (await grid.PrepareSelectionAsync(before)).Lbm;
            direct.Reset(selected with { Field = original });
            direct.Advance(3, CancellationToken.None);
            var expected = direct.ReadCheckpoint(direct.Publish());
            Check(selected.Speed != state.Lbm.Speed && selected.Viscosity != state.Lbm.Viscosity &&
                selected.Live is null && Equal(selected.Field, expected), "Trial diverged from direct D3Q19.");
            Set(main, "_suspended", true);
            Click(E<Button>(grid, "ApplyButton"));
            await Wait(() => live.Settings.Field?.Step == 10);
            grid = null;
            Check(!live.Running && live.ResetPending, "Selection must queue a paused checkpoint.");
            Set(main, "_suspended", false);
            live.Resume();
            await ShowFrame();
            Check(Equal(main.CaptureState("selected").Lbm.Field, expected), "Applied flow mismatch.");
            Click(E<Button>(editor, "AtlasUndoButton"));
            await ShowFrame();
            var restored = main.CaptureState("undo").Lbm;
            Check(Equal(restored.Field, original) && restored.Speed == state.Lbm.Speed &&
                restored.Viscosity == state.Lbm.Viscosity && !E<Button>(editor, "AtlasUndoButton").IsEnabled,
                "Undo failed to restore the previous flow.");
            async Task ShowFrame()
            {
                await Wait(() => !live.Busy && live.Pending is not null);
                await Display(main);
            }
        }
        finally
        {
            grid?.Close();
            main.Close();
        }
        Console.WriteLine("PASS (lbm3d-atlas): active axes, GPU previews, exact D3Q19 transfer and undo.");

        static bool Equal(Lbm3DField? a, Lbm3DField b) =>
            a != null && a.Step == b.Step && a.Populations.SequenceEqual(b.Populations);

        const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        static T E<T>(FrameworkElement element, string name) where T : class => (T)element.FindName(name);
        static void Set(object target, string name, object value) =>
            target.GetType().GetField(name, Hidden)!.SetValue(target, value);
        static object? Invoke(object target, string method) =>
            target.GetType().GetMethod(method, Hidden)!.Invoke(target, null);
        static Task Build(ParameterAtlasWindow atlas) =>
            (Task)typeof(ParameterAtlasWindow).GetMethod("BuildAtlasAsync", Hidden)!.Invoke(atlas, null)!;
        static Task Display(Fractal3DWindow window)
        {
            var method = window.GetType().GetMethod("RenderFrameAsync", Hidden)!;
            var quality = Enum.Parse(method.GetParameters()[0].ParameterType, "Full");
            return (Task)method.Invoke(window, [quality])!;
        }
        static async Task Wait(Func<bool> condition)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            while (!condition() && watch.Elapsed.TotalSeconds < 90) await Task.Delay(15);
            Check(condition(), "Timed out awaiting atlas/simulation work.");
        }
        static TextBox[] Boxes(ParameterAtlasWindow atlas) =>
            E<WrapPanel>(atlas, "FixedPointPanel").Children.OfType<StackPanel>()
                .Select(panel => panel.Children.OfType<TextBox>().Single()).ToArray();
        static Button[] Tiles(ParameterAtlasWindow atlas) =>
            E<UniformGrid>(atlas, "TilesPanel").Children.OfType<Button>().ToArray();
        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    }
}
