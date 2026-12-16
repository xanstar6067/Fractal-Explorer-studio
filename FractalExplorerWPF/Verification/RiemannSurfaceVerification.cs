using System.IO;
using System.Numerics;
using System.Windows;
using System.Windows.Controls;
using FractalExplorerWPF.Controls;
using FractalExplorerWPF.Core.Rendering3D;
using FractalExplorerWPF.Infrastructure;
using FractalExplorerWPF.Models;
using FractalExplorerWPF.Views;

internal static partial class Program
{
    private static async Task VerifyRiemannSurfaceAsync(string[] args)
    {
        using var sandbox = DataSandbox.Create("riemann-surface");
        const Fractal3DKind kind = Fractal3DKind.RiemannSurface;
        VerifyRiemannGeometry();
        VerifyCatalogData();
        var tile = FractalCatalog.Create().Single(item => item.LaunchKey == Fractal3DCatalog.LaunchKey(kind));
        Check(tile.CategoryPath.Last() == "Комплексный анализ" && CatalogPreviewLoader.UsesGpu(tile),
            "The Riemann surface has a GPU preview in complex analysis.");
        var presets = Fractal3DCatalog.GetPresets(kind);
        string? output = ReadOption(args, "--out");
        if (output != null) Directory.CreateDirectory(output);
        int size = output == null ? 192 : 512;
        using var renderer = new Fractal3DRenderer();
        for (int i = 0; i < presets.Count; i++) await Render($"riemann-{i}", presets[i]);

        var state = Fractal3DCatalog.CreateDefaultState(kind);
        byte[] all = await Render("default", state);
        int builds = renderer.TriangleMeshBuilds;
        state.RiemannSurface = new(ShowGrid: true);
        byte[] grid = await Render("grid", state);
        state.ColoringMode = Fractal3DColoringMode.CrossTrap;
        byte[] cross = await Render("cross", state);
        Check(!all.SequenceEqual(grid) && !grid.SequenceEqual(cross) && renderer.TriangleMeshBuilds == builds,
            "The grid and the second coloring source change pixels without rebuilding the mesh.");
        state.CameraYaw += 25;
        await Render("orbit", state);
        Check(renderer.TriangleMeshBuilds == builds, "Orbiting preserves the geometry.");
        state.RiemannSurface = new(Sheet: 2, ProjectionDegrees: 63, HeightPercent: 92, ShowGrid: true);
        state.SaveName = "Отдельный лист";
        byte[] isolated = await Render("isolated", state);
        Check(renderer.TriangleMeshBuilds == builds + 1, "The selected sheet gets its own mesh.");
        Check(File.Exists(AppPaths.GetShaderCacheFile("fractal3d-ParametricSurface-pixel")), "Shared triangle shader cache.");
        var store = new Fractal3DSaveStore(kind);
        store.Save(state);
        var loaded = store.Load().Single(x => x.SaveName == state.SaveName);
        byte[] restored = await Render("restored", loaded);
        Check(loaded.RiemannSurface == state.RiemannSurface && isolated.SequenceEqual(restored),
            "The saved projection, sheet and camera reproduce the same pixels.");

        EnsureWindowThemeStyles();
        var window = new Fractal3DWindow(kind);
        try
        {
            var panel = (RiemannSurfaceEditor)window.FindName("RiemannEditor");
            Check(panel.Visibility == Visibility.Visible, "The Riemann panel is visible.");
            foreach (var preset in presets.Append(loaded))
            {
                window.LoadState(preset);
                var captured = window.CaptureState("ui");
                Check(captured.RiemannSurface == preset.RiemannSurface && captured.ParametricSurface == null,
                    "The editor restores each preset and the isolated branch.");
            }
            var sheets = (ComboBox)panel.FindName("SheetBox");
            var count = (ComboBox)panel.FindName("CountBox");
            var angle = (Slider)panel.FindName("AngleSlider");
            var function = (ComboBox)panel.FindName("FunctionBox");
            count.SelectedItem = 8;
            sheets.SelectedIndex = 8;
            var values = (TextBlock)panel.FindName("BranchValues");
            Check(panel.Capture() is { Sheet: 8, Sheets: 8 } && values.Text.Split(Environment.NewLine).Last().StartsWith('→'),
                "The eighth sheet and its value can be selected.");
            function.SelectedIndex = (int)RiemannFunction.TwoBranchRoot;
            Check(panel.Capture() is { Sheets: 2, Sheet: 0 } && sheets.Items.Count == 3, "The two-sheet family resets the selection.");
            function.SelectedIndex = (int)RiemannFunction.Logarithm;
            Check(angle.Minimum > 0 && angle.Value == 90, "The logarithm defaults to its unwrapped argument.");
            function.SelectedIndex = (int)RiemannFunction.Arcsine;
            angle.Value = 40;
            Check(window.CaptureState("view").RiemannSurface is { Function: RiemannFunction.Arcsine, ProjectionDegrees: 40 },
                "Function and angle edits reach the window state.");
        }
        finally { window.Close(); }
        Console.WriteLine($"PASS (riemann-surface): four functions, sheet transitions, {presets.Count} GPU presets, grid, WPF and saves.");

        async Task<byte[]> Render(string name, Fractal3DState view)
        {
            var bitmap = await renderer.RenderAsync(view, size, size, null, CancellationToken.None);
            if (output != null) WriteLSystemPng(Path.Combine(output, name + ".png"), bitmap);
            byte[] pixels = Pixels(bitmap);
            Check(HasFractal3DStructure(pixels, size, size, size / 6), $"Visible GPU frame: {name}.");
            return pixels;
        }
    }

