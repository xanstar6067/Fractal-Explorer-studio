using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using FractalExplorerWPF;
using FractalExplorerWPF.Core.Rendering;
using FractalExplorerWPF.Infrastructure;
using FractalExplorerWPF.Models;
using FractalExplorerWPF.Views;

internal static partial class Program
{
    private static async Task VerifyHamiltonianMapsAsync(string[] args)
    {
        using var sandbox = DataSandbox.Create("hamiltonian");
        string? output = ReadOption(args, "--out");
        if (output is not null) Directory.CreateDirectory(output);

        static (double, double) Standard(double x, double y, double k)
        {
            HamiltonianMapRenderer.StepStandard(ref x, ref y, k);
            return (x, y);
        }

        var (angle, momentum) = Standard(Math.PI / 2, 3, 1);
        Check(Math.Abs(momentum - (4 - Math.Tau)) < 1e-14 &&
              Math.Abs(angle - (Math.PI / 2 + momentum)) < 1e-14,
            "Chirikov must kick momentum first and wrap both coordinates.");
        Check(Standard(-3, -1, 0) == (-4 + Math.Tau, -1), "K = 0 must preserve momentum on the torus.");
        CheckArea((x, y) => Standard(x, y, 1.3));
        Check(HamiltonianWebPresets.All.Select(p => p.Order).SequenceEqual(new[] { 4, 6, 5 }),
            "The web map must offer presets 4, 6 and 5.");
        foreach (HamiltonianWebPreset preset in HamiltonianWebPresets.All)
        {
            (double sine, double cosine) = Math.SinCos(Math.Tau / preset.Order);
            (double, double) Web(double u, double v, double k)
            {
                HamiltonianMapRenderer.StepWeb(ref u, ref v, k, sine, cosine);
                return (u, v);
            }

            var (u, v) = Web(.4, Math.PI / 2, preset.Kick);
            Check(Math.Abs(u - (cosine * (.4 + preset.Kick) + sine * Math.PI / 2)) < 1e-14 &&
                  Math.Abs(v - (-sine * (.4 + preset.Kick) + cosine * Math.PI / 2)) < 1e-14,
                $"q = {preset.Order}: shear must precede the clockwise rotation.");
            (u, v) = (4.1, -3.2);
            for (int i = 0; i < preset.Order; i++) (u, v) = Web(u, v, 0);
            Check(Math.Abs(u - 4.1) < 1e-13 && Math.Abs(v + 3.2) < 1e-13,
                $"q = {preset.Order}: q unperturbed steps must return to the start in the plane.");
            CheckArea((x, y) => Web(x, y, preset.Kick));
        }

        var styles = new Uri("pack://application:,,,/FractalExplorerWPF;component/Theming/ThemeStyles.xaml");
        if (!Application.Current.Resources.MergedDictionaries.Any(d => d.Source == styles))
            Application.Current.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = styles });
        FractalExplorerWPF.Theming.ThemeManager.Initialize(Application.Current);

        var frames = new List<byte[]>();
        await VerifyWindow(DynamicSystemKind.ChirikovStandardMap);
        await VerifyWindow(DynamicSystemKind.ZaslavskyWebMap);
        Console.WriteLine("PASS (hamiltonian): формулы, сохранение площади, поля WPF, пресеты, сохранения и кадры.");

        async Task VerifyWindow(DynamicSystemKind kind)
        {
            string key = kind.ToString();
            var tile = FractalCatalog.Create().Single(item => item.LaunchKey == key);
            Check(tile.IntroducedAt is not null && CatalogPreviewLoader.IsRendered(tile), $"Missing preview or date for {key}.");
            var window = (DynamicSystemWindow)MainWindow.GetWindowFactory(key)!();
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            T Field<T>(string name) => (T)typeof(DynamicSystemWindow).GetField(name, flags)!.GetValue(window)!;
            object? Invoke(string name, params object[] arguments) =>
                typeof(DynamicSystemWindow).GetMethod(name, flags)!.Invoke(window, arguments);
            DynamicSystemState Capture() => (DynamicSystemState)Invoke("CaptureState", key)!;
            try
            {
                var fields = Field<Dictionary<string, TextBox>>("_boxes");
                var choices = Field<Dictionary<string, ComboBox>>("_choices");
                TextBox kick = fields[nameof(DynamicSystemState.HamiltonianK)];
                kick.Text = "100";
                Check(Capture().HamiltonianK == HamiltonianMapRenderer.MaxKick, "K must be constrained by NumericInput.");
                var defaults = DynamicSystemState.CreateDefault(kind);
                Invoke("LoadState", defaults);
                Check(Capture().HamiltonianK == defaults.HamiltonianK, "Loading a state must restore K in the editor.");

                if (kind == DynamicSystemKind.ChirikovStandardMap)
                {
                    Check(!choices.ContainsKey(nameof(DynamicSystemState.WebSymmetryOrder)), "Chirikov has no symmetry preset.");
                    await VerifyFrame(window, Capture(), "chirikov");
                    kick.Text = "4.5";
                    await VerifyFrame(window, Capture(), "chirikov-k4.5");
                }
                else
                {
                    ComboBox symmetry = choices[nameof(DynamicSystemState.WebSymmetryOrder)];
                    for (int i = 0; i < HamiltonianWebPresets.All.Count; i++)
                    {
                        symmetry.SelectedIndex = i;
                        var preset = HamiltonianWebPresets.All[i];
                        var state = Capture();
                        Check(state.WebSymmetryOrder == preset.Order && state.HamiltonianK == preset.Kick && state.Zoom == 1,
                            "A symmetry selection must apply its order, kick and framing.");
                        await VerifyFrame(window, state, $"zaslavsky-q{preset.Order}");
                    }
                    kick.Text = "1.2345678901234567";
                }

                var snapshot = Capture();
                var store = new DynamicSystemSaveStore(kind);
                store.Save(snapshot);
                var restored = store.Load().Single(s => s.SaveName == snapshot.SaveName);
                Invoke("LoadState", restored);
                var loaded = Capture();
                Check(loaded.Kind == kind && loaded.HamiltonianK == snapshot.HamiltonianK &&
                      loaded.WebSymmetryOrder == snapshot.WebSymmetryOrder && loaded.Zoom == snapshot.Zoom,
                    "Saving and loading must preserve manual K, the preset order and framing.");
            }
            finally { window.Close(); }
        }

        async Task VerifyFrame(DynamicSystemWindow window, DynamicSystemState state, string name)
        {
            const int width = 640, height = 560;
            BitmapSource bitmap = await window.RenderStatePreviewAsync(state, width, height, CancellationToken.None);
            var bytes = new byte[width * height * 4];
            bitmap.CopyPixels(bytes, width * 4, 0);
            int painted = Enumerable.Range(0, width * height).Count(i => bytes[4 * i] != state.BackgroundColor.B);
            Check(painted > 1_000 && frames.All(frame => !frame.SequenceEqual(bytes)), $"{name}: expected a distinct, populated frame.");
            frames.Add(bytes);
            if (output is null) return;
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var file = File.Create(Path.Combine(output, name + ".png"));
            encoder.Save(file);
        }

        static void CheckArea(Func<double, double, (double X, double Y)> step)
        {
            const double h = 1e-5;
            var (xr, yr) = step(.41 + h, -.63);
            var (xl, yl) = step(.41 - h, -.63);
            var (xt, yt) = step(.41, -.63 + h);
            var (xb, yb) = step(.41, -.63 - h);
            double determinant = ((xr - xl) * (yt - yb) - (xt - xb) * (yr - yl)) / (4 * h * h);
            Check(Math.Abs(determinant - 1) < 1e-8, "The Jacobian determinant must be one.");
        }
    }
}
