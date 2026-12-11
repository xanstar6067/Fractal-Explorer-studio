using System.Diagnostics;
using System.IO;
using System.Numerics;
using System.Windows;
using System.Windows.Controls;
using FractalExplorerWPF.Core.CoxeterMath;
using FractalExplorerWPF.Core.Rendering3D;
using FractalExplorerWPF.Infrastructure;
using FractalExplorerWPF.Models;
using FractalExplorerWPF.Views;

internal static partial class Program
{
    private static async Task VerifyCoxeterAsync(string[] args)
    {
        using var sandbox = DataSandbox.Create("coxeter");
        VerifyCoxeterContacts();
        const Fractal3DKind kind = Fractal3DKind.CoxeterSpiral;
        const int size = 640;
        string output = ReadOption(args, "--out") ?? Path.Combine(AppContext.BaseDirectory, "CoxeterVerification");
        Directory.CreateDirectory(output);
        using var renderer = new Fractal3DRenderer();
        var presets = Fractal3DCatalog.GetPresets(kind);
        byte[] overview = await Render("chain", presets[0]);
        var state = presets[1];
        int selected = state.CoxeterSelectedSphere!.Value;
        byte[] highlighted = await Render("eight-neighbors", state);
        var pose = Fractal3DCamera.Pose(state);
        var reference = CoxeterSphereChain.Sphere(selected);
        var (x, y) = Fractal3DCamera.Project(pose, state.FieldOfView, reference.Center, size, size);
        double depth = await renderer.ProbeDistanceAsync(state, x, y, size, size, CancellationToken.None);
        Check(Math.Abs(depth - (Vector3.Distance(pose.Position, reference.Center) - reference.Radius)) < 1e-4,
            "The GPU probe reaches the selected sphere's analytic surface.");
        int offset = ((int)y * size + (int)x) * 4;
        Check(highlighted[offset + 2] > highlighted[offset] + 45, "Selected sphere is gold.");

        var spheres = CoxeterSphereChain.Spheres(selected).ToArray();
        foreach (var neighbor in spheres.Where(sphere => CoxeterSphereChain.Touches(sphere.Index, selected)))
        {
            var (nx, ny) = Fractal3DCamera.Project(pose, state.FieldOfView, neighbor.Center, size, size);
            var (rx, _) = Fractal3DCamera.Project(pose, state.FieldOfView,
                neighbor.Center + pose.Right * (float)neighbor.Radius, size, size);
            double radius = Math.Abs(rx - nx);
            bool visible = false;
            for (int sample = 0; sample < 80 && !visible; sample++)
            {
                double angle = sample * 2.399963;
                double step = radius * .96 * Math.Sqrt(sample / 80.0);
                int px = (int)(nx + Math.Cos(angle) * step), py = (int)(ny + Math.Sin(angle) * step);
                if (px < 0 || px >= size || py < 0 || py >= size) continue;
                var ray = Fractal3DCamera.PixelRay(state, px + .5, py + .5, size, size);
                int front = spheres.MinBy(s => SphereSurface.HitDistance(pose.Position, ray, s.Center, (float)s.Radius)).Index;
                int pixel = (py * size + px) * 4;
                visible = front == neighbor.Index && highlighted[pixel] > highlighted[pixel + 2] + 25;
            }
            Check(visible, $"Contact neighbor {neighbor.Index} is visibly cyan.");
        }

        var mode = Fractal3DCatalog.Mode(kind);
        var atEnd = state.Clone();
        atEnd.CoxeterSelectedSphere = CoxeterSphereChain.HalfLength;
        var leaves = mode.BuildSphereSurface(atEnd);
        Check(leaves.Count(sphere => sphere.Selection == 1) == 8
            && leaves.Count(sphere => sphere.Selection == 2) == 1,
            "An end-of-frame selection adds the remaining touching spheres.");
        atEnd.CoxeterSelectedSphere = int.MaxValue;
        mode.Validate(atEnd);
        Check(atEnd.CoxeterSelectedSphere is null, "Invalid selection is cleared before use.");

        state.CameraYaw += 20;
        state.CameraPitch += 10;
        state.CameraRoll = 7;
        byte[] rotated = await Render("orbited", state);
        Check(!highlighted.SequenceEqual(rotated), "Orbiting reveals a different side of the chain.");
        Check(File.Exists(AppPaths.GetShaderCacheFile("fractal3d-DoyleSpirals3D-pixel")),
            "Coxeter uses the shared analytic sphere shader cache.");
        var doyle = Fractal3DCatalog.GetPresets(Fractal3DKind.DoyleSpirals3D)[0];
        byte[] otherPacking = await Render("doyle-shader-reuse", doyle);
        Check(!overview.SequenceEqual(otherPacking), "Sharing the sphere shader keeps the two geometries distinct.");

        state.SaveName = "Цепочка с выделением";
        var saves = new Fractal3DSaveStore(kind);
        saves.Save(state);
        var loaded = saves.Load().Single(item => item.SaveName == state.SaveName);
        Check(loaded.CoxeterSelectedSphere == selected && loaded.CameraRoll == 7, "Selection and camera round-trip.");
        byte[] restored = await Render("restored", loaded);
        Check(rotated.SequenceEqual(restored), "The restored view renders identically.");

        EnsureWindowThemeStyles();
        var window = new Fractal3DWindow(kind)
        {
            Width = 1050, Height = 750, ShowInTaskbar = false, ShowActivated = false, Opacity = 0
        };
        try
        {
            window.LoadState(loaded);
            window.Show();
            var layer = (FrameworkElement)window.FindName("SavePreviewLayer");
            var image = (Image)window.FindName("CanvasImage");
            var timer = Stopwatch.StartNew();
            while (image.Source is null && timer.Elapsed.TotalSeconds < 15) await Task.Delay(20);
            Check(image.Source is not null, "WPF displays its first frame.");
            Check(window.CaptureState("initial").CoxeterSelectedSphere == selected, "WPF restores the saved selection.");
            Check(window.PickSurfaceSphere(new Point(1, 1)) && window.CaptureState("cleared").CoxeterSelectedSphere is null,
                "Clicking the background clears the selection.");
            var shownPose = Fractal3DCamera.Pose(loaded);
            var (screenX, screenY) = Fractal3DCamera.Project(shownPose, loaded.FieldOfView,
                reference.Center, (int)layer.ActualWidth, (int)layer.ActualHeight);
            Check(window.PickSurfaceSphere(new Point(screenX, screenY))
                && window.CaptureState("picked").CoxeterSelectedSphere == selected,
                "The displayed rotated camera can pick the visible sphere again.");
        }
        finally { window.Close(); }

        VerifyCatalogData();
        Console.WriteLine($"PASS (coxeter): exact contacts, eight visible neighbors, GPU probe, orbit, WPF picking and saves. Images: {output}");

        async Task<byte[]> Render(string name, Fractal3DState renderState)
        {
            var frame = await renderer.RenderAsync(renderState, size, size, null, CancellationToken.None);
            byte[] pixels = Pixels(frame);
            Check(HasFractal3DStructure(pixels, size, size, size / 6), $"Visible GPU frame: {name}.");
            WriteLSystemPng(Path.Combine(output, name + ".png"), frame);
            return pixels;
        }
    }

