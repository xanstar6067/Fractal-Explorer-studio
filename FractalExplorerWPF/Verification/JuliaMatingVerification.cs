using System.Numerics;
using System.Windows.Controls;
using FractalExplorerWPF.Controls;
using FractalExplorerWPF.Core;
using FractalExplorerWPF.Core.Rendering3D;
using FractalExplorerWPF.Infrastructure;
using FractalExplorerWPF.Models;
using FractalExplorerWPF.Views;

internal static partial class Program
{
    private static async Task VerifyJuliaMatingAsync(string[] args)
    {
        using var sandbox = DataSandbox.Create("julia-mating");
        const Fractal3DKind kind = Fractal3DKind.JuliaMating;
        string? output = ReadOption(args, "--out");
        if (output != null) System.IO.Directory.CreateDirectory(output);
        EnsureWindowThemeStyles();
        VerifyCatalogData();
        var pair = new JuliaMatingSettings(Stage: JuliaMatingSettings.MaxStage);
        var path = JuliaMating.Build(pair);
        var reversed = JuliaMating.Build(pair.Swap());
        Check(JuliaMating.Build(new(0,0,0,0)).All(v => v == default), "Circle × circle should give z².");
        for (int i = 0; i < path.Length; i++)
        {
            var v = path[i];
            Check(reversed[i] == new Vector4(v.Z, v.W, v.X, v.Y), "Exchange of charts.");
            if (i > 0) Check(Forward(new(v.X,v.Y), path[i-1]).Magnitude < 1e-5, "Basilica period 2.");
            if (i > 1)
            {
                var t = Forward(new(v.Z,v.W), reversed[i-1]);
                Check(Forward(t, reversed[i-2]).Magnitude < 1e-5, "Rabbit period 3.");
            }
        }
        Check(Vector4.Distance(path[^1], path[^2]) < .001, "Default mating did not settle.");
        bool rejected = false;
        try { JuliaMating.Build(new(1,0)); }
        catch (ArgumentException) { rejected = true; }
        Check(rejected, "Escaping parameter accepted.");

        var main = new Fractal3DWindow(kind);
        try
        {
            var state = Fractal3DCatalog.CreateDefaultState(kind);
            state.JuliaMating = pair.Swap();
            main.LoadState(state);
            var holder = (ContentControl)main.FindName("MatingEditorHost");
            var editor = (JuliaMatingEditor)holder.Content;
            var outside = new JuliaMatingSettings(-.668292682926829, .421609756097561, -1.08170731707317, .275268292682927);
            Check(editor.TryApplySelection(outside) != null && editor.Current == state.JuliaMating, "Invalid map selection replaced the pair.");
            Check(editor.TryApplySelection(pair with { RealB = 1, ImagB = 0 }) != null && editor.Current == state.JuliaMating, "Invalid B accepted.");
            Check(editor.TryApplySelection(pair) == null && editor.RenderPair == pair, "Valid selection after rejection.");
            editor.Apply(new(1, 0));
            Check(editor.Current == null, "Escaping point reached the renderer.");
            var capture = typeof(Fractal3DWindow).GetMethod("CaptureViewState", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            var preview = (Fractal3DState)capture.Invoke(main, ["preview", true])!;
            Check(preview.JuliaMating == pair, "Invalid manual input blocked camera frames.");
            bool blocked = false;
            try { main.CaptureState("invalid"); }
            catch (InvalidOperationException) { blocked = true; }
            Check(blocked, "Invalid draft saved.");
            var pose = new Fractal3DPose(Fractal3DCamera.Orientation(20,15,0), 2.45, new(.2f,.1f,0));
            var rotated = Fractal3DCamera.Orbit(pose, Vector3.Zero, 35, 18);
            Check(Vector3.Distance(pose.Position, rotated.Position) > .1 &&
                Math.Abs(pose.Position.Length() - rotated.Position.Length()) < 1e-5, "Center orbit changed radius.");
            editor.Apply(state.JuliaMating);
            var stage = ((StackPanel)editor.Content).Children.OfType<Slider>().Single();
            stage.Value = 3;
            Check(main.CaptureState("stage").JuliaMating == (state.JuliaMating with { Stage = 3 }), "Stage selection.");
            stage.Value = pair.Stage;
            var store = new Fractal3DSaveStore(kind);
            var saved = store.Save(main.CaptureState("pair"));
            var loaded = store.LoadSlots().Slots.Single(x => x.FilePath == saved.FilePath).State;
            Check(loaded.JuliaMating == state.JuliaMating, "Settings lost in WPF or save.");
        }
        finally { main.Close(); }

        using var renderer = new Fractal3DRenderer();
        var hashes = new HashSet<string>();
        var presets = Fractal3DCatalog.GetPresets(kind);
        foreach (var state in presets)
        {
            var frame = await renderer.RenderAsync(state, 384, 384, null, CancellationToken.None);
            if (output != null) WriteLSystemPng(System.IO.Path.Combine(output, $"mating-{hashes.Count}.png"), frame);
            byte[] pixels = Pixels(frame);
            if (state.ColoringMode == Fractal3DColoringMode.CrossTrap)
            {
                int cool = 0, warm = 0;
                for (int i = 0; i < pixels.Length; i += 4)
                {
                    if (pixels[i] > pixels[i + 2] + 45) cool++;
                    if (pixels[i + 2] > pixels[i] + 45) warm++;
                }
                Check(cool > 1000 && warm > 1000, "Both sides of the seam must be visible.");
            }
            Check(HasFractal3DStructure(pixels, 384, 384, 20), state.SaveName);
            Check(hashes.Add(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(pixels))), "Repeated preset.");
        }
        Console.WriteLine($"PASS julia-mating: critical orbits, charts, WPF, save, {hashes.Count} GPU frames.");

        static Complex Forward(Complex z, Vector4 v)
        {
            Complex x = new(v.X, v.Y), y = new(v.Z, v.W);
            Complex a = (1-x)*z*z, b = 1-y;
            return (a + x*b) / (y*a + b);
        }
    }
}
