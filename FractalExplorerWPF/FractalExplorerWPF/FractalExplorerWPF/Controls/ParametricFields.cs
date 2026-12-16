using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using FractalExplorerWPF.Models;

namespace FractalExplorerWPF.Controls;

internal sealed class ParametricFields(FrameworkElement scope, Action changed)
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    internal TextBox[] CreateProfileFields(StackPanel panel, string profile, SuperformulaProfile initial, Func<bool> active)
    {
        var advanced = new UniformGrid { Columns = 2 };
        TextBox[] fields =
        [
            AddField(panel, "m · повторение", initial.M, 0, SuperformulaProfile.MaxSymmetry, active, slider: true, accessible: profile),
            Exponent("n₁ · сила", initial.N1), Exponent("n₂ · косинус", initial.N2), Exponent("n₃ · синус", initial.N3),
            AddField(advanced, "a · масштаб cos", initial.A, SuperformulaProfile.MinScale, SuperformulaProfile.MaxScale, active, accessible: profile),
            AddField(advanced, "b · масштаб sin", initial.B, SuperformulaProfile.MinScale, SuperformulaProfile.MaxScale, active, accessible: profile)
        ];
        panel.Children.Add(new Expander { Header = "Масштабы профиля a/b", Content = advanced, Margin = new Thickness(0, 4, 0, 0) });
        return fields;

        TextBox Exponent(string title, double value) => AddField(panel, title, value, SuperformulaProfile.MinExponent,
            SuperformulaProfile.MaxExponent, active, slider: true, logarithmic: true, accessible: profile);
    }

    internal TextBox AddField(Panel parent, string title, double initial, double min, double max,
        Func<bool>? active = null, bool slider = false, bool integer = false, bool logarithmic = false, string? accessible = null)
    {
        string name = accessible is null ? title : $"{accessible}, {title}";
        var row = new StackPanel { Margin = new Thickness(0, 0, parent is UniformGrid ? 5 : 0, 4) };
        var box = new TextBox { Text = initial.ToString("R", Invariant), MinWidth = 66 };
        NumericSpinner.SetIsEnabled(box, true);
        AutomationProperties.SetName(box, name);
        row.Children.Add(new Label { Content = title, Target = box, Padding = new Thickness(0, 3, 0, 2) });
        if (integer) NumericInput.Integer(scope, box, name, (int)min, (int)max, active: active, roundFractional: true);
        else NumericInput.Real(scope, box, name, min, max, active, clampOverflow: true);
        if (slider)
        {
            double ToSlider(double value) => logarithmic ? Math.Log(value) : value;
            var track = new Slider
            {
                Minimum = ToSlider(min), Maximum = ToSlider(max), Value = ToSlider(initial),
                SmallChange = logarithmic ? .055 : (max - min) / 100, LargeChange = (ToSlider(max) - ToSlider(min)) / 10,
                Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center,
                IsMoveToPointEnabled = true
            };
            AutomationProperties.SetName(track, name);
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new() { Width = new GridLength(84) });
            Grid.SetColumn(box, 1);
            grid.Children.Add(track);
            grid.Children.Add(box);
            row.Children.Add(grid);

            bool syncing = false;
            track.ValueChanged += (_, _) =>
            {
                if (syncing) return;
                Write(box, Math.Round(logarithmic ? Math.Exp(track.Value) : track.Value, 3));
            };
            box.TextChanged += (_, _) =>
            {
                if (!PanelFields.TryReadDouble(box.Text, out var value) || !double.IsFinite(value) || value < min || value > max) return;
                syncing = true;
                track.Value = ToSlider(value);
                syncing = false;
            };
        }
        else row.Children.Add(box);
        box.TextChanged += (_, _) => changed();
        parent.Children.Add(row);
        return box;
    }

    internal static SuperformulaProfile RandomProfile(int max)
    {
        var random = Random.Shared;
        return new(2 * random.Next(2, max),
            Math.Round(.35 + random.NextDouble() * 2, 2),
            Math.Round(1.1 + random.NextDouble() * 3.4, 2),
            Math.Round(1.1 + random.NextDouble() * 3.4, 2));
    }

    internal static double Read(TextBox box, double min, double max) =>
        PanelFields.ReadDouble(box, AutomationProperties.GetName(box), min, max);
    internal static int ReadInt(TextBox box, int min, int max) =>
        PanelFields.ReadInt(box, AutomationProperties.GetName(box), min, max);
    internal static void Write(TextBox box, double value) => box.Text = value.ToString("R", Invariant);
    internal static void WriteMany(TextBox[] boxes, params double[] values)
    {
        for (int i = 0; i < boxes.Length; i++) Write(boxes[i], values[i]);
    }
    internal static void WriteProfile(TextBox[] boxes, SuperformulaProfile p) => WriteMany(boxes, p.M, p.N1, p.N2, p.N3, p.A, p.B);
    internal static SuperformulaProfile ReadProfile(TextBox[] boxes)
    {
        return new(Read(boxes[0], 0, SuperformulaProfile.MaxSymmetry), Exponent(1), Exponent(2), Exponent(3),
            Read(boxes[4], SuperformulaProfile.MinScale, SuperformulaProfile.MaxScale),
            Read(boxes[5], SuperformulaProfile.MinScale, SuperformulaProfile.MaxScale));
        double Exponent(int index) => Read(boxes[index], SuperformulaProfile.MinExponent, SuperformulaProfile.MaxExponent);
    }
}
