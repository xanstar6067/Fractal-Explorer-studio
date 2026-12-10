using System.IO;
using System.Numerics;
using System.Reflection;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using FractalExplorerWPF.Controls;
using FractalExplorerWPF.Core.Rendering;
using FractalExplorerWPF.Core.SpidronMath;
using FractalExplorerWPF.Infrastructure;
using FractalExplorerWPF.Models;
using FractalExplorerWPF.Views;

internal static partial class Program
{
    private static async Task VerifySpidronAsync(string[] args)
    {
        using var sandbox = DataSandbox.Create("spidron");
        const MathematicalLaboratoryKind kind = MathematicalLaboratoryKind.Spidron;
        const int size = 640;
        string output = ReadOption(args, "--out") ?? Path.Combine(AppContext.BaseDirectory, "SpidronVerification");
        Directory.CreateDirectory(output);
        VerifySpidronGeometry();

        var state = MathematicalLaboratoryCatalog.CreateDefaultState(kind);
        byte[] flat = await Frame("flat", 0);
        byte[] intermediate = await Frame("half-folded", 50);
        byte[] folded = await Frame("relief", 100);
        Check(!flat.SequenceEqual(intermediate) && !intermediate.SequenceEqual(folded),
            "The same camera renders three distinct stages of the fold.");
        await Frame("start", 76);
        state.Mode = 1;
        state.TertiaryValue = 0;
        await Frame("nest-top", 0);
        state.TertiaryValue = 53;
        await Frame("nest-relief", 100);
        state.Filled = false;
        await Frame("nest-creases", 100);
        state.Filled = true;

        state.Parameter = 37.125;
        state.Rotation = -43.75;
        state.Zoom = 1.22;
        state.SaveName = "Проверка спидронов";
        var store = new MathematicalLaboratorySaveStore(kind);
        var slot = store.Save(state);
        var loaded = store.LoadSlots().Slots.Single(entry => entry.FilePath == slot.FilePath).State;
        Check(loaded.Mode == 1 && loaded.Parameter == state.Parameter && loaded.TertiaryValue == state.TertiaryValue &&
            loaded.Rotation == state.Rotation && loaded.Zoom == state.Zoom, "Save restores the fold and the viewing position.");
        BitmapSource original = await MathematicalLaboratoryRenderer.RenderBitmapAsync(state, 280, 180, CancellationToken.None);
        BitmapSource restored = await MathematicalLaboratoryRenderer.RenderBitmapAsync(loaded, 280, 180, CancellationToken.None);
        Check(Pixels(original).SequenceEqual(Pixels(restored)), "The restored configuration produces the same frame.");

        EnsureWindowThemeStyles();
        var window = new MathematicalLaboratoryWindow(kind);
        try
        {
            window.LoadState(loaded);
            var slider = (Slider)window.FindName("SpidronFoldSlider");
            var foldBox = (TextBox)window.FindName("ParameterBox");
            var ringsBox = (TextBox)window.FindName("SecondaryBox");
            var play = (CheckBox)window.FindName("AnimateCheck");
            Check(slider.Value == state.Parameter && !ringsBox.IsEnabled, "Loaded fold reaches the slider and single-nest controls.");
            ringsBox.Text = "—";
            Check(window.CaptureState("ui").Parameter == state.Parameter, "An inactive ring count cannot block a single nest.");
            play.IsChecked = true;
            slider.Value = 18.5;
            Check(play.IsChecked == false && window.CaptureState("ui").Parameter == 18.5,
                "Scrubbing pauses playback and updates the rendered state.");
            foldBox.Text = "170";
            NumericInput.CommitAll(window);
            Check(slider.Value == 100 && window.CaptureState("ui").Parameter == 100, "Numeric fold clamps and syncs to the slider.");
            foldBox.Text = "0";
            Check(slider.Value == 0 && window.CaptureState("ui").Parameter == 0, "The flat endpoint is reachable through the field.");

            var tick = typeof(MathematicalLaboratoryWindow).GetMethod("AnimationTimer_OnTick",
                BindingFlags.Instance | BindingFlags.NonPublic)!;
            var image = (Image)window.FindName("CanvasImage");
            slider.Value = 99.5;
            play.IsChecked = true;
            tick.Invoke(window, [null, EventArgs.Empty]);
            Check(slider.Value == 100 && play.IsChecked == true, "Playback reaches the relief endpoint.");
            await WaitForFrame(null);
            var endpoint = image.Source;
            tick.Invoke(window, [null, EventArgs.Empty]);
            Check(slider.Value == 99 && window.CaptureState("ui").Phase < 0, "Playback reverses instead of jumping to flat.");
            await WaitForFrame(endpoint);

            async Task WaitForFrame(System.Windows.Media.ImageSource? previous)
            {
                for (int attempt = 0; attempt < 100 && ReferenceEquals(image.Source, previous); attempt++)
                    await Task.Delay(20);
                Check(image.Source is not null && !ReferenceEquals(image.Source, previous),
                    "A playback tick publishes a new frame through the laboratory window.");
            }
        }
        finally { window.Close(); }

        VerifyCatalogData();
        Console.WriteLine($"PASS (spidron): rigid facets, matching tile edges, fold stages, controls and saved frames. Images: {output}");

        async Task<byte[]> Frame(string name, double fold)
        {
            state.Parameter = fold;
            var bitmap = await MathematicalLaboratoryRenderer.RenderBitmapAsync(state, size, size, CancellationToken.None);
            byte[] pixels = Pixels(bitmap);
            int visible = 0;
            for (int i = 0; i < pixels.Length; i += 4)
                if (pixels[i] != state.BackgroundColor.B || pixels[i + 1] != state.BackgroundColor.G ||
                    pixels[i + 2] != state.BackgroundColor.R) visible++;
            Check(visible > size * size / 100, $"Visible spidron frame: {name}.");
            WriteLSystemPng(Path.Combine(output, name + ".png"), bitmap);
            return pixels;
        }
    }

