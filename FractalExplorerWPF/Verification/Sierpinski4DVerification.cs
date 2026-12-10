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
    private static async Task VerifySierpinski4DAsync(string[] args)
    {
        const Fractal3DKind kind = Fractal3DKind.Sierpinski4D;
        string output = ReadOption(args, "--out") ?? Path.Combine(AppContext.BaseDirectory, "Sierpinski4DVerification");
        Directory.CreateDirectory(output);
        AppPaths.OverrideDataRoot(Path.Combine(output, "Data"));
        VerifyCatalogData();

        var state = Fractal3DCatalog.CreateDefaultState(kind);
        Polytope4DSettings settings = state.Polytope4D;
        Polytope4DSettings unrotated = settings with { Perspective = false, XW = 0, YW = 0, ZW = 0 };
        Vector4[] simplex = Polytope4DBody.Get(Polytope4DKind.Simplex).Vertices;
        int copies = 1;
        for (int depth = 0; depth <= Polytope4DSettings.MaxRecursionDepth; depth++, copies *= 5)
        {
            var geometry = Polytope4DGeometry.Build(unrotated with { RecursionDepth = depth }, CancellationToken.None);
            Check(geometry.Primitives.Length == 4 * 10 * copies, $"Depth {depth} has ten edges per leaf simplex.");
            Check(geometry.Nodes.Length == 2 * (2 * 10 * copies - 1), $"Depth {depth} indexes all edges.");
            Check(geometry.SectionVertices.Length == 0, "Recursive wireframe has no section geometry.");
            if (depth != 1) continue;

            var vertices = simplex.Select(vertex => new Vector3(vertex.X, vertex.Y, vertex.Z)).ToArray();
            var edges = Polytope4DBody.Get(Polytope4DKind.Simplex).Edges;
            for (int copy = 0; copy < 5; copy++)
            for (int edge = 0; edge < edges.Length; edge++)
            {
                var (a, b) = edges[edge];
                int index = 4 * (10 * copy + edge);
                Vector4 start = geometry.Primitives[index], end = geometry.Primitives[index + 1];
                Check(Vector3.Distance(new(start.X, start.Y, start.Z), (vertices[copy] + vertices[a]) * .5f) < 1e-6f &&
                      Vector3.Distance(new(end.X, end.Y, end.Z), (vertices[copy] + vertices[b]) * .5f) < 1e-6f,
                    "Each child is a half-scale copy anchored at a different 4D vertex.");
                float expectedW = (2 * simplex[copy].W + simplex[a].W + simplex[b].W + 4) / 8;
                Check(Math.Abs(geometry.Primitives[index + 2].W - expectedW) < 1e-6f, "Edge color encodes its mean W.");
            }
        }

        var mode = Fractal3DCatalog.Mode(kind);
        foreach (int? depth in new int?[] { null, -1, Polytope4DSettings.MaxRecursionDepth + 1 })
        {
            var invalid = state.Clone();
            invalid.Polytope4D = settings with { RecursionDepth = depth };
            bool rejected = false;
            try { mode.Validate(invalid); }
            catch (ArgumentException) { rejected = true; }
            Check(rejected, "Mode validation rejects missing and invalid recursion depths.");
        }

        using var renderer = new Fractal3DRenderer();
        const int size = 320;
        int presetNumber = 0;
        foreach (var preset in Fractal3DCatalog.GetPresets(kind))
        {
            var bitmap = await renderer.RenderAsync(preset, size, size, null, CancellationToken.None);
            Check(HasFractal3DStructure(Pixels(bitmap), size, size), $"Visible preset: {preset.SaveName}.");
            WriteLSystemPng(Path.Combine(output, $"preset-{++presetNumber}.png"), bitmap);
        }
        var first = await renderer.RenderAsync(state, size, size, null, CancellationToken.None);
        int builds = renderer.Polytope4DBuilds;
        var camera = state.Clone();
        camera.CameraYaw += 20;
        await renderer.RenderAsync(camera, 96, 96, null, CancellationToken.None);
        Check(renderer.Polytope4DBuilds == builds, "Orbiting the 3D camera reuses the 4D projection.");
        state.Polytope4D = settings with { XW = 70 };
        var rotated = await renderer.RenderAsync(state, size, size, null, CancellationToken.None);
        Check(renderer.Polytope4DBuilds == builds + 1 && !Pixels(first).SequenceEqual(Pixels(rotated)),
            "Rotating through W recomputes the projected geometry and changes the rendered image.");
        Check(File.Exists(AppPaths.GetShaderCacheFile("fractal3d-Polytope4D-pixel")), "Mode uses the shared polytope shader cache.");

        var store = new Fractal3DSaveStore(kind);
        state.SaveName = "Проверка Серпинского 4D";
        state.Polytope4D = settings with { RecursionDepth = 4, EyeDistance = 2.1357913579, XW = 33.1357913579 };
        var detailed = await renderer.RenderAsync(state, 192, 192, null, CancellationToken.None);
        Check(HasFractal3DStructure(Pixels(detailed), 192, 192), "Maximum recursion depth remains visible.");
        var savedSlot = store.Save(state);
        var loadedSlot = store.LoadSlots().Slots.Single(slot => slot.FilePath == savedSlot.FilePath);
        Check(loadedSlot.State.Polytope4D == state.Polytope4D,
            "Save roundtrip preserves recursion and exact projection settings.");

        EnsureWindowThemeStyles();
        var window = new Fractal3DWindow(kind);
        try
        {
            window.LoadState(state);
            var editor = (Polytope4DEditor)window.FindName("Polytope4DEditor");
            Check(window.CaptureState("ui").Polytope4D == state.Polytope4D, "Saved settings reach the shared 4D editor.");
            Check(editor.Visibility == Visibility.Visible &&
                  ((FrameworkElement)editor.FindName("ViewBox")).Visibility == Visibility.Collapsed &&
                  ((ComboBox)editor.FindName("AnimationBox")).Items.Count == 6, "Only projection and rotation controls are available.");
            var depthBox = (TextBox)editor.FindName("DepthBox");
            depthBox.Text = "999";
            NumericInput.CommitAll(window);
            Check(editor.Capture().RecursionDepth == 4, "Depth clamps to its supported maximum.");
            depthBox.Text = "2";
            Check(window.CaptureState("ui").Polytope4D.RecursionDepth == 2, "Depth changes the scene through the common window.");
            depthBox.Text = "не число";
            NumericInput.CommitAll(window);
            var current = editor.Capture();
            Check(current.RecursionDepth == 2, "Invalid depth restores the last valid value.");

            var play = (Button)editor.FindName("PlayButton");
            play.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            editor.OnFrameDisplayed(current, null);
            editor.AdvanceAnimation(.1);
            var advanced = editor.Capture();
            Check(advanced.XW > current.XW && !editor.IsCurrentFrame(current), "4D rotation advances and rejects obsolete frames.");
            play.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(!editor.IsPlaying && editor.Capture() == current, "Pause keeps the displayed projection.");
        }
        finally { window.Close(); }

        Console.WriteLine($"PASS (sierpinski4d): recursion, W colors, GPU views, shader cache, saves, numeric input and animation. Images: {output}");
    }
}