    private static void VerifyRiemannGeometry()
    {
        foreach (var function in Enum.GetValues<RiemannFunction>())
        foreach (int count in new[] { 1, 3, 8 })
        {
            var s = new RiemannSurfaceSettings(function, count).Normalize();
            var values = Enumerable.Range(1, s.Sheets).Select(sheet => RiemannSurfaceMesh.ValueAtHalf(s, sheet)).ToArray();
            for (int i = 0; i < values.Length; i++)
            {
                Complex w = values[i];
                Complex z = function switch
                {
                    RiemannFunction.Root => Complex.Pow(w, s.Sheets),
                    RiemannFunction.Logarithm => Complex.Exp(w),
                    RiemannFunction.TwoBranchRoot => Complex.Sqrt(w * w + 1),
                    _ => Complex.Sin(w)
                };
                Check((z - .5).Magnitude < 1e-12 && values.Take(i).All(other => (w - other).Magnitude > 1e-6),
                    "The reference values are distinct solutions over z = 1/2.");
            }
            for (int i = 0; i <= 8 * s.Sheets; i++)
            for (int j = 0; j <= 4; j++)
            {
                var (z, w) = RiemannSurfaceMesh.Evaluate(s, i / 8.0, j / 4.0);
                Complex error = function switch
                {
                    RiemannFunction.Root => Complex.Pow(w, s.Sheets) - z,
                    RiemannFunction.Logarithm => Complex.Exp(w) - z,
                    RiemannFunction.TwoBranchRoot => w * w - z * z + 1,
                    _ => Complex.Sin(w) - z
                };
                Check(error.Magnitude < 1e-12, $"Equation for {function}.");
            }
            for (int i = 1; i < s.Sheets; i++)
            {
                var left = RiemannSurfaceMesh.Evaluate(s, i - 1e-9, .7);
                var right = RiemannSurfaceMesh.Evaluate(s, i + 1e-9, .7);
                Check((left.Z - right.Z).Magnitude + (left.W - right.W).Magnitude < 1e-7, "Connected sheet edges.");
            }
            var start = RiemannSurfaceMesh.Evaluate(s, 0, .75);
            var end = RiemannSurfaceMesh.Evaluate(s, s.Sheets, .75);
            if (function is RiemannFunction.Root or RiemannFunction.TwoBranchRoot)
                Check((start.Z - end.Z).Magnitude + (start.W - end.W).Magnitude < 1e-12, "Algebraic sheets close.");
            if (function == RiemannFunction.Logarithm)
                Check(Math.Abs(end.W.Imaginary - start.W.Imaginary - Math.Tau * s.Sheets) < 1e-12, "Logarithm stays unwrapped.");
        }

        var full = RiemannSurfaceMesh.Build(new(), CancellationToken.None);
        var single = RiemannSurfaceMesh.Build(new(Sheet: 2), CancellationToken.None);
        Check(single.Triangles.Length * 3 == full.Triangles.Length && single.SkippedSamples == 0, "One of three sheets.");
        foreach (Vector4 triangle in single.Triangles)
        for (int index = 0; index < 3; index++)
        {
            int id = 2 * (int)triangle[index];
            var vertex = single.Vertices[id];
            Check(vertex == full.Vertices[id] && vertex.W is >= 1f/3 and <= 2f/3,
                "Isolating a branch preserves scale, position and UVs.");
        }
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        try { RiemannSurfaceMesh.Build(new(), cancelled.Token); }
        catch (OperationCanceledException) { return; }
        throw new InvalidOperationException("The mesh did not honor cancellation.");
    }
}
