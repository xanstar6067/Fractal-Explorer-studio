using System.Windows;
using System.IO;
using System.Windows.Media.Imaging;
using FractalExplorerWPF;
using FractalExplorerWPF.Views;
using FractalExplorerWPF.Core.Rendering;
using FractalExplorerWPF.Models;
using FractalExplorerWPF.Infrastructure;

internal static partial class Program
{
    private static async Task VerifyLbmAsync(string? output)
    {
        using var sandbox = DataSandbox.Create("lbm");
        VerifyCatalogData();
        var tile = FractalCatalog.Create().Single(i => i.LaunchKey == "Lbm");
        Check(CatalogPreviewLoader.IsRendered(tile) && !CatalogPreviewLoader.UsesGpu(tile), "LBM preview queue");
        var preview = await CatalogPreviewLoader.RenderAsync(tile, default);
        Check(preview.IsFrozen && preview.PixelWidth == CatalogPreviewLoader.RenderedPixelSize, "LBM tile");
        var flow = new LbmSimulation(LbmScene.Empty, .08f);
        flow.Advance(100, .08f, .02f);
        for (int i = 0; i < LbmSimulation.Count; i++)
        {
            var (rho, u, v, _) = flow.Read(i);
            Check(Math.Abs(rho - 1) < .0001 && Math.Abs(u - .08) < .0001 && Math.Abs(v) < .0001, "Uniform flow drift");
        }
        foreach (var scene in Enum.GetValues<LbmScene>())
        {
            flow = new LbmSimulation(scene, .1f);
            await Task.Run(() => flow.Advance(scene is LbmScene.Cylinder or LbmScene.Screen ? 3200 : 800, .1f, .01f));
            var probe = flow.Read(54 * LbmSimulation.Width + 100);
            Console.WriteLine($"{scene} {flow.Step}: {probe}");
            if (scene == LbmScene.Cylinder)
            {
                Check(Math.Abs(probe.Y) > .0001, "Missing cylinder wake");
                if (output != null)
                {
                    Directory.CreateDirectory(output);
                    foreach (var view in Enum.GetValues<LbmView>())
                    {
                        var image = LbmRenderer.Render(flow, view, 864, 432, default);
                        var encoder = new PngBitmapEncoder();
                        encoder.Frames.Add(BitmapFrame.Create(image));
                        using var stream = File.Create(Path.Combine(output, $"lbm-{view}.png"));
                        encoder.Save(stream);
                    }
                }
            }
        }
        flow.Paint(70, 50, 5, LbmTool.Wall);
        flow.Paint(90, 50, 5, LbmTool.WarmDye);
        flow.Advance(15, .065f, .04f);
        int center = 50 * LbmSimulation.Width + 70;
        Check(flow.Solid(center) && flow.Read(center).X == 0 && flow.Read(center + 20).Dye > 0, "Brush");
        var state = flow.Capture(.065f, .04f, LbmView.Dye) with { SaveName = "LBM test", Timestamp = DateTime.Now };
        var store = new LbmSaveStore();
        var slot = store.Save(state);
        var restored = new LbmSimulation(store.LoadSlots().Slots.Single(s => s.FilePath == slot.FilePath).State);
        flow.Advance(50, state.Speed, state.Viscosity);
        restored.Advance(50, state.Speed, state.Viscosity);
        Check(flow.Step == restored.Step && flow.Capture(.065f, .04f, LbmView.Dye).Field.SequenceEqual(
            restored.Capture(.065f, .04f, LbmView.Dye).Field), "Checkpoint mismatch");
        flow.Paint(70, 50, 5, LbmTool.Erase);
        Check(!flow.Solid(center), "Eraser");
        var styles = new Uri("pack://application:,,,/FractalExplorerWPF;component/Theming/ThemeStyles.xaml");
        if (!Application.Current.Resources.MergedDictionaries.Any(d => d.Source == styles))
            Application.Current.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = styles });
        FractalExplorerWPF.Theming.ThemeManager.Initialize(Application.Current);
        var window = (LbmWindow)MainWindow.GetWindowFactory("Lbm")!();
        try
        {
            window.LoadState(state);
            var captured = window.CaptureState("restored");
            Check(captured.Field.SequenceEqual(state.Field) && captured.Walls.SequenceEqual(state.Walls) &&
                captured.Speed == state.Speed && captured.Viscosity == state.Viscosity && captured.View == state.View,
                "Window changed restored parameters");
            foreach (var view in Enum.GetValues<LbmView>())
            {
                var image = await LbmRenderer.RenderAsync(state with { View = view }, 432, 216, default);
                int[] pixels = new int[432 * 216];
                image.CopyPixels(pixels, 432 * 4, 0);
                Check(image.IsFrozen && pixels.Distinct().Count() > 5, $"Empty {view} render");
            }
        }
        finally { window.Close(); }
        Console.WriteLine("LBM OK");
    }
}
