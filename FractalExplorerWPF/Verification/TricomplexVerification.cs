using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using FractalExplorerWPF.Infrastructure;
using FractalExplorerWPF.Views;
using FractalExplorerWPF.Core.Rendering3D;
using FractalExplorerWPF.Models;

internal static partial class Program
{
    private static async Task VerifyTricomplexAsync(string[] args)
    {
        using var sandbox = DataSandbox.Create("tricomplex");
        string? output = ReadOption(args, "--out");
        if (output != null) System.IO.Directory.CreateDirectory(output);
        VerifyCatalogData();
        EnsureWindowThemeStyles();
        var legacy = JsonSerializer.Deserialize<TricomplexSlice>("{}")!;
        Check(legacy.Angles.Length == 28 && legacy.Angles.All(a => a == 0), "Legacy rotation.");
        for (int k = 0; k < 28; k++)
        {
            var (i, j) = TricomplexSlice.Planes[k];
            var v = new double[8];
            v[i] = 1;
            (legacy with { Angles = legacy.Angles.SetItem(k, 90) }).Rotate(v);
            Check(v[j] == 1 && v.Sum() == 1, "Quarter turn " + k);
        }
        var tilted = legacy.WithValues([.012345678901234567, 0, 0, 0, 0], Enumerable.Range(1,28).Select(i => i * .13));
        var basis = Enumerable.Range(0,8).Select(i =>
        {
            var v = new double[8];
            v[i] = 1;
            tilted.Rotate(v);
            return v;
        }).ToArray();
        for (int i = 0; i < 8; i++) for (int j = 0; j < 8; j++)
            Check(Math.Abs(basis[i].Zip(basis[j], (a,b) => a*b).Sum() - (i == j ? 1 : 0)) < 1e-12, "Orthogonality.");
        var editor = new FractalExplorerWPF.Controls.TricomplexEditor();
        var slice = new TricomplexSlice(7, 0, 4, .1, -.2, .3, -.4, .5);
        editor.Apply(slice);
        Check(editor.Capture() == slice, "Slice editor round trip.");
        editor.Apply(tilted);
        Check(editor.Capture() == tilted, "Rotation editor.");
        using var renderer = new Fractal3DRenderer();
        var presets = Fractal3DCatalog.GetPresets(Fractal3DKind.Tricomplex);
        var hashes = new HashSet<string>();
        foreach (var state in presets)
        {
            var frame = await renderer.RenderAsync(state, 144, 144, null, CancellationToken.None);
            if (output != null) WriteLSystemPng(System.IO.Path.Combine(output, $"slice-{hashes.Count}.png"), frame);
            var pixels = Pixels(frame);
            Check(HasFractal3DStructure(pixels, 144, 144, 20), $"Visible slice {state.Tricomplex}");
            hashes.Add(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(pixels)));
        }
        Check(hashes.Count == 8, "Eight different principal slices.");
        const Fractal3DKind kind = Fractal3DKind.Tricomplex;
        var main = new Fractal3DWindow(kind);
        TricomplexAtlasWindow? atlas = null;
        try
        {
            var source = Fractal3DCatalog.CreateDefaultState(kind);
            source.Tricomplex = tilted;
            main.LoadState(source);
            new System.Windows.Interop.WindowInteropHelper(main).EnsureHandle();
            atlas = (TricomplexAtlasWindow)typeof(Fractal3DWindow)
                .GetMethod("CreateTricomplexAtlas", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(main, null)!;
            var target = source.Clone();
            atlas.ApplySelectionTo(target);
            Check(target.Tricomplex == tilted, "Untouched parameters lost precision.");
            var x = (ComboBox)atlas.FindName("XAxisBox");
            var y = (ComboBox)atlas.FindName("YAxisBox");
            Check(x.Items.Count == 33 && x.SelectedIndex != y.SelectedIndex, "Atlas axes.");
            await (Task)typeof(ParameterAtlasWindow).GetMethod("BuildAtlasAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(atlas, null)!;
            var tiles = (UniformGrid)atlas.FindName("TilesPanel");
            Check(tiles.Children.Count == 9 && tiles.Children.OfType<Button>().All(b => b.IsEnabled), "GPU atlas grid.");
            ((Button)tiles.Children[0]).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            atlas.ApplySelectionTo(target);
            Check(target.Tricomplex!.Angles.Zip(tilted.Angles).Count(p => p.First != p.Second) == 2, "Two tilts.");
            ((Button)atlas.FindName("ApplyButton")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            atlas = null;
            var applied = main.CaptureState("view");
            var store = new Fractal3DSaveStore(kind);
            var slot = store.Save(applied);
            var restored = store.LoadSlots().Slots.Single(s => s.FilePath == slot.FilePath).State;
            Check(JsonSerializer.Serialize(restored.Tricomplex) == JsonSerializer.Serialize(target.Tricomplex), "Atlas apply and save.");
            atlas = new TricomplexAtlasWindow(restored);
            ((ComboBox)atlas.FindName("XAxisBox")).SelectedIndex = 0;
            ((ComboBox)atlas.FindName("YAxisBox")).SelectedIndex = 32;
            await (Task)typeof(ParameterAtlasWindow).GetMethod("BuildAtlasAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(atlas, null)!;
            tiles = (UniformGrid)atlas.FindName("TilesPanel");
            ((Button)tiles.Children[8]).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            var mixed = restored.Clone();
            atlas.ApplySelectionTo(mixed);
            Check(mixed.Tricomplex!.A != tilted.A && mixed.Tricomplex.Angles[27] != tilted.Angles[27]
                && mixed.Tricomplex.Angles.Take(27).SequenceEqual(restored.Tricomplex!.Angles.Take(27)), "Offset and last angle.");
            var rotated = await renderer.RenderAsync(restored, 360, 360, null, CancellationToken.None);
            Check(HasFractal3DStructure(Pixels(rotated), 360, 360, 20), "Rotated frame.");
            if (output != null) WriteLSystemPng(System.IO.Path.Combine(output, "tilt.png"), rotated);
        }
        finally { atlas?.Close(); main.Close(); }
        Console.WriteLine("PASS tricomplex: 28 rotations, legacy, slices, atlas, apply and save.");
    }
}
