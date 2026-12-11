using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using FractalExplorerWPF.Controls;
using FractalExplorerWPF.Core.DoyleMath;
using FractalExplorerWPF.Core.Rendering;
using FractalExplorerWPF.Core.Rendering.Laboratories;
using FractalExplorerWPF.Infrastructure;
using FractalExplorerWPF.Models;
using FractalExplorerWPF.Views;

internal static partial class Program
{
    private static async Task VerifyDoyleAsync(string[] args)
    {
        using var sandbox = DataSandbox.Create("doyle");
        VerifyDoylePackings();
        const MathematicalLaboratoryKind kind = MathematicalLaboratoryKind.DoyleSpirals;
        const int size = 640;
        string output = ReadOption(args, "--out") ?? Path.Combine(AppContext.BaseDirectory, "DoyleVerification");
        Directory.CreateDirectory(output);
        var state = MathematicalLaboratoryCatalog.CreateDefaultState(kind);
        var index = new DoyleCircleIndex(-2, 1);
        byte[] plain = await Render("spirals", state);
        state.SelectedDoyleCircle = index;
        byte[] selected = await Render("six-neighbors", state);
        var packing = DoylePacking.Get(state.PrimaryValue, state.SecondaryValue);
        var viewport = new LaboratoryCanvas(size, size, state, LineSampling.Standard);
        foreach (var marked in packing.Neighbors(index).Append(index))
        {
            var circle = packing.Circle(marked);
            var (x, y) = viewport.Map(circle.X, circle.Y);
            Check(x >= 0 && x < size && y >= 0 && y < size, "The reference selection and all neighbors fit in the frame.");
            int pixel = ((int)y * size + (int)x) * 4;
            Check(!plain.AsSpan(pixel, 3).SequenceEqual(selected.AsSpan(pixel, 3)), "The selected circle and each neighbor change color.");
        }

        state.ShowGuides = false;
        byte[] unmarkedContacts = await Render("neighbors-without-contact-dots", state);
        Check(!selected.SequenceEqual(unmarkedContacts), "Contact dots are independently visible.");
        state.ShowGuides = true;
        state.SaveName = "Выделенная окружность";
        var saves = new MathematicalLaboratorySaveStore(kind);
        saves.Save(state);
        var loaded = saves.Load().Single(s => s.SaveName == state.SaveName);
        Check(loaded.SelectedDoyleCircle == index && loaded.PrimaryValue == 13 && loaded.SecondaryValue == 4,
            "The save restores counts and the selected lattice address.");
        byte[] restored = await Render("restored", loaded);
        Check(selected.SequenceEqual(restored), "The restored view renders the same pixels.");
        var variant = state.Clone();
        variant.SelectedDoyleCircle = null;
        variant.PrimaryValue = 19;
        variant.SecondaryValue = 7;
        variant.Mode = 1;
        byte[] otherArms = await Render("alternate-arms", variant);
        Check(!plain.SequenceEqual(otherArms), "Changing counts and the colored family changes the packing image.");

        EnsureWindowThemeStyles();
        var window = new MathematicalLaboratoryWindow(kind)
        {
            Width = 990,
            Height = 750,
            ShowInTaskbar = false,
            ShowActivated = false,
            Opacity = 0
        };
        try
        {
            var center = packing.Circle(index);
            loaded.ViewCenterX = .2;
            loaded.ViewCenterY = -.15;
            loaded.Rotation = 33;
            loaded.Zoom = 1.15;
            window.LoadState(loaded);
            window.Show();
            var canvas = (FrameworkElement)window.FindName("CanvasHost");
            var image = (Image)window.FindName("CanvasImage");
            var watch = Stopwatch.StartNew();
            while (image.Source is null && watch.Elapsed.TotalSeconds < 15) await Task.Delay(20);
            Check(image.Source is not null, "The laboratory has drawn its first frame.");
            Check(window.CaptureState("restored UI").SelectedDoyleCircle == index, "WPF restores the saved selection.");
            Check(window.PickDoyleCircle(Project(0, 0)) && window.CaptureState("clear").SelectedDoyleCircle is null,
                "A click on empty space clears the selection.");
            Check(window.PickDoyleCircle(Project(center.X, center.Y)) && window.CaptureState("picked").SelectedDoyleCircle == index,
                "A click selects the same circle after pan, zoom and rotation.");
            ((ComboBox)window.FindName("ModeBox")).SelectedIndex = 0;
            Check(window.CaptureState("recolored").SelectedDoyleCircle == index, "Changing the colored family retains the selection.");
            var primary = (TextBox)window.FindName("PrimaryBox");
            var secondary = (TextBox)window.FindName("SecondaryBox");
            primary.Text = "17";
            Check(window.CaptureState("new packing").SelectedDoyleCircle is null, "Changing counts clears the previous packing's selection.");
            secondary.Text = "10";
            NumericInput.CommitAll(window);
            Check(window.CaptureState("clamped pair").SecondaryValue == 4, "A linked count outside the half-Q bound restores the last valid pair.");

            Point Project(double x, double y)
            {
                double dx = x - loaded.ViewCenterX, dy = y - loaded.ViewCenterY;
                double theta = loaded.Rotation * Math.PI / 180;
                double scale = Math.Min(canvas.ActualWidth, canvas.ActualHeight) * .5 * loaded.Zoom;
                return new(canvas.ActualWidth / 2 + scale * (dx * Math.Cos(theta) - dy * Math.Sin(theta)),
                    canvas.ActualHeight / 2 - scale * (dx * Math.Sin(theta) + dy * Math.Cos(theta)));
            }
        }
        finally { window.Close(); }

        VerifyCatalogData();
        Console.WriteLine($"PASS (doyle): all arm counts, circle closure, six contacts, colored families, rotated WPF hit-testing, saves. Images: {output}");

        async Task<byte[]> Render(string name, MathematicalLaboratoryState item)
        {
            var frame = await MathematicalLaboratoryRenderer.RenderBitmapAsync(item, size, size, CancellationToken.None);
            WriteLSystemPng(Path.Combine(output, name + ".png"), frame);
            return Pixels(frame);
        }
    }

