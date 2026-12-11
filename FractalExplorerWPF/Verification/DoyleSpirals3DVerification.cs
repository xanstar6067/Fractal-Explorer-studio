using System.Diagnostics;
using System.IO;
using System.Numerics;
using System.Windows;
using System.Windows.Controls;
using FractalExplorerWPF.Core.DoyleMath;
using FractalExplorerWPF.Core.Rendering3D;
using FractalExplorerWPF.Infrastructure;
using FractalExplorerWPF.Models;
using FractalExplorerWPF.Views;

internal static partial class Program
{
    private static async Task VerifyDoyleSpirals3DAsync(string[] args)
    {
        using var sandbox = DataSandbox.Create("doyle-3d");
        VerifySphericalDoyleContacts();
        const Fractal3DKind kind = Fractal3DKind.DoyleSpirals3D;
        const int size = 640;
        string output = ReadOption(args, "--out") ?? Path.Combine(AppContext.BaseDirectory, "DoyleSpirals3DVerification");
        Directory.CreateDirectory(output);
        using var renderer = new Fractal3DRenderer();
        var presets = Fractal3DCatalog.GetPresets(kind);
        byte[] plain = await Render("shell", presets[0]);
        var state = presets[1];
        byte[] selected = await Render("six-neighbors", state);
        var packing = new DoyleSpherePacking(state.DoyleSpirals3D!);
        var index = state.DoyleSpirals3D!.Selected!.Value;
        var reference = packing.Spheres.Single(sphere => sphere.Index == index);
        var pose = Fractal3DCamera.Pose(state);
        var (x, y) = Fractal3DCamera.Project(pose, state.FieldOfView, reference.Center, size, size);
        var ray = Fractal3DCamera.PixelRay(state, x, y, size, size);
        Check(packing.Pick(pose.Position, ray) == index, "The selected sphere is visible on the front of the shell.");
        double depth = await renderer.ProbeDistanceAsync(state, x, y, size, size, CancellationToken.None);
        Check(Math.Abs(depth - (Vector3.Distance(pose.Position, reference.Center) - reference.Radius)) < 1e-4,
            "The GPU uses the same analytic sphere as mouse picking.");
        int offset = ((int)y * size + (int)x) * 4;
        Check(selected[offset + 2] > selected[offset] + 45 && !plain.SequenceEqual(selected),
            "The visible selection overrides the material with gold.");

        int visibleNeighbors = 0;
        foreach (var neighbor in packing.Spheres.Where(sphere => packing.Neighbors.Contains(sphere.Index)))
        {
            var (nx, ny) = Fractal3DCamera.Project(pose, state.FieldOfView, neighbor.Center, size, size);
            if (nx < 0 || nx >= size || ny < 0 || ny >= size ||
                packing.Pick(pose.Position, Fractal3DCamera.PixelRay(state, nx, ny, size, size)) != neighbor.Index) continue;
            int pixel = ((int)ny * size + (int)nx) * 4;
            Check(selected[pixel] > selected[pixel + 2] + 25, "The visible contact neighbors are rendered cyan.");
            visibleNeighbors++;
        }
        Check(visibleNeighbors == 6, "The selection preset reveals all six neighbors.");

        state.CameraYaw -= 29;
        state.CameraPitch += 16;
        state.CameraRoll = 7;
        byte[] rotated = await Render("orbited", state);
        Check(!selected.SequenceEqual(rotated), "Orbiting reveals a different side of the same packing.");
        byte[] denser = await Render("frequent-arms", presets[2]);
        Check(!plain.SequenceEqual(denser), "The arm counts change the actual packing.");
        Check(File.Exists(AppPaths.GetShaderCacheFile("fractal3d-DoyleSpirals3D-pixel")), "The analytic sphere shader uses the disk cache.");

        state.SaveName = "Выбранный шар";
        var saves = new Fractal3DSaveStore(kind);
        saves.Save(state);
        var loaded = saves.Load().Single(item => item.SaveName == state.SaveName);
        Check(loaded.DoyleSpirals3D == state.DoyleSpirals3D && loaded.CameraRoll == 7, "Saved counts, selection and camera round-trip.");
        byte[] restored = await Render("restored", loaded);
        Check(rotated.SequenceEqual(restored), "The restored view renders identically.");

        EnsureWindowThemeStyles();
        var window = new Fractal3DWindow(kind)
        {
            Width = 1000, Height = 750, ShowInTaskbar = false, ShowActivated = false, Opacity = 0
        };
        try
        {
            window.LoadState(loaded);
            window.Show();
            var canvas = (FrameworkElement)window.FindName("SavePreviewLayer");
            var image = (Image)window.FindName("CanvasImage");
            var timer = Stopwatch.StartNew();
            while (image.Source is null && timer.Elapsed.TotalSeconds < 15) await Task.Delay(20);
            Check(image.Source is not null, "WPF displays its first frame.");
            Check(window.CaptureState("initial").DoyleSpirals3D?.Selected == index, "The panel restores the saved selection.");
            Check(window.PickSurfaceSphere(new Point(1, 1)) && window.CaptureState("cleared").DoyleSpirals3D?.Selected is null,
                "Clicking the background clears the selection.");
            var center = new Point(canvas.ActualWidth / 2, canvas.ActualHeight / 2);
            var expected = new DoyleSpherePacking(loaded.DoyleSpirals3D!).Pick(Fractal3DCamera.Position(loaded),
                Fractal3DCamera.Pose(loaded).Forward);
            Check(expected is not null && window.PickSurfaceSphere(center)
                && window.CaptureState("picked").DoyleSpirals3D?.Selected == expected,
                "The click selects the front sphere after orbiting and rolling.");

            var editor = (FrameworkElement)window.FindName("Doyle3DEditor");
            ((ComboBox)editor.FindName("DoyleQBox")).SelectedItem = 4;
            Check(window.CaptureState("changed").DoyleSpirals3D == new DoyleSpirals3DSettings(4, 2),
                "Changing Q clamps P and clears the old selection.");
            Check(!window.PickSurfaceSphere(center), "The old frame cannot act on the changed arm counts.");
            ((ComboBox)editor.FindName("DoylePBox")).SelectedItem = 1;
            Check(window.CaptureState("changed again").DoyleSpirals3D == new DoyleSpirals3DSettings(4, 1),
                "The second family changes independently within its range.");
        }
        finally { window.Close(); }

        VerifyCatalogData();
        Console.WriteLine($"PASS (doyle-3d): inversion, six contacts, nearest visible sphere, GPU probe, WPF and saves. Images: {output}");

        async Task<byte[]> Render(string name, Fractal3DState renderState)
        {
            var frame = await renderer.RenderAsync(renderState, size, size, null, CancellationToken.None);
            byte[] pixels = Pixels(frame);
            Check(HasFractal3DStructure(pixels, size, size, size / 6), $"Visible GPU frame: {name}.");
            WriteLSystemPng(Path.Combine(output, name + ".png"), frame);
            return pixels;
        }
    }