    private static void VerifySpidronGeometry()
    {
        const int belts = 8;
        SpidronFacet[] flat = SpidronGeometry.BuildNest(belts, 0);
        Check(flat.Length == belts * 12 && flat.All(facet => facet.A.Z == 0 && facet.B.Z == 0 && facet.C.Z == 0),
            "The unfolded nest has twelve flat triangles per belt.");
        Check(Math.Abs(Vector3.Distance(flat[0].A, flat[0].B) - 1) < 1e-6 &&
              Math.Abs(Vector3.Distance(flat[0].A, flat[0].C) - 1 / Math.Sqrt(3)) < 1e-6,
            "The outer triangles have the expected unit and 1/√3 edge lengths.");
        const float tolerance = 2e-6f;
        for (int step = 0; step <= 20; step++)
        {
            double fold = step / 20d;
            SpidronFacet[] facets = SpidronGeometry.BuildNest(belts, fold);
            for (int i = 0; i < facets.Length; i++)
            {
                var (a, b, c, arm, equilateral) = facets[i];
                var reference = flat[i];
                Check(Math.Abs(Vector3.Distance(a, b) - Vector3.Distance(reference.A, reference.B)) < tolerance &&
                      Math.Abs(Vector3.Distance(b, c) - Vector3.Distance(reference.B, reference.C)) < tolerance &&
                      Math.Abs(Vector3.Distance(c, a) - Vector3.Distance(reference.C, reference.A)) < tolerance &&
                      arm == reference.Arm && equilateral == reference.Equilateral,
                    $"Every panel retains its dimensions and color at fold {fold:P0}.");
            }
            if (step > 0) Check(facets[0].A.Z > 0 && facets[0].B.Z < 0, "Outer edges tilt out of the plane.");

            var vertices = facets.Take(12).Where(facet => !facet.Equilateral).Select(facet => facet.A).ToArray();
            Vector3[] centers = SpidronGeometry.Centers(1, fold).ToArray();
            Check(centers.Length == 7 && SpidronGeometry.Centers(3, fold).Count() == 37, "Hexagonal mosaic counts are exact.");
            foreach (Vector3 neighbor in centers.Where(center => center != Vector3.Zero))
            {
                int common = vertices.Count(vertex => vertices.Any(other => Vector3.Distance(vertex, other + neighbor) < tolerance));
                Check(common == 2, $"Every neighbor shares the two spatial endpoints of its seam at fold {fold:P0}.");
            }
        }
    }
}
