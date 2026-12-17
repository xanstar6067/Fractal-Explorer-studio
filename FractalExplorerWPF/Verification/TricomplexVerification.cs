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
        var editor = new FractalExplorerWPF.Controls.TricomplexEditor();
        var slice = new TricomplexSlice(7, 0, 4, .1, -.2, .3, -.4, .5);
        editor.Apply(slice);
        Check(editor.Capture() == slice, "Slice editor round trip.");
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
    }
}