    private static void VerifySphericalDoyleContacts()
    {
        for (int q = DoylePacking.MinQ; q <= DoylePacking.MaxQ; q++)
        for (int p = 1; p <= q / 2; p++)
        {
            var basePacking = new DoyleSpherePacking(new(q, p));
            var poleEdge = basePacking.Spheres.MinBy(sphere => sphere.Radius).Index;
            foreach (var index in new DoyleCircleIndex[] { new(0, 0), new(-p, q - 1), poleEdge })
            {
                var packing = new DoyleSpherePacking(new(q, p, index));
                var selected = packing.Spheres.Single(sphere => sphere.Index == index);
                var nearby = packing.Spheres.Where(sphere => sphere.Index != index).ToArray();
                Check(packing.Neighbors.Count == 6, "The lifted corona contains six distinct spheres.");
                foreach (var sphere in nearby)
                {
                    double gap = double.Hypot(double.Hypot(selected.X - sphere.X, selected.Y - sphere.Y), selected.Z - sphere.Z)
                        - selected.Radius - sphere.Radius;
                    Check(packing.Neighbors.Contains(sphere.Index) == (Math.Abs(gap) < 1e-10)
                        && gap >= -1e-10, "Inversion preserves exactly the six contacts, without overlaps.");
                }
                Check(packing.Neighbors.All(index => nearby.Any(sphere => sphere.Index == index)),
                    "Even at the ends of the finite patch, all six neighbors are included when selected.");
                Check(Math.Abs(selected.X * selected.X + selected.Y * selected.Y + selected.Z * selected.Z
                    - selected.Radius * selected.Radius - 1) < 1e-11, "The spheres meet the unit shell orthogonally.");
            }
        }
    }
}
