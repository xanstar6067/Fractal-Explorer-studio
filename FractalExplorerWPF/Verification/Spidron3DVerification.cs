using System.IO;
using System.Numerics;
using System.Windows;
using System.Windows.Controls;
using FractalExplorerWPF.Controls;
using FractalExplorerWPF.Core.Rendering3D;
using FractalExplorerWPF.Core.SpidronMath;
using FractalExplorerWPF.Infrastructure;
using FractalExplorerWPF.Models;
using FractalExplorerWPF.Views;

internal static partial class Program
{
    private static async Task VerifySpidron3DAsync(string[] args)
    {
        using var sandbox = DataSandbox.Create("spidron-3d");
        const Fractal3DKind kind = Fractal3DKind.Spidron3D;
        VerifySpidron3DGeometry();
        using var renderer = new Fractal3DRenderer();
        const int size = 520;
        string output = ReadOption(args, "--out") ?? Path.Combine(AppContext.BaseDirectory, "Spidron3DVerification");
        Directory.CreateDirectory(output);
        var presets = Fractal3DCatalog.GetPresets(kind);
        string[] names = ["single", "pair-separated", "neighbors", "mosaic"];
        for (int i = 0; i < presets.Count; i++)
            await Render(names[i], presets[i]);

        var single = presets[0];
        int builds = renderer.TriangleMeshBuilds;
        byte[] firstAngle = await Render("single", single);
        Check(renderer.TriangleMeshBuilds == builds + 1, "Switching layouts refreshes the GPU geometry.");
        single.CameraYaw += 45;
        byte[] nextAngle = await Render("single-rotated", single);
        Check(!firstAngle.SequenceEqual(nextAngle) && renderer.TriangleMeshBuilds == builds + 1,
            "Orbiting one block updates pixels and reuses the triangle buffers.");

        var pair = presets[1];
        byte[] separated = await Render("pair-separated", pair);
        pair.Spidron3D = pair.Spidron3D! with { GapPercent = 0 };
        byte[] joined = await Render("pair-joined", pair);
        Check(!separated.SequenceEqual(joined), "Closing the gap produces a different scene.");
        double depth = await renderer.ProbeDistanceAsync(pair, size / 2.0, size / 2.0, size, size, CancellationToken.None);
        Check(double.IsFinite(depth), "Camera navigation can probe the triangle surface.");
        Check(File.Exists(AppPaths.GetShaderCacheFile("fractal3d-ParametricSurface-pixel")),
            "The triangle shader uses the shared bytecode cache.");

        pair.SaveName = "Проверка спидрооктаэдра";
        pair.Spidron3D = pair.Spidron3D with { GapPercent = 27 };
        var saves = new Fractal3DSaveStore(kind);
        saves.Save(pair);
        var loaded = saves.Load().Single(state => state.SaveName == pair.SaveName);
        Check(loaded.Spidron3D == pair.Spidron3D && loaded.CameraYaw == pair.CameraYaw,
            "Save restores assembly and camera.");
        byte[] beforeSave = await Render("pair-saved", pair);
        byte[] afterLoad = await Render("pair-loaded", loaded);
        Check(beforeSave.SequenceEqual(afterLoad),
            "Restored settings render the same pixels.");

        EnsureWindowThemeStyles();
        var window = new Fractal3DWindow(kind);
        try
        {
            window.LoadState(loaded);
            var editor = (Spidron3DEditor)window.FindName("SpidronEditor");
            var layout = (ComboBox)editor.FindName("LayoutBox");
            var gap = (Slider)editor.FindName("GapSlider");
            var gapPanel = (FrameworkElement)editor.FindName("GapPanel");
            Check(editor.Visibility == Visibility.Visible && gap.Value == 27 &&
                ((FrameworkElement)window.FindName("ShapeExpander")).Visibility == Visibility.Collapsed,
                "The 3D window shows the assembly editor and restores the slider.");
            layout.SelectedIndex = (int)Spidron3DLayout.Single;
            double singleDistance = window.CaptureState("ui").CameraDistance;
            Check(gapPanel.Visibility == Visibility.Collapsed, "The single block hides the gap slider.");
            layout.SelectedIndex = (int)Spidron3DLayout.Neighbors;
            gap.Value = 0;
            var current = window.CaptureState("ui");
            Check(gapPanel.Visibility == Visibility.Visible && current.Spidron3D == new Spidron3DSettings(Spidron3DLayout.Neighbors, 0) &&
                current.CameraDistance > singleDistance && Math.Abs(current.CameraYaw - loaded.CameraYaw) < .001,
                "Changing the layout frames the blocks, retains orientation and captures the joined endpoint.");
        }
        finally { window.Close(); }

        VerifyCatalogData();
        Console.WriteLine($"PASS (spidron-3d): 8 matching faces, closed blocks, lattice, GPU views, probe, editor and saves. Images: {output}");

        async Task<byte[]> Render(string name, Fractal3DState state)
        {
            var frame = await renderer.RenderAsync(state, size, size, null, CancellationToken.None);
            byte[] pixels = Pixels(frame);
            Check(HasFractal3DStructure(pixels, size, size, size / 6), $"Visible GPU frame: {name}.");
            WriteLSystemPng(Path.Combine(output, name + ".png"), frame);
            return pixels;
        }
    }

