using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using FractalExplorerWPF.Controls;
using FractalExplorerWPF.Core.Rendering3D;
using FractalExplorerWPF.Infrastructure;
using FractalExplorerWPF.Models;
using FractalExplorerWPF.Views;

internal static partial class Program
{
    private static async Task VerifyLbm3DAsync(string? output)
    {
        using var sandbox = DataSandbox.Create("lbm3d");
        VerifyCatalogData();
        const Fractal3DKind kind = Fractal3DKind.Lbm3D;
        var tile = FractalCatalog.Create().Single(t => t.LaunchKey == Fractal3DCatalog.LaunchKey(kind));
        Check(tile.IsThreeDimensional && CatalogPreviewLoader.UsesGpu(tile), "LBM GPU catalog");
        var preview = await CatalogPreviewLoader.RenderAsync(tile, default);
        Check(preview.IsFrozen && preview.PixelWidth == CatalogPreviewLoader.RenderedPixelSize, "D3Q19 catalog preview");
        if (output != null) Directory.CreateDirectory(output);
        using var renderer = new Fractal3DRenderer();
        var settings = new Lbm3DSettings { Size = 32, Viscosity = .012, Speed = .09 };
        using var gpu = new Lbm3DGpuSimulation(renderer.DeviceHost, settings);
        Console.WriteLine(gpu.DeviceName);
        var initial = gpu.ReadCurrent();
        gpu.Advance(1, default);
        CheckLbmStep(initial, gpu.ReadCurrent(), settings);
        gpu.Advance(63, default);
        var current = gpu.ReadCurrent();
        var shown = gpu.Publish();
        var checkpoint = gpu.ReadCheckpoint(shown);
        Check(current.Populations.SequenceEqual(checkpoint.Populations), "Slot must contain full D3Q19 data");
        double mean = checkpoint.Populations.ToArray().Sum(x => (double)x) / Math.Pow(settings.Size, 3);
        Check(Math.Abs(mean - 1) < .00002, $"Periodic mass drift {mean}");
        Check(gpu.Advance(8, new CancellationToken(true)) == 0, "Cancellation");
        gpu.Advance(7, default);
        var stale = gpu.Publish(shown);
        gpu.Publish(shown);
        Check(checkpoint.Populations.SequenceEqual(gpu.ReadCheckpoint(shown).Populations), "Displayed slot was overwritten");
        try { gpu.ReadCheckpoint(stale); throw new Exception("Stale volume accepted"); }
        catch (InvalidOperationException) { }

        var state = Fractal3DCatalog.CreateDefaultState(kind);
        state.SaveName = "D3Q19";
        state.Lbm = settings with { Field = checkpoint };
        var store = new Fractal3DSaveStore(kind);
        store.Save(state);
        var loaded = store.Load().Single();
        Check(loaded.Lbm.Field?.Step == 64 && checkpoint.Populations.SequenceEqual(loaded.Lbm.Field.Populations), "Disk checkpoint");
        using (var restored = new Lbm3DGpuSimulation(renderer.DeviceHost, loaded.Lbm))
        {
            restored.Advance(7, default);
            Check(restored.ReadCurrent().Populations.SequenceEqual(gpu.ReadCurrent().Populations), "Exact D3Q19 continuation");
        }
        try { JsonSerializer.Deserialize<Lbm3DField>("""{"Size":32,"Step":2,"Data":"AAAA"}"""); throw new Exception("Malformed field accepted"); }
        catch (JsonException) { }
        var live = state.Clone();
        live.Lbm = settings with { Live = shown };
        async Task<byte[]> Frame(Fractal3DState s, string? name)
        {
            int side = output == null ? 192 : 448;
            var image = await renderer.RenderAsync(s, side, side, null, default);
            if (output != null && name != null)
            {
                var png = new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(image));
                using var file = File.Create(Path.Combine(output, $"lbm3d-{name}.png"));
                png.Save(file);
            }
            var pixels = new byte[side * side * 4];
            image.CopyPixels(pixels, 4 * side, 0);
            Check(pixels.Distinct().Count() > 45, $"No visible flow in {name}");
            return pixels;
        }
        var displayed = await Frame(live, null);
        Check(Enumerable.SequenceEqual(displayed, await Frame(loaded, null)), "Live and saved frames differ");
        foreach (var view in Enum.GetValues<Lbm3DView>())
        {
            live.Lbm = live.Lbm with { CutAxis = 3, CutPosition = .16, PlaneOnly = true, View = view };
            Check(!Enumerable.SequenceEqual(displayed, await Frame(live, "slice-" + view)), "Missing cut plane");
        }

