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
    private static async Task VerifyQuasicrystalAsync(string[] args)
    {
        using var sandbox = DataSandbox.Create("quasicrystal-3d");
        VerifyQuasicrystalGeometry();
        const Fractal3DKind kind = Fractal3DKind.Quasicrystal3D;
        const int size = 640;
        string output = ReadOption(args, "--out") ?? Path.Combine(AppContext.BaseDirectory, "QuasicrystalVerification");
        Directory.CreateDirectory(output);
        using var renderer = new Fractal3DRenderer();
        var presets = Fractal3DCatalog.GetPresets(kind);
        byte[] mosaic = await Render("mosaic", presets[0]);
        int builds = renderer.TriangleMeshBuilds;
        presets[0].CameraYaw += 55;
        byte[] orbit = await Render("orbited", presets[0]);
        Check(renderer.TriangleMeshBuilds == builds && !mosaic.SequenceEqual(orbit), "Orbiting reuses the same mosaic.");
        byte[] isolated = await Render("tile-pair", presets[1]);
        presets[1].Quasicrystal3D = presets[1].Quasicrystal3D! with { GapPercent = 0 };
        byte[] touching = await Render("tile-pair-joined", presets[1]);
        Check(!isolated.SequenceEqual(touching), "The matching tile faces can be moved together.");
        byte[] middle = await Render("section-center", presets[2]);
        var state = presets[2];
        state.Quasicrystal3D = state.Quasicrystal3D! with { SectionPercent = -42 };
        byte[] moved = await Render("section-moved", state);
        Check(!middle.SequenceEqual(moved) && renderer.TriangleMeshBuilds == builds + 4, "A new cap is built as the plane moves.");

        double depth = await renderer.ProbeDistanceAsync(state, size / 2.0, size / 2.0, size, size, CancellationToken.None);
        Check(double.IsFinite(depth), "The navigation probe can hit the sliced solid.");
        Check(File.Exists(AppPaths.GetShaderCacheFile("fractal3d-ParametricSurface-pixel")), "The triangle shader uses the shared disk cache.");

        state.SaveName = "Срез квазикристалла";
        var saves = new Fractal3DSaveStore(kind);
        saves.Save(state);
        var loaded = saves.Load().Single(s => s.SaveName == state.SaveName);
        Check(loaded.Kind == kind && loaded.Quasicrystal3D == state.Quasicrystal3D, "The save restores the section settings.");
        byte[] restored = await Render("restored", loaded);
        Check(moved.SequenceEqual(restored), "The restored section is pixel-exact.");

        EnsureWindowThemeStyles();
        var window = new Fractal3DWindow(kind);
        try
        {
            window.LoadState(loaded);
            var panel = (Quasicrystal3DEditor)window.FindName("QuasicrystalEditor");
            var axes = (ComboBox)panel.FindName("AxisBox");
            var views = (ComboBox)panel.FindName("ViewBox");
            var section = (Slider)panel.FindName("SectionSlider");
            var gap = (Slider)panel.FindName("GapSlider");
            Check(panel.Visibility == Visibility.Visible && section.Value == -42, "The WPF section panel is restored.");
            axes.SelectedIndex = (int)Quasicrystal3DAxis.X;
            section.Value = 35;
            var captured = window.CaptureState("ui section");
            Check(captured.Quasicrystal3D == new Quasicrystal3DSettings(Quasicrystal3DView.Section, 0, Quasicrystal3DAxis.X, 35)
                && Math.Abs(captured.CameraYaw - 66) < .001, "Selecting an axis frames the cut and the slider changes its position.");
            views.SelectedIndex = (int)Quasicrystal3DView.Tiles;
            gap.Value = 53;
            Check(window.CaptureState("ui pair").Quasicrystal3D is { View: Quasicrystal3DView.Tiles, GapPercent: 53 }
                && ((StackPanel)panel.FindName("SectionPanel")).Visibility == Visibility.Collapsed, "The tile view exposes the gap.");
        }
        finally { window.Close(); }

        VerifyCatalogData();
        Console.WriteLine($"PASS (quasicrystal-3d): {QuasicrystalTiling.Tiles.Count} cells, matching faces, gap, closed sections, GPU orbit, WPF and saves. Images: {output}");

        async Task<byte[]> Render(string name, Fractal3DState renderState)
        {
            var frame = await renderer.RenderAsync(renderState, size, size, null, CancellationToken.None);
            byte[] pixels = Pixels(frame);
            Check(HasFractal3DStructure(pixels, size, size, size / 6), $"Visible GPU frame: {name}.");
            WriteLSystemPng(Path.Combine(output, name + ".png"), frame);
            return pixels;
        }
    }

    private static void VerifyQuasicrystalGeometry()
    {
        var tiles = QuasicrystalTiling.Tiles;
        var faces = tiles.SelectMany(tile => Enumerable.Range(0, 6), (tile, face) => (Key: tile.Face(face), tile.Center))
            .ToLookup(item => item.Key);
        Check(tiles.Count > 200 && tiles.Any(t => t.Prolate) && tiles.Any(t => !t.Prolate), "The patch contains both golden rhombohedra.");
        Check(faces.All(f => f.Count() == 2 || f.Count() == 1 && f.Single().Center.Length() > QuasicrystalTiling.PatchRadius - 1),
            "Every interior face meets exactly one neighboring tile.");
        var pair = QuasicrystalMesh.Pair;
        Check(Enumerable.Range(0, 6).Select(pair.Prolate.Face).Intersect(Enumerable.Range(0, 6).Select(pair.Oblate.Face)).Count() == 1,
            "The two prototypes use a real shared face from the tiling.");

        var cells = tiles.Select(tile =>
        {
            Vector3 p = QuasicrystalTiling.Position(tile.Origin);
            Vector3 a = QuasicrystalTiling.Position(tile.Corner(1)) - p;
            Vector3 b = QuasicrystalTiling.Position(tile.Corner(2)) - p;
            Vector3 c = QuasicrystalTiling.Position(tile.Corner(4)) - p;
            float goldenCosine = 1 / MathF.Sqrt(5);
            Check(Math.Abs(a.Length() - 1) < 1e-5 && Math.Abs(b.Length() - 1) < 1e-5 && Math.Abs(c.Length() - 1) < 1e-5
                && Math.Abs(Math.Abs(Vector3.Dot(a, b)) - goldenCosine) < 1e-5
                && Math.Abs(Math.Abs(Vector3.Dot(a, c)) - goldenCosine) < 1e-5
                && Math.Abs(Math.Abs(Vector3.Dot(b, c)) - goldenCosine) < 1e-5, "Unit edges and golden rhombus angles.");
            float det = Vector3.Dot(a, Vector3.Cross(b, c));
            return (Origin: p, A: Vector3.Cross(b, c) / det, B: Vector3.Cross(c, a) / det, C: Vector3.Cross(a, b) / det);
        }).ToArray();

        var random = new Random(39);
        for (int i = 0; i < 200; i++)
        {
            var point = 1.5f * new Vector3(random.NextSingle() * 2 - 1, random.NextSingle() * 2 - 1, random.NextSingle() * 2 - 1);
            Check(cells.Count(cell =>
            {
                Vector3 p = point - cell.Origin;
                return Inside(Vector3.Dot(p, cell.A)) && Inside(Vector3.Dot(p, cell.B)) && Inside(Vector3.Dot(p, cell.C));
            }) == 1, "Points in the interior are covered once.");
        }

        foreach (var axis in Enum.GetValues<Quasicrystal3DAxis>())
        foreach (int percent in new[] { -100, -35, 0, 64, 100 })
        {
            var mesh = QuasicrystalMesh.Facets(new(Quasicrystal3DView.Section, 90, axis, percent), CancellationToken.None).ToArray();
            int index = (int)axis;
            float plane = QuasicrystalMesh.SectionPosition(percent);
            Check(mesh.All(f => f.A[index] <= plane + 1e-6 && f.B[index] <= plane + 1e-6 && f.C[index] <= plane + 1e-6),
                "Clipping removes all geometry beyond the plane, regardless of the stored gap.");
            var cap = mesh.Where(f => f.V == 1).ToArray();
            Check(cap.Length > 0 && cap.All(f => f.A[index] == plane && f.B[index] == plane && f.C[index] == plane
                && Vector3.Cross(f.B - f.A, f.C - f.A)[index] > 0), "All cut tiles have flat, outward-facing caps on the requested plane.");
        }

        static bool Inside(float value) => value is >= 0 and <= 1;
    }
}