    private static void VerifySpidron3DGeometry()
    {
        Vector3[] directions = Spidron3DMesh.Centers(Spidron3DLayout.Neighbors).Skip(1).ToArray();
        Check(directions.Length == 8 && directions.Distinct().Count() == 8, "Eight distinct body diagonals.");
        var allFaces = new List<SpidronFacet>();
        foreach (Vector3 direction in directions)
        {
            var face = Spidron3DMesh.Face(direction, mirrored: false).ToArray();
            var mate = Spidron3DMesh.Face(-direction, mirrored: true).ToArray();
            Check(face.Length == 66 && mate.Length == face.Length, "Five belts and six triangles closing each face.");
            for (int i = 0; i < face.Length; i++)
            {
                var (a, b, c, _, _) = face[i];
                Vector3 n = Vector3.Cross(b - a, c - a);
                Check(Vector3.Dot(n, direction) > 0, "The folded surface is a graph along the cube diagonal, with outward winding.");
                Check(Vector3.Distance(a, mate[i].A + direction) < 2e-6f &&
                    Vector3.Distance(b, mate[i].C + direction) < 2e-6f &&
                    Vector3.Distance(c, mate[i].B + direction) < 2e-6f, "Every triangle meets its opposite with matching edges.");
                Check(InUnitCube(a * direction) && InUnitCube(b * direction) && InUnitCube(c * direction),
                    "The matching interface lies within its lattice cube.");
            }
            var first = face[0];
            float[] lengths = [Vector3.Distance(first.A, first.B), Vector3.Distance(first.B, first.C),
                Vector3.Distance(first.C, first.A)];
            Array.Sort(lengths);
            Check(Math.Abs(lengths[2] - 1) < 1e-6 && lengths.Take(2).All(length => Math.Abs(length - 1 / Math.Sqrt(3)) < 1e-6),
                "The outer fold has the exact 30°–30°–120° triangle dimensions.");
            allFaces.AddRange(face);
        }

        double volume = allFaces.Sum(f => Vector3.Dot(f.A, Vector3.Cross(f.B, f.C)) / 6d);
        Check(Math.Abs(volume - 4) < 1e-5, "The closed block occupies half of each of eight unit cubes.");
        var edges = new Dictionary<(Vector3, Vector3), int>();
        foreach (var (a, b, c, _, _) in allFaces)
        {
            AddEdge(a, b);
            AddEdge(b, c);
            AddEdge(c, a);
        }
        Check(edges.All(edge => edge.Value == 1 && edges.TryGetValue((edge.Key.Item2, edge.Key.Item1), out int count) && count == 1),
            "Every edge of the single block is paired with an oppositely wound facet.");
        var closed = Spidron3DMesh.Build(new(Spidron3DLayout.Pair, 0), CancellationToken.None);
        var open = Spidron3DMesh.Build(new(Spidron3DLayout.Pair, 1), CancellationToken.None);
        Check(closed.Triangles.Length == 14 * 66 && open.Triangles.Length == 16 * 66,
            "Only the coincident internal faces are omitted when fully joined.");
        var mosaic = Spidron3DMesh.Centers(Spidron3DLayout.Mosaic);
        Check(mosaic.Length == 35 && mosaic.Distinct().Count() == 35, "The mosaic uses 35 distinct lattice points.");

        void AddEdge(Vector3 a, Vector3 b) => edges[(a, b)] = edges.GetValueOrDefault((a, b)) + 1;
        static bool InUnitCube(Vector3 p) => Vector3.Min(p, Vector3.Zero) == Vector3.Zero &&
            Vector3.Max(p, Vector3.One) == Vector3.One;
    }
}