        foreach (int side in new[] { 32, 64, 96 })
        {
            gpu.Reset(settings with { Size = side, Scene = Lbm3DScene.Uniform });
            float reference = gpu.ReadCurrent().Populations[0];
            gpu.Advance(4, default);
            var uniform = gpu.ReadCurrent();
            Check(Math.Abs(uniform.Populations[0] - reference) < 1e-6 &&
                Math.Abs(uniform.Populations[^1] - (1 - 1.5 * settings.Speed * settings.Speed) / 36) < 1e-6, "Uniform flow drift");
        }
        gpu.Reset(settings with { Scene = Lbm3DScene.Sphere });
        initial = gpu.ReadCurrent();
        gpu.Advance(1, default);
        CheckLbmStep(initial, gpu.ReadCurrent(), gpu.Settings);
        foreach (var preset in Fractal3DCatalog.GetPresets(kind))
        {
            Console.WriteLine(preset.SaveName);
            var scene = preset.Clone();
            gpu.Reset(scene.Lbm);
            await Task.Run(() => gpu.Advance(scene.Lbm.WarmupSteps, default));
            var frame = gpu.Publish();
            Check(gpu.ReadCheckpoint(frame).Step == scene.Lbm.WarmupSteps, "Preset steps");
            scene.Lbm = scene.Lbm with { Live = frame };
            await Frame(scene, preset.Lbm.Scene + "-" + preset.Lbm.View);
        }
        Check(Lbm3DGpuSimulation.CacheEntries.All(e => File.Exists(AppPaths.GetShaderCacheFile(e.Key))) &&
              File.Exists(AppPaths.GetShaderCacheFile("lbm3d-pixel")), "D3Q19 shader cache");
        await CheckLbmWindowAsync(loaded);
        Console.WriteLine("PASS (lbm3d): D3Q19, bounce-back, mass, grids, presets, cuts, GPU slots, saves, continuation and WPF.");
    }

    // Independent double precision reference. Check all populations including the reflected links.
    private static void CheckLbmStep(Lbm3DField before, Lbm3DField after, Lbm3DSettings s)
    {
        (int X, int Y, int Z)[] c = [(0,0,0),(1,0,0),(-1,0,0),(0,1,0),(0,-1,0),(0,0,1),(0,0,-1),
            (1,1,0),(-1,-1,0),(1,-1,0),(-1,1,0),(1,0,1),(-1,0,-1),(1,0,-1),(-1,0,1),
            (0,1,1),(0,-1,-1),(0,1,-1),(0,-1,1)];
        int n = s.Size, cells = n*n*n;
        int Index(int x, int y, int z) => ((z+n)%n*n + (y+n)%n)*n + (x+n)%n;
        bool Wall(int x, int y, int z) => s.Scene == Lbm3DScene.Sphere &&
            Math.Pow((x+.5)/n-.32,2) + Math.Pow((y+.5)/n-.5,2) + Math.Pow((z+.5)/n-.5,2) < .145*.145;
        var f = new double[19];
        double error = 0;
        for (int z = 0; z < n; z++) for (int y = 0; y < n; y++) for (int x = 0; x < n; x++)
        {
            if (Wall(x,y,z) || (s.Scene == Lbm3DScene.Sphere && Math.Min(x,n-1-x) < .1*n)) continue;
            int i = Index(x,y,z);
            double rho = 0, u = 0, v = 0, w = 0;
            for (int q = 0; q < 19; q++)
            {
                var (a,b,d) = c[q];
                int address = Wall(x-a,y-b,z-d) ? Array.IndexOf(c,(-a,-b,-d))*cells+i : q*cells+Index(x-a,y-b,z-d);
                f[q] = before.Populations[address];
                rho += f[q]; u += a*f[q]; v += b*f[q]; w += d*f[q];
            }
            u /= rho; v /= rho; w /= rho;
            for (int q = 0; q < 19; q++)
            {
                var (a,b,d) = c[q];
                double projection = a*u+b*v+d*w;
                double eq = rho/(q == 0 ? 3 : q < 7 ? 18 : 36) *
                    (1 + 3*projection + 4.5*projection*projection - 1.5*(u*u+v*v+w*w));
                double next = f[q] + (eq - f[q])/(.5+3*s.Viscosity);
                error = Math.Max(error, Math.Abs(after.Populations[q*cells+i]-next));
            }
        }
        Console.WriteLine($"{s.Scene} max error {error:G4}");
        Check(error < 6e-7, "D3Q19 disagrees with reference");
    }

    private static async Task CheckLbmWindowAsync(Fractal3DState state)
    {
        EnsureWindowThemeStyles();
        var window = new Fractal3DWindow(Fractal3DKind.Lbm3D);
        try
        {
            var root = (FrameworkElement)window.Content;
            root.Measure(new Size(1080,760)); root.Arrange(new Rect(0,0,1080,760)); root.UpdateLayout();
            var editor = SimulationEditor<Lbm3DEditor>(window);
            var simulation = editor.Simulation;
            async Task Display()
            {
                for (int i = 0; i < 3000 && simulation.Busy; i++) await Task.Delay(10);
                var render = typeof(Fractal3DWindow).GetMethod("RenderFrameAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
                await (Task)render.Invoke(window, [Enum.Parse(render.GetParameters()[0].ParameterType,"Full")])!;
                Check(!simulation.Preparing && !simulation.Running, "First frame on pause");
            }
            await Display();
            window.LoadState(state);
            await Display();
            ((Slider)editor.FindName("LevelSlider")).Value = .24;
            var saved = window.CaptureState("slice").Lbm;
            Check(saved.Level == .24 && saved.Field!.Populations.SequenceEqual(state.Lbm.Field!.Populations), "Changing view reset LBM");
            simulation.StepOnce();
            await Display();
            Check(simulation.Shown!.Step == saved.Field!.Step + saved.StepsPerFrame, "Step button");
        }
        finally { window.Close(); }
    }
}
