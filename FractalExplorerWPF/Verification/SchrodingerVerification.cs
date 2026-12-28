using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using FractalExplorerWPF.Controls;
using FractalExplorerWPF.Core.Quantum;
using FractalExplorerWPF.Core.Rendering;
using FractalExplorerWPF.Core.Rendering3D;
using FractalExplorerWPF.Infrastructure;
using FractalExplorerWPF.Models;
using FractalExplorerWPF.Views;

internal static partial class Program
{
    private static async Task VerifySchrodingerAsync(string[] args)
    {
        using var sandbox = DataSandbox.Create("schrodinger2d");
        string? output = ReadOption(args, "--out");
        if (output != null) Directory.CreateDirectory(output);
        const MathematicalLaboratoryKind kind = MathematicalLaboratoryKind.Schrodinger2D;
        var state = MathematicalLaboratoryCatalog.CreateDefaultState(kind);
        var defaults = state.Schrodinger!;
        using var simulation = new SchrodingerSimulation();
        var images = new HashSet<string>();
        foreach (var shape in Enum.GetValues<QuantumPotential>())
        {
            state.Mode = (int)shape;
            var bytes = await Draw(state, shape.ToString());
            Check(images.Add(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes))), $"Distinct {shape}.");
            Check(Math.Abs(simulation.Probability - 1) < 1e-10 && Math.Abs(simulation.MeanY) < 1e-9,
                $"Conservation and symmetry in {shape}.");
            Console.WriteLine($"{shape}: P(right)={simulation.RightProbability:F5}, <x>={simulation.MeanX:F3}");
            if (shape == QuantumPotential.Free)
                Check(simulation.MeanX > 30 && simulation.RightProbability > .97, "Free packet travels to the right.");
            if (shape == QuantumPotential.Barrier)
                Check(simulation.MeanX < -25 && simulation.RightProbability < .01, "Reflection at a high barrier.");
            if (shape == QuantumPotential.DoubleSlit)
            {
                Check(simulation.RightProbability is > .1 and < .7, "Partial transmission.");
                int n = simulation.Size;
                for (int i = 0; i < n * n / 2; i++)
                    Check((simulation.Wave[i] - simulation.Wave[(n - 1 - i / n) * n + i % n]).Magnitude < 1e-12,
                        "Mirror symmetry of both complex components.");
            }
        }

        state.Mode = (int)QuantumPotential.DoubleSlit;
        images.Clear();
        foreach (var display in Enum.GetValues<WaveDisplay>())
        {
            state.Schrodinger = defaults with { Display = display };
            var bytes = await Draw(state, display.ToString());
            Check(images.Add(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes))), $"Distinct {display}.");
        }
        var original = simulation.Wave.ToArray();
        state.Schrodinger = defaults with { Step = 0 };
        simulation.Calculate(state, default);
        Check(Math.Abs(simulation.MeanX + 36) < .1 && simulation.RightProbability < .002, "Initial Gaussian.");
        state.Schrodinger = defaults with { Step = 34 };
        simulation.Calculate(state, default);
        state.Schrodinger = defaults;
        simulation.Calculate(state, default);
        Check(simulation.Wave.SequenceEqual(original), "Incremental evolution matches direct replay.");
        state.Schrodinger = defaults with { Step = 450 };
        simulation.Calculate(state, default);
        Check(Math.Abs(simulation.Probability - 1) < 1e-10, "Norm remains one through wall reflections.");
        try
        {
            await MathematicalLaboratoryRenderer.RenderBitmapAsync(state, 256, 256, new CancellationToken(true));
            Check(false, "Cancelled render completed.");
        }
        catch (OperationCanceledException) { }

        var vertical = state.Clone();
        vertical.SecondaryValue = 90;
        vertical.Schrodinger = defaults with { Step = 60, Height = 0 };
        simulation.Calculate(vertical, default);
        Check(simulation.MeanY > 26 && Math.Abs(simulation.MeanX + 36) < .1, "Rotated momentum.");
        var noBarrier = simulation.Wave.ToArray();
        vertical.Mode = (int)QuantumPotential.Free;
        simulation.Calculate(vertical, default);
        Check(simulation.Wave.SequenceEqual(noBarrier), "Zero height removes the barrier.");
        var thin = state.Clone();
        thin.Mode = (int)QuantumPotential.Barrier;
        thin.TertiaryValue = 2;
        thin.Schrodinger = defaults with { Height = .5 };
        simulation.Calculate(thin, default);
        Check(simulation.Potential.ToArray().Count(v => v > 0) == 2 * simulation.Size,
            "An even-width barrier spans exactly two columns.");
        Check(simulation.RightProbability is > .02 and < .5, "Partial passage through a thin finite barrier.");

        var legacy = System.Text.Json.JsonSerializer.Deserialize<SchrodingerSettings>(
            """{"Step":156,"Height":1.6,"Display":0}""");
        Check(legacy == defaults, "Legacy saves use the original CPU grid.");
        using var gpu = new SchrodingerSimulation();
        foreach (int n in SchrodingerSettings.GridSizes)
        {
            var trial = state.Clone();
            trial.SecondaryValue = 17;
            trial.Mode = (int)QuantumPotential.Oscillator;
            trial.Schrodinger = defaults with { GridSize = n, Step = n == 145 ? 450 : n >= 512 ? 9 : 21 };
            simulation.Calculate(trial, default);
            Check(simulation.Size == n && Math.Abs(simulation.Spacing * simulation.Radius - 72) < 1e-12 &&
                Math.Abs(simulation.Probability - 1) < 1e-10, "Grid geometry and normalization.");
            trial.Schrodinger = trial.Schrodinger with { UseGpu = true };
            gpu.Calculate(trial, default);
            double error = 0;
            for (int i = 0; i < n * n; i++)
                error += Math.Pow((gpu.Wave[i] - simulation.Wave[i]).Magnitude, 2);
            Console.WriteLine($"{gpu.AdapterName}, {n}²: L2={Math.Sqrt(error):G4}, norm={gpu.Probability:G9}");
            Check(gpu.AdapterName != null && Math.Sqrt(error) < 2e-4 &&
                Math.Abs(gpu.Probability - 1) < 2e-4, "GPU matches CPU.");
            var field = gpu.Wave.ToArray();
            var target = trial.Schrodinger;
            trial.Schrodinger = target with { Step = 5 };
            gpu.Calculate(trial, default);
            trial.Schrodinger = target;
            if (n == 145)
            {
                using var cancellation = new CancellationTokenSource();
                try
                {
                    gpu.Calculate(trial, cancellation.Token, new SyncProgress<int>(_ => cancellation.Cancel()));
                    Check(false, "Cancelled GPU batch completed.");
                }
                catch (OperationCanceledException)
                {
                    Check(gpu.Step == 5 && gpu.AdapterName != null, "Keep the last complete GPU frame on cancellation.");
                }
            }
            gpu.Calculate(trial, default);
            Check(gpu.Wave.SequenceEqual(field), "GPU rewind and replay.");
            if (n == 2048)
            {
                var bitmap = await MathematicalLaboratoryRenderer.RenderBitmapAsync(trial, 256, 256,
                    default, simulation: gpu);
                Check(Pixels(bitmap).Distinct().Count() > 16, "Render the full 2048² field.");
            }
        }
        Check(SchrodingerGpuEngine.Entries.All(e => File.Exists(AppPaths.GetShaderCacheFile(e.Key))),
            "Both passes use the disk cache.");

        state.SaveName = "Пакет";
        state.AnchorX = -.37;
        state.AnchorY = .16;
        state.Rotation = 19;
        state.SecondaryValue = -23;
        state.Parameter = .8111111111111111;
        state.Schrodinger = new(53, .525, WaveDisplay.Phase, 217, true, 11);
        var store = new MathematicalLaboratorySaveStore(kind);
        store.Save(state);
        EnsureWindowThemeStyles();
        var window = new MathematicalLaboratoryWindow(kind);
        try
        {
            window.LoadState(store.Load().Single(s => s.SaveName == state.SaveName));
            var restored = window.CaptureState("restored");
            var savedPixels = await Draw(state);
            Check(restored.Schrodinger == state.Schrodinger && restored.Parameter == state.Parameter &&
                (await Draw(restored)).SequenceEqual(savedPixels), "Save, load and render the same frame.");
            var editor = (SchrodingerEditor)window.FindName("WavePanel");
            editor.HeightBox.Text = "8";
            NumericInput.CommitAll(window);
            Check(editor.Read().Height == 3, "Clamp potential.");
            editor.HeightBox.Text = "NaN";
            NumericInput.CommitAll(window);
            Check(editor.Read().Height == 3, "Recover height.");
            editor.Timeline.Value = 5;
            editor.StepButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(editor.Step == 6, "Seek and advance one step.");
            editor.PlayButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(window.CaptureState("play").Animate, "Playback starts.");
            editor.Timeline.Value = 17;
            Check(!window.CaptureState("pause").Animate && editor.Step == 17, "Scrubbing pauses playback.");
            window.LoadState(MathematicalLaboratoryCatalog.CreateDefaultState(kind));
            var content = (FrameworkElement)window.Content;
            content.Measure(new Size(1180, 760));
            content.Arrange(new Rect(0, 0, 1180, 760));
            content.UpdateLayout();
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            await (Task)typeof(MathematicalLaboratoryWindow).GetMethod("RenderAsync", flags)!.Invoke(window, null)!;
            content.UpdateLayout();
            Check(editor.Statistics.Text.Contains("P(x > 0)") && editor.Step == defaults.Step, "Publish statistics with the frame.");
            if (output != null)
            {
                var image = new RenderTargetBitmap(1180, 760, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                image.Render(content);
                WriteLSystemPng(Path.Combine(output, "window.png"), image);
            }
            editor.StepsPerFrameBox.Text = "999";
            NumericInput.CommitAll(window);
            Check(editor.Read().StepsPerFrame == SchrodingerSettings.MaxStepsPerFrame, "Clamp steps per frame.");
            editor.SetStep(393);
            editor.StepsPerFrameBox.Text = "7";
            editor.PlayButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await (Task)typeof(MathematicalLaboratoryWindow).GetMethod("RenderFrameAsync", flags)!.Invoke(window, [true])!;
            Check(editor.Step == 400 && window.CaptureState("playing").Animate,
                "Playback stays active at the previous limit.");
            await (Task)typeof(MathematicalLaboratoryWindow).GetMethod("RenderFrameAsync", flags)!.Invoke(window, [true])!;
            Check(editor.Step == 407 && editor.Timeline.Maximum >= 407,
                "Playback and the timeline extend past step 400.");
            editor.PlayButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(!window.CaptureState("pause").Animate, "Pause at the published step.");
            editor.PlayButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await (Task)typeof(MathematicalLaboratoryWindow).GetMethod("RenderFrameAsync", flags)!.Invoke(window, [true])!;
            Check(editor.Step == 414, "Resume from the paused step.");
            editor.PlayButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var later = window.CaptureState("Длинный опыт");
            store.Save(later);
            window.LoadState(store.Load().Single(s => s.SaveName == later.SaveName));
            Check(editor.Step == 414, "Load a time beyond the previous slider maximum.");
            editor.BackendBox.SelectedIndex = 1;
            editor.GridSizeBox.SelectedIndex = 3;
            await (Task)typeof(MathematicalLaboratoryWindow).GetMethod("RenderAsync", flags)!.Invoke(window, null)!;
            Check(editor.Read() == defaults with { UseGpu = true, GridSize = 289, Step = 414, StepsPerFrame = 7 } &&
                editor.Statistics.Text.Contains("P(x > 0)"), "Switch device and grid at the current time.");
        }
        finally { window.Close(); }
        Console.WriteLine("PASS (schrodinger2d): evolution, symmetry, controls, rendering, cancellation and saves.");

        async Task<byte[]> Draw(MathematicalLaboratoryState item, string? name = null)
        {
            var bitmap = await MathematicalLaboratoryRenderer.RenderBitmapAsync(item, 512, 512, default, simulation: simulation);
            if (output != null && name != null) WriteLSystemPng(Path.Combine(output, name + ".png"), bitmap);
            return Pixels(bitmap);
        }
    }
}