    private static void VerifyDoylePackings()
    {
        for (int q = DoylePacking.MinQ; q <= DoylePacking.MaxQ; q++)
        for (int p = 1; p <= q / 2; p++)
        {
            var packing = DoylePacking.Get(q, p);
            double ratio = packing.RadiusRatio;
            Check(ratio is > 0 and < 1, "The accumulation point lies outside every circle.");
            var canonical = packing.Circle(new DoyleCircleIndex(0, 0));
            var oneTurn = packing.Circle(new DoyleCircleIndex(-p, q));
            Check(Math.Abs(oneTurn.X - canonical.X) < 1e-12 && Math.Abs(oneTurn.Y - canonical.Y) < 1e-12,
                "The integer quotient closes one full turn.");
            double extent = (1 + ratio) / (1 - ratio);
            var local = packing.Circles(1 / extent, extent).Where(circle => circle.Index != canonical.Index).ToArray();
            Check(local.All(circle => Separation(canonical, circle) >= -1e-11)
                && local.Count(circle => Math.Abs(Separation(canonical, circle)) < 1e-11) == 6,
                "Exactly six circles touch the reference circle and none overlaps it.");

            foreach (int arm in new[] { 0, q - 1 })
            {
                var sample = packing.Circle(new DoyleCircleIndex(-3, arm));
                var neighbors = packing.Neighbors(sample.Index);
                Check(neighbors.Distinct().Count() == 6 && packing.HitTest(new(sample.X, sample.Y), sample.Radius / 30) == sample.Index,
                    "Picking resolves to the same canonical circle at either side of the wrap.");
                for (int i = 0; i < neighbors.Length; i++)
                {
                    var n = packing.Circle(neighbors[i]);
                    var next = packing.Circle(neighbors[(i + 1) % neighbors.Length]);
                    var point = sample.ContactWith(n);
                    Check(packing.Neighbors(n.Index).Contains(sample.Index)
                        && Math.Abs(Separation(sample, n)) < 1e-10 * sample.Radius
                        && Math.Abs(Separation(n, next)) < 1e-10 * sample.Radius
                        && Math.Abs(double.Hypot(point.X - sample.X, point.Y - sample.Y) - sample.Radius) < 1e-10 * sample.Radius,
                        "Wrapping preserves reciprocal neighbors, cyclic contacts and exact tangency points.");
                }
            }
        }

        static double Separation(DoyleCircle a, DoyleCircle b) => double.Hypot(a.X - b.X, a.Y - b.Y) - a.Radius - b.Radius;
    }
}
