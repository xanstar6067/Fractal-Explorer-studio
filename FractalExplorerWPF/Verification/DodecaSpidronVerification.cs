using System.IO;
using System.Numerics;
using System.Windows;
using System.Windows.Controls;
using FractalExplorerWPF.Core.Rendering3D;
using FractalExplorerWPF.Infrastructure;
using FractalExplorerWPF.Models;
using FractalExplorerWPF.Views;

internal static partial class Program
{
    private static async Task VerifyDodecaSpidronAsync(string[] args)
    {
        using var sandbox = DataSandbox.Create("dodeca-spidron");
        const Fractal3DKind kind = Fractal3DKind.DodecaSpidron;
        VerifyDodecaSpidronGeometry(1);
        VerifyDodecaSpidronGeometry(8);

        using var renderer = new Fractal3DRenderer();
        const int size = 640;
        string output = ReadOption(args, "--out") ?? Path.Combine(AppContext.BaseDirectory, "DodecaSpidronVerification");
        Directory.CreateDirectory(output);
        var presets = Fractal3DCatalog.GetPresets(kind);
        var state = presets[0];
        byte[] initial = await Render("shell", state);
        int builds = renderer.TriangleMeshBuilds;
        state.CameraYaw += 54;
        state.CameraPitch -= 37;
        byte[] rotated = await Render("orbited", state);
        Check(!initial.SequenceEqual(rotated) && renderer.TriangleMeshBuilds == builds,
            "Orbiting reveals different folds and reuses the triangle buffers.");

        byte[] contrast = await Render("contrast", presets[1]);
        Check(!initial.SequenceEqual(contrast) && renderer.TriangleMeshBuilds == builds, "Facet coloring keeps the geometry.");
        await Render("close-up", presets[2]);
        Check(renderer.TriangleMeshBuilds == builds + 1, "The eighth belt refreshes the geometry.");
        double depth = await renderer.ProbeDistanceAsync(presets[2], size / 2.0, size / 2.0, size, size, CancellationToken.None);
        Check(double.IsFinite(depth), "Camera navigation can probe the shell.");
        Check(File.Exists(AppPaths.GetShaderCacheFile("fractal3d-ParametricSurface-pixel")),
            "The shell uses the shared cached triangle shader.");

        state.SaveName = "Проверка спидронной оболочки";
        state.Iterations = 3;
        var saves = new Fractal3DSaveStore(kind);
        saves.Save(state);
        var loaded = saves.Load().Single(s => s.SaveName == state.SaveName);
        Check(loaded.Kind == kind && loaded.Iterations == 3 && loaded.CameraYaw == state.CameraYaw,
            "The shell uses its own save category and restores the belt count and camera.");
        byte[] saved = await Render("saved", state);
        byte[] restored = await Render("restored", loaded);
        Check(saved.SequenceEqual(restored), "The restored view renders the same pixels.");

        EnsureWindowThemeStyles();
        var window = new Fractal3DWindow(kind);
        try
        {
            window.LoadState(loaded);
            var input = (TextBox)window.FindName("IterationsBox");
            var label = (TextBlock)window.FindName("IterationsLabel");
            Check(input.Visibility == Visibility.Visible && input.Text == "3" && label.Text == "Число поясов",
                "The shell uses the shared numeric input with the belt label.");
            input.Text = "999";
            Check(window.CaptureState("ui").Iterations == 8, "The input clamps to the upper geometric limit.");
        }
        finally { window.Close(); }

        VerifyCatalogData();
        Console.WriteLine($"PASS (dodeca-spidron): 12 regular skew decagons, closed seams, similar rings, GPU orbit and close-up, numeric input and saves. Images: {output}");

        async Task<byte[]> Render(string name, Fractal3DState renderState)
        {
            var frame = await renderer.RenderAsync(renderState, size, size, null, CancellationToken.None);
            byte[] pixels = Pixels(frame);
            Check(HasFractal3DStructure(pixels, size, size, size / 6), $"Visible GPU frame: {name}.");
            WriteLSystemPng(Path.Combine(output, name + ".png"), frame);
            return pixels;
        }
    }

    private static void VerifyDodecaSpidronGeometry(int belts)
    {
        var facets = DodecaSpidronMesh.Facets(belts).ToArray();
        int trianglesPerFace = 20 * belts + 10;
        Check(facets.Length == 12 * trianglesPerFace, "Twelve faces, two triangles per corner and belt, and a center cap.");
        var edges = new Dictionary<(Vector3 A, Vector3 B), int>();
        foreach (var (a, b, c, _, _) in facets)
        {
            Check(Vector3.Dot(a, Vector3.Cross(b - a, c - a)) > 0,
                "Each triangle faces outward and has positive projected area from the center.");
            AddEdge(a, b);
            AddEdge(b, c);
            AddEdge(c, a);
        }
        Check(edges.All(edge => edge.Value == 1 && edges.GetValueOrDefault((edge.Key.B, edge.Key.A)) == 1),
            "All seams share exactly the same vertices and are oppositely wound.");
        int vertexCount = edges.Keys.Select(edge => edge.A).Distinct().Count();
        Check(vertexCount - edges.Count / 2 + facets.Length == 2, "The closed mesh has the topology of a sphere.");

        foreach (var face in facets.Chunk(trianglesPerFace))
        {
            Vector3[] ring = face.Take(20).Where((_, i) => i % 2 == 0).Select(facet => facet.A).ToArray();
            float edgeLength = Vector3.Distance(ring[0], ring[1]);
            float chord = Vector3.Distance(ring[0], ring[2]);
            for (int k = 0; k < ring.Length; k++)
            {
                Check(Math.Abs(Vector3.Distance(ring[k], ring[(k + 1) % 10]) - edgeLength) < 1e-6 &&
                    Math.Abs(Vector3.Distance(ring[k], ring[(k + 2) % 10]) - chord) < 1e-6,
                    "The outer decagon has equal sides and corner angles.");
                if (belts > 1)
                    Check(Math.Abs(Vector3.Distance(face[2 * k + 20].A, face[2 * k + 20].B) / edgeLength - .58) < 1e-6,
                        "Each inner belt is a scaled and rotated copy.");
            }
        }

        void AddEdge(Vector3 a, Vector3 b) => edges[(a, b)] = edges.GetValueOrDefault((a, b)) + 1;
    }
}
