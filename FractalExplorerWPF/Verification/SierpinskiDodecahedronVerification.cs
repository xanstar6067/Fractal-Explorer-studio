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
    private static async Task VerifySierpinskiDodecahedronAsync(string[] args)
    {
        const Fractal3DKind kind = Fractal3DKind.SierpinskiDodecahedron;
        const int size = 480;
        string output = ReadOption(args, "--out") ?? Path.Combine(AppContext.BaseDirectory, "SierpinskiDodecahedronVerification");
        Directory.CreateDirectory(output);
        AppPaths.OverrideDataRoot(Path.Combine(output, "Data"));

        using var renderer = new Fractal3DRenderer();
        int presetNumber = 0;
        foreach (var preset in Fractal3DCatalog.GetPresets(kind))
        {
            var bitmap = await renderer.RenderAsync(preset, size, size, null, CancellationToken.None);
            Check(HasFractal3DStructure(Pixels(bitmap), size, size), $"Visible preset: {preset.SaveName}.");
            WriteLSystemPng(Path.Combine(output, $"preset-{++presetNumber}.png"), bitmap);
        }

        var state = Fractal3DCatalog.CreateDefaultState(kind);
        Check(state.ColoringMode == Fractal3DColoringMode.Material, "Default preview uses the surface material.");
        await VerifyDodecahedronRaysAsync(renderer, state.Clone(), size);
        var closeup = Fractal3DCatalog.GetPresets(kind)[2];
        closeup.Iterations = 6;
        double reduction = 2 / (5 + Math.Sqrt(5));
        closeup.TargetX = closeup.TargetY = closeup.TargetZ = 1 - Math.Pow(reduction, 3);
        closeup.CameraDistance = .12;
        var detail = await renderer.RenderAsync(closeup, size, size, null, CancellationToken.None);
        Check(HasFractal3DStructure(Pixels(detail), size, size), "Generation 6 remains visible when zoomed in.");
        WriteLSystemPng(Path.Combine(output, "generation-6.png"), detail);

        const string shaderKey = "fractal3d-SierpinskiDodecahedron-pixel";
        Check(Fractal3DRenderer.AllShaderEntries().Count(entry => entry.Key == shaderKey) == 1 &&
              File.Exists(AppPaths.GetShaderCacheFile(shaderKey)), "The mode uses the shared shader cache and rebuild registry.");

        state.Iterations = 0;
        var store = new Fractal3DSaveStore(kind);
        var savedSlot = store.Save(state);
        var loaded = store.LoadSlots().Slots.Single(slot => slot.FilePath == savedSlot.FilePath).State;
        Check(loaded.Kind == kind && loaded.Iterations == 0, "Generation 0 roundtrips through a mode-specific save.");

        EnsureWindowThemeStyles();
        var window = new Fractal3DWindow(kind);
        try
        {
            window.LoadState(loaded);
            var generationBox = (TextBox)window.FindName("IterationsBox");
            Check(window.CaptureState("ui").Iterations == 0 && generationBox.Visibility == Visibility.Visible,
                "The common generation control loads zero.");
            generationBox.Text = "999";
            NumericInput.CommitAll(window);
            Check(window.CaptureState("ui").Iterations == 6, "Generation is clamped by numeric input.");
            generationBox.Text = "не число";
            NumericInput.CommitAll(window);
            Check(generationBox.Text == "6", "Invalid input restores the last valid generation.");
        }
        finally { window.Close(); }

        VerifyCatalogData();
        Console.WriteLine($"PASS (sierpinski-dodecahedron): recursive geometry, GPU views, shader cache, saves and numeric input. Images: {output}");
    }

    private static async Task VerifyDodecahedronRaysAsync(Fractal3DRenderer renderer, Fractal3DState state, int size)
    {
        // Enumerate all copies at low depths and clip rays against their twelve planes.
        // This reference does not use the GPU's nearest-vertex folds or sphere tracing.
        float phi = (1 + MathF.Sqrt(5)) / 2;
        float invPhi = 1 / phi;
        float reduction = 1 / (2 + phi);
        var vertices = new List<Vector3>(20);
        var normals = new List<Vector3>(12);
        foreach (int a in new[] { -1, 1 })
        foreach (int b in new[] { -1, 1 })
        {
            vertices.AddRange([new(a, b, 1), new(a, b, -1), new(0, a * invPhi, b * phi),
                new(b * phi, 0, a * invPhi), new(a * invPhi, b * phi, 0)]);
            normals.AddRange([new(0, a * phi, b), new(a * phi, b, 0), new(b, 0, a * phi)]);
        }

        state.Detail = .05;
        state.MaxSteps = 360;
        Vector3 origin = Fractal3DCamera.Position(state);
        float normalLength = normals[0].Length();
        Vector3[] centers = [Vector3.Zero];
        float scale = 1;
        for (int generation = 0; generation <= 2; generation++)
        {
            state.Iterations = generation;
            int hitCount = 0, missCount = 0;
            for (int y = 1; y < 12; y++)
            for (int x = 1; x < 12; x++)
            {
                double pixelX = size * x / 12.0, pixelY = size * y / 12.0;
                Vector3 ray = Fractal3DCamera.PixelRay(state, pixelX, pixelY, size, size);
                float inner = RayEntry(ray, -.006f);
                float outer = RayEntry(ray, .006f);
                if (!float.IsFinite(inner) && float.IsFinite(outer)) continue;
                float expected = RayEntry(ray, 0);
                // Skip grazing foreground leaves that sit in front of a stable hit.
                if (float.IsFinite(inner) && expected - outer > .015f) continue;

                double actual = await renderer.ProbeDistanceAsync(state, pixelX, pixelY, size, size, CancellationToken.None);
                if (float.IsFinite(inner))
                {
                    Check(Math.Abs(actual - expected) < .02,
                        $"Generation {generation} ray ({x}, {y}) hits at {actual:G5}, expected {expected:G5}.");
                    hitCount++;
                }
                else
                {
                    Check(double.IsNaN(actual), $"Generation {generation} ray ({x}, {y}) should pass through empty space.");
                    missCount++;
                }
            }
            Check(hitCount > 10 && missCount > 10, $"Generation {generation} checks both surfaces and empty space.");
            if (generation == 2) break;
            centers = centers.SelectMany(center => vertices.Select(vertex => center + scale * (1 - reduction) * vertex)).ToArray();
            scale *= reduction;
        }

        state.Iterations = 0;
        state.CameraYaw = state.CameraPitch = 0;
        state.CameraDistance = .1;
        double exitDistance = await renderer.ProbeDistanceAsync(state, size / 2.0, size / 2.0, size, size, CancellationToken.None);
        Check(Math.Abs(exitDistance - (phi + .1)) < .005, "A camera inside the solid reaches the far surface.");

        float RayEntry(Vector3 ray, float padding)
        {
            float support = scale * (1 + phi) + padding * normalLength;
            float nearest = float.PositiveInfinity;
            foreach (Vector3 center in centers)
            {
                float enter = 0, exit = nearest;
                Vector3 localOrigin = origin - center;
                foreach (Vector3 normal in normals)
                {
                    float remaining = support - Vector3.Dot(normal, localOrigin);
                    float slope = Vector3.Dot(normal, ray);
                    if (slope < -1e-6f) enter = Math.Max(enter, remaining / slope);
                    else if (slope > 1e-6f) exit = Math.Min(exit, remaining / slope);
                    else if (remaining < 0) exit = float.NegativeInfinity;
                    if (enter > exit) break;
                }
                if (enter <= exit) nearest = enter;
            }
            return nearest;
        }
    }
}
