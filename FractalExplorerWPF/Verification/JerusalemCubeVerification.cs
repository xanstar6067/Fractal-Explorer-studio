using System.IO;
using System.Numerics;
using System.Windows.Controls;
using FractalExplorerWPF;
using FractalExplorerWPF.Controls;
using FractalExplorerWPF.Core.Rendering3D;
using FractalExplorerWPF.Infrastructure;
using FractalExplorerWPF.Models;
using FractalExplorerWPF.Views;

internal static partial class Program
{
    private static async Task VerifyJerusalemCubeAsync(string[] args)
    {
        using var sandbox = DataSandbox.Create("jerusalem-cube");
        const Fractal3DKind kind = Fractal3DKind.JerusalemCube;
        var state = Fractal3DCatalog.CreateDefaultState(kind);
        string key = Fractal3DCatalog.LaunchKey(kind);
        var entry = FractalCatalog.Create().Single(item => item.LaunchKey == key);
        Check(entry.IsThreeDimensional && entry.IntroducedAt.HasValue && CatalogPreviewLoader.IsRendered(entry),
            "The Jerusalem cube must be a 3D catalog entry with a rendered preview.");

        EnsureWindowThemeStyles();
        var window = (Fractal3DWindow)MainWindow.GetWindowFactory(key)!();
        try
        {
            var label = (TextBlock)window.FindName("IterationsLabel");
            var input = (TextBox)window.FindName("IterationsBox");
            Check(label.Text == "Поколение", "The window must label the generation field.");
            foreach (int generation in Enumerable.Range(0, 6))
            {
                state.Iterations = generation;
                window.LoadState(state);
                Check(window.CaptureState("Поколение").Iterations == generation,
                    $"Generation {generation} must survive a WPF round trip.");
            }
            foreach (var (value, expected) in new[] { ("-1", 0), ("6", 5) })
            {
                input.Text = value;
                NumericInput.CommitAll(window);
                Check(window.CaptureState("Поколение").Iterations == expected,
                    $"Generation input {value} must be clamped to {expected}.");
            }
            var store = new Fractal3DSaveStore(kind);
            state.Iterations = 0;
            state.SaveName = "Сплошной куб";
            store.Save(state);
            Check(store.Load().Single().Iterations == 0, "Generation zero must survive a disk round trip.");
        }
        finally { window.Close(); }

        using var renderer = new Fractal3DRenderer();
        int rays = 0;
        for (int generation = 0; generation <= 5; generation++)
        {
            state = Fractal3DCatalog.CreateDefaultState(kind);
            state.Iterations = generation;
            state.CameraDistance = 3.5;
            state.CameraYaw = state.CameraPitch = 0;
            foreach (var (x, y) in new[] { (0d, 0d), (.9, .02), (.65, .02), (.81, .84), (-.95, .93) })
            {
                state.TargetX = x;
                state.TargetY = y;
                await ProbeAsync(256, 256);
            }
            state.TargetX = state.TargetY = 0;
            state.CameraYaw = 27;
            state.CameraPitch = 22;
            foreach (int x in new[] { 137, 209, 250, 291, 375 })
            foreach (int y in new[] { 153, 222, 279, 331 })
                await ProbeAsync(x + .5, y + .5);
        }

        state = Fractal3DCatalog.CreateDefaultState(kind);
        state.Iterations = 1;
        state.CameraYaw = state.CameraPitch = 0;
        state.TargetX = state.TargetY = .95;
        state.CameraDistance = .3;
        double insideExit = await renderer.ProbeDistanceAsync(state, 256, 256, 512, 512, CancellationToken.None);
        Check(Math.Abs(insideExit - 1.3) < 1e-4, $"The ray must pass through shared faces from inside: {insideExit}.");
        Check(File.Exists(AppPaths.GetShaderCacheFile("fractal3d-JerusalemCube-pixel")),
            "The pixel shader must use the shared disk cache.");

        var preview = await CatalogPreviewLoader.RenderAsync(entry, CancellationToken.None);
        Check(HasFractal3DStructure(Pixels(preview), preview.PixelWidth, preview.PixelHeight),
            "The catalog preview must render the Jerusalem cube.");

        string? output = ReadOption(args, "--out");
        if (output is not null) Directory.CreateDirectory(output);
        byte[]? previous = null;
        for (int generation = 0; generation <= 5; generation++)
        {
            state = Fractal3DCatalog.CreateDefaultState(kind);
            state.Iterations = generation;
            var bitmap = await renderer.RenderAsync(state, 440, 440, null, CancellationToken.None);
            byte[] pixels = Pixels(bitmap);
            Check(HasFractal3DStructure(pixels, 440, 440) && (previous is null || !pixels.SequenceEqual(previous)),
                $"Generation {generation} must show distinct geometry.");
            previous = pixels;
            if (output is not null) WriteLSystemPng(Path.Combine(output, $"jerusalem-{generation}.png"), bitmap);
        }
        Console.WriteLine($"PASS (jerusalem-cube): {rays} reference rays, shared faces, six generations, numeric input, saved zero, catalog preview and shared shader cache.");

        async Task ProbeAsync(double x, double y)
        {
            Vector3 position = Fractal3DCamera.Build(state).Position;
            Vector3 direction = Fractal3DCamera.PixelRay(state, x, y, 512, 512);
            double expected = JerusalemReferenceDistance(position, direction, state.Iterations);
            double actual = await renderer.ProbeDistanceAsync(state, x, y, 512, 512, CancellationToken.None);
            Check(double.IsPositiveInfinity(expected) ? double.IsNaN(actual) : Math.Abs(expected - actual) < 1e-4,
                $"Generation {state.Iterations}, target {state.TargetX}, {state.TargetY}, pixel {x},{y}: expected {expected}, GPU {actual}.");
            rays++;
        }
    }

    // Independent reference: intersect the bounding box of each of the 20 explicit copies.
    private static double JerusalemReferenceDistance(Vector3 origin, Vector3 ray, int generation)
    {
        double nearest = double.PositiveInfinity;
        double corner = Math.Sqrt(2) - 1;
        double edge = corner * corner;
        Visit(Vector3.Zero, 1, generation);
        return nearest;

        void Visit(Vector3 center, double half, int remaining)
        {
            double entry = 0;
            double exit = nearest;
            Clip(origin.X - (double)center.X, ray.X);
            Clip(origin.Y - (double)center.Y, ray.Y);
            Clip(origin.Z - (double)center.Z, ray.Z);
            if (entry >= exit) return;
            if (remaining == 0)
            {
                nearest = entry;
                return;
            }

            for (int x = -1; x <= 1; x++)
            for (int y = -1; y <= 1; y++)
            for (int z = -1; z <= 1; z++)
            {
                var offset = new Vector3(x, y, z);
                int outsideAxes = Math.Abs(x) + Math.Abs(y) + Math.Abs(z);
                if (outsideAxes < 2) continue;
                double scale = outsideAxes == 3 ? corner : edge;
                Visit(center + offset * (float)(half * (1 - scale)), half * scale, remaining - 1);
            }

            void Clip(double start, double direction)
            {
                if (Math.Abs(direction) < 1e-12)
                {
                    if (Math.Abs(start) > half) exit = -1;
                    return;
                }
                double a = (-half - start) / direction;
                double b = (half - start) / direction;
                entry = Math.Max(entry, Math.Min(a, b));
                exit = Math.Min(exit, Math.Max(a, b));
            }
        }
    }
}