    private static void VerifyCoxeterContacts()
    {
        const int extent = 32;
        var raw = Enumerable.Range(-extent, 2 * extent + 1).Select(CoxeterSphereChain.GeometricSphere).ToArray();
        var inverted = raw.Select(sphere => CoxeterSphereChain.Sphere(sphere.Index)).ToArray();
        Check(raw[extent + 1].Radius is > 1.88 and < 1.89 && raw[extent + 1].Y < 0 && raw[extent].Y > 0,
            "Canonical radii grow geometrically while the axial coordinate alternates.");
        Check(inverted.All(sphere => double.IsFinite(sphere.Radius) && sphere.Radius > 0),
            "The inversion keeps all spheres exterior and finite.");
        for (int first = 0; first < raw.Length; first++)
        for (int second = first + 1; second < raw.Length; second++)
        {
            bool contact = second - first <= 4;
            double rawGap = Gap(raw[first], raw[second]) / raw[second].Radius;
            double invertedGap = Gap(inverted[first], inverted[second])
                / Math.Max(inverted[first].Radius, inverted[second].Radius);
            Check(contact ? Math.Abs(rawGap) < 1e-12 && Math.Abs(invertedGap) < 1e-6
                : rawGap > 0 && invertedGap > 0, "Exactly four spheres on either side touch, with no overlaps.");
        }

        static double Gap(CoxeterSphere a, CoxeterSphere b) =>
            double.Hypot(double.Hypot(a.X - b.X, a.Y - b.Y), a.Z - b.Z) - a.Radius - b.Radius;
    }
}
