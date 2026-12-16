using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using FractalExplorerWPF.Controls;
using FractalExplorerWPF.Core.Rendering;
using FractalExplorerWPF.Infrastructure;
using FractalExplorerWPF.Models;
using FractalExplorerWPF.Views;

internal static partial class Program
{
    private static async Task VerifySuperformulaAsync(string[] args)
    {
        using var sandbox = DataSandbox.Create("superformula");
        const MathematicalLaboratoryKind kind = MathematicalLaboratoryKind.Superformula;
        var state = MathematicalLaboratoryCatalog.CreateDefaultState(kind);
        string? output = ReadOption(args, "--out");
        if (output != null) Directory.CreateDirectory(output);
        var ellipse = new SuperformulaProfile(4, 2, 2, 2, 1, .6);
        Check(ellipse.Radius(0) == 1 && Math.Abs(ellipse.Radius(Math.PI / 2) - .6) < 1e-12, "Ellipse axes.");
        Check(state.Superformula == Fractal3DCatalog.CreateDefaultState(Fractal3DKind.ParametricSurface).ParametricSurface!.Longitude,
            "The star matches the longitude of the default 3D surface.");

        var initial = await Render(state);
        var other = state.Clone();
        other.Mode = 1;
        Check(!(await Render(other)).SequenceEqual(initial), "Angular coloring changes the image.");
        other.Mode = 0;
        other.ShowGuides = false;
        Check(!(await Render(other)).SequenceEqual(initial), "Polar guides are optional.");
        other.Superformula = ellipse;
        var filled = await Render(other);
        other.Filled = false;
        var outline = await Render(other);
        Check(!filled.SequenceEqual(outline), "Single turn supports independent fill.");
        bool Background(int x, int y) => outline[4 * (y * 512 + x)] == state.BackgroundColor.B;
        Check(!Background(481, 256) && !Background(256, 121) && Background(256, 31) && Background(256, 256),
            "Fitted ellipse retains its aspect ratio and open interior.");
        other.Superformula = new(32, .1, 16, .1, .25, 4);
        await Render(other);

        EnsureWindowThemeStyles();
        var window = new MathematicalLaboratoryWindow(kind);
        try
        {
            var presets = (ComboBox)window.FindName("SuperformulaPresets");
            var fill = (CheckBox)window.FindName("FilledCheck");
            var images = new HashSet<string>();
            foreach (var preset in SuperformulaPreset.All)
            {
                presets.SelectedItem = preset;
                var selected = window.CaptureState(preset.Name);
                Check(selected.Superformula == preset.Profile && selected.PrimaryValue == preset.Turns &&
                    fill.IsEnabled == (preset.Turns == 1), $"WPF preset {preset.Name}.");
                var bytes = await Render(selected, $"profile-{presets.SelectedIndex:D2}");
                Check(images.Add(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes))),
                    $"Distinct preset {preset.Name}.");
            }

            var fields = LogicalTextBoxes((DependencyObject)window.FindName("SuperformulaPanel")).ToList();
            var m = fields.Single(box => AutomationProperties.GetName(box) == "Профиль, m · повторение");
            m.Text = "33";
            NumericInput.CommitAll(window);
            Check(presets.SelectedIndex == -1 && window.CaptureState("custom").Superformula!.M == 32, "Editing clears the preset and clamps m.");
            m.Text = "3,75";
            NumericInput.CommitAll(window);
            m.Text = "NaN";
            NumericInput.CommitAll(window);
            Check(window.CaptureState("restored").Superformula!.M == 3.75, "Invalid input restores the fractional frequency.");

            other.Superformula = new(7.5, .3523456789012345, 1.15, 1.4, .94, 1.02);
            other.PrimaryValue = 2;
            other.Mode = 1;
            other.Rotation = 17;
            other.SaveName = "Свой профиль";
            var saves = new MathematicalLaboratorySaveStore(kind);
            saves.Save(other);
            window.LoadState(saves.Load().Single(s => s.SaveName == other.SaveName));
            var restored = window.CaptureState("restored");
            var expected = await Render(other);
            Check(restored.Superformula == other.Superformula && restored.PrimaryValue == 2 &&
                (await Render(restored)).SequenceEqual(expected), "All six parameters and the rendered view survive saving.");
        }
        finally { window.Close(); }
        Console.WriteLine("PASS (superformula): profiles, presets, rendering, numeric fields and saves.");

        async Task<byte[]> Render(MathematicalLaboratoryState item, string? name = null)
        {
            var bitmap = await MathematicalLaboratoryRenderer.RenderBitmapAsync(item, 512, 512, CancellationToken.None);
            if (output != null && name != null) WriteLSystemPng(Path.Combine(output, name + ".png"), bitmap);
            return Pixels(bitmap);
        }
    }
}
