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
    private static async Task VerifyMiuraAsync(string[] args)
    {
        using var sandbox = DataSandbox.Create("miura-origami");
        VerifyMiuraGeometry();
        const Fractal3DKind kind = Fractal3DKind.MiuraOrigami;
        const int size = 640;
        string output = ReadOption(args, "--out") ?? Path.Combine(AppContext.BaseDirectory, "MiuraVerification");
        Directory.CreateDirectory(output);
        using var renderer = new Fractal3DRenderer();
        var presets = Fractal3DCatalog.GetPresets(kind);
        var state = presets[0];
        byte[] folded = await Render("folded", state);
        int builds = renderer.TriangleMeshBuilds;
        state.CameraYaw += 39;
        state.CameraPitch -= 9;
        byte[] orbited = await Render("orbited", state);
        Check(!folded.SequenceEqual(orbited) && renderer.TriangleMeshBuilds == builds, "Orbiting reuses the folded sheet.");
        state.MiuraFoldPercent = 0;
        byte[] flatSameCamera = await Render("flat-same-camera", state);
        state.MiuraFoldPercent = 100;
        byte[] compactSameCamera = await Render("compact-same-camera", state);
        Check(!flatSameCamera.SequenceEqual(compactSameCamera) && renderer.TriangleMeshBuilds == builds + 2,
            "The same camera sees distinct slider endpoints and each new angle rebuilds the sheet.");
        await Render("flat", presets[1]);
        await Render("compact", presets[2]);
        double depth = await renderer.ProbeDistanceAsync(presets[1], size / 2.0, size / 2.0, size, size, CancellationToken.None);
        Check(Math.Abs(depth - presets[1].CameraDistance) < .02, "The camera probe ray hits the plane through the origin.");
        Check(File.Exists(AppPaths.GetShaderCacheFile("fractal3d-ParametricSurface-pixel")), "The sheet uses the cached triangle shader.");

        state.SaveName = "Промежуточный сгиб";
        state.MiuraFoldPercent = 48;
        var saves = new Fractal3DSaveStore(kind);
        saves.Save(state);
        var loaded = saves.Load().Single(s => s.SaveName == state.SaveName);
        Check(loaded.Kind == kind && loaded.MiuraFoldPercent == 48 && loaded.CameraYaw == state.CameraYaw,
            "The isolated save category restores the fold and camera.");
        byte[] saved = await Render("intermediate", state);
        byte[] restored = await Render("restored", loaded);
        Check(saved.SequenceEqual(restored), "The restored view renders the same pixels.");

        EnsureWindowThemeStyles();
        var window = new Fractal3DWindow(kind);
        try
        {
            window.LoadState(loaded);
            var panel = (MiuraEditor)window.FindName("MiuraEditor");
            var slider = (Slider)panel.FindName("FoldSlider");
            var value = (TextBlock)panel.FindName("FoldValue");
            Check(panel.Visibility == Visibility.Visible && slider.Value == 48 && value.Text == "48%",
                "The fold control restores the saved progress.");
            slider.Value = 0;
            Check(window.CaptureState("flat").MiuraFoldPercent == 0 && value.Text == "0%", "The slider can fully open the sheet.");
            slider.Value = 100;
            var captured = window.CaptureState("folded");
            Check(captured.MiuraFoldPercent == 100 && value.Text == "100%"
                && Math.Abs(captured.CameraYaw - loaded.CameraYaw) < .001
                && Math.Abs(captured.CameraPitch - loaded.CameraPitch) < .001, "Folding preserves the user's camera.");
        }
        finally { window.Close(); }

        VerifyCatalogData();
        Console.WriteLine($"PASS (miura-origami): 80 rigid panels, 101 fold positions, crease directions, GPU orbit, WPF and saves. Images: {output}");

        async Task<byte[]> Render(string name, Fractal3DState renderState)
        {
            var frame = await renderer.RenderAsync(renderState, size, size, null, CancellationToken.None);
            byte[] pixels = Pixels(frame);
            Check(HasFractal3DStructure(pixels, size, size, size / 6), $"Visible GPU frame: {name}.");
            WriteLSystemPng(Path.Combine(output, name + ".png"), frame);
            return pixels;
        }
    }

    private static void VerifyMiuraGeometry()
    {
        var flat = MiuraMesh.Vertices(0);
        var folded = MiuraMesh.Vertices(100);
        Check(flat.Cast<Vector3>().All(v => v.Y == 0), "All vertices start on a single plane.");
        Check(folded[1, 0].Y > .30f && folded[0, 0].Y < -.30f
            && folded[0, MiuraMesh.Rows].Z < .2 * flat[0, MiuraMesh.Rows].Z, "The sheet folds into alternating peaks and valleys.");
        var flatPanels = Panels(flat).ToArray();
        float priorRowSpacing = float.PositiveInfinity;
        for (int percent = 0; percent <= 100; percent++)
        {
            var vertices = MiuraMesh.Vertices(percent);
            float rowSpacing = vertices[0, 1].Z - vertices[0, 0].Z;
            Check(rowSpacing > 0 && rowSpacing < priorRowSpacing, "Adjacent rows approach without crossing.");
            priorRowSpacing = rowSpacing;
            var panels = Panels(vertices).ToArray();
            for (int i = 0; i < panels.Length; i++)
            {
                var (a, b, c, d) = panels[i];
                var (fa, fb, fc, fd) = flatPanels[i];
                Check(d.X > a.X && c.X > b.X && Vector3.Cross(b - a, d - a).Y > 0,
                    "Each parallel row runs in increasing X and all panels remain on the same side of the sheet.");
                Check(Near(a, b, fa, fb) && Near(a, c, fa, fc) && Near(a, d, fa, fd)
                    && Near(b, c, fb, fc) && Near(b, d, fb, fd) && Near(c, d, fc, fd),
                    "All edges and both diagonals retain their lengths through the fold.");
            }
        }

        var half = MiuraMesh.Vertices(50);
        for (int j = 0; j < MiuraMesh.Rows; j++)
        for (int i = 0; i < MiuraMesh.Columns; i++)
        {
            Vector3 normal = Normal(i, j);
            if (i > 0)
                VerifyMark(Vector3.Dot(Vector3.Cross(Normal(i - 1, j), normal), half[i, j + 1] - half[i, j]),
                    MiuraMesh.AlongColumn(i));
            if (j > 0)
                VerifyMark(Vector3.Dot(Vector3.Cross(normal, Normal(i, j - 1)), half[i + 1, j] - half[i, j]),
                    MiuraMesh.AlongRow(i, j));
        }
        Check(MiuraMesh.Facets(50).Count() == MiuraMesh.Columns * MiuraMesh.Rows * 10, "All paper panels and crease markings render.");

        Vector3 Normal(int i, int j) => Vector3.Cross(half[i, j + 1] - half[i, j], half[i + 1, j] - half[i, j]);

        static bool Near(Vector3 a, Vector3 b, Vector3 c, Vector3 d) =>
            Math.Abs(Vector3.Distance(a, b) - Vector3.Distance(c, d)) < 1e-6;

        static void VerifyMark(float sign, MiuraMesh.Mark mark) =>
            Check(Math.Abs(sign) > .0001 && mark == (sign < 0 ? MiuraMesh.Mark.Mountain : MiuraMesh.Mark.Valley),
                "Mountain and valley ink agrees with the signed dihedral angle.");

        static IEnumerable<(Vector3 A, Vector3 B, Vector3 C, Vector3 D)> Panels(Vector3[,] p)
        {
            for (int j = 0; j < MiuraMesh.Rows; j++)
            for (int i = 0; i < MiuraMesh.Columns; i++)
                yield return (p[i, j], p[i, j + 1], p[i + 1, j + 1], p[i + 1, j]);
        }
    }
}
