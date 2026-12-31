using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using FractalExplorerWPF.Core.Graphs;
using FractalExplorerWPF.Infrastructure;
using FractalExplorerWPF.Models;

namespace FractalExplorerWPF.Controls;

public partial class ForceGraphEditor
{
    private bool _generating;
    private GraphGeneratorDefinition CurrentGenerator => GraphGenerators.All[Math.Max(0, GenFamilyBox.SelectedIndex)];
    private TextBox[] GenIntBoxes => [GenInt0, GenInt1, GenInt2];
    private TextBlock[] GenIntLabels => [GenLabel0, GenLabel1, GenLabel2];
    private TextBox[] GenRealBoxes => [GenReal0, GenReal1];
    private TextBlock[] GenRealLabels => [GenRealLabel0, GenRealLabel1];

    private GeneratorParameter? IntegerParameter(int slot) => CurrentGenerator.Integers.ElementAtOrDefault(slot);
    private GeneratorParameter? RealParameter(int slot) => CurrentGenerator.Reals.ElementAtOrDefault(slot);

    private int IntegerMaximum(int slot)
    {
        int maximum = (int)(IntegerParameter(slot)?.Maximum ?? 0);
        if (slot != 1) return maximum;

        var firstParameter = IntegerParameter(0)!;
        int first = Math.Clamp(NumericInput.ReadIntegerOrLastGood(GenInt0, (int)firstParameter.Default),
            (int)firstParameter.Minimum, (int)firstParameter.Maximum);
        int limit = CurrentGenerator.Kind switch
        {
            GraphGeneratorKind.GeneralizedPetersen or GraphGeneratorKind.WattsStrogatz => (first - 1) / 2,
            GraphGeneratorKind.Kneser => first / 2,
            GraphGeneratorKind.RandomRegular or GraphGeneratorKind.BarabasiAlbert => first - 1,
            GraphGeneratorKind.BlockModel => first,
            _ => maximum
        };
        return Math.Min(maximum, limit);
    }

    private void InitializeGenerators()
    {
        GenFamilyBox.ItemsSource = GraphGenerators.All.Select(d => d.Name).ToArray();
        GenFamilyBox.SelectedIndex = 0;
        GenOrientBox.ItemsSource = new[] { "Без направлений", "От меньшего номера к большему (без циклов)", "Случайные" }; GenOrientBox.SelectedIndex = 0;
        GenWeightBox.ItemsSource = new[] { "Без весов", "Случайные целые 1–9", "Случайные 0,1–10" }; GenWeightBox.SelectedIndex = 0;
        var integers = GenIntBoxes; var reals = GenRealBoxes;
        for (int i = 0; i < integers.Length; i++)
        {
            int slot = i;
            NumericInput.Integer(this, integers[i], $"Параметр {slot + 1} генератора",
                () => (int)(IntegerParameter(slot)?.Minimum ?? 0), () => IntegerMaximum(slot),
                active: () => IntegerParameter(slot) is not null, roundFractional: true);
        }
        for (int i = 0; i < reals.Length; i++)
        {
            int slot = i;
            NumericInput.Real(this, reals[i], $"Вещественный параметр {slot + 1} генератора",
                () => RealParameter(slot)?.Minimum ?? 0, () => RealParameter(slot)?.Maximum ?? 0,
                active: () => RealParameter(slot) is not null, clampOverflow: true);
        }
        NumericInput.Integer(this, GenSeedBox, "Seed генератора", int.MinValue, int.MaxValue, active: () => UsesGeneratorSeed);
    }

    private bool UsesGeneratorSeed => CurrentGenerator.UsesSeed || GenOrientBox.SelectedIndex == 2 || GenWeightBox.SelectedIndex > 0;

    private void GeneratorDecorationChanged(object sender, SelectionChangedEventArgs e)
    { if (GenSeedPanel is not null && GenOrientBox.SelectedIndex >= 0 && GenWeightBox.SelectedIndex >= 0) GenSeedPanel.Visibility = UsesGeneratorSeed ? Visibility.Visible : Visibility.Collapsed; }

    private void GeneratorFamilyChanged(object sender, SelectionChangedEventArgs e)
    {
        if (GenFamilyBox.SelectedIndex < 0) return;
        var generator = CurrentGenerator;
        GenDescription.Text = generator.Description;
        var integers = generator.Integers.ToArray(); var reals = generator.Reals.ToArray();
        for (int i = 0; i < GenIntBoxes.Length; i++)
        {
            bool used = i < integers.Length;
            GenIntLabels[i].Visibility = GenIntBoxes[i].Visibility = used ? Visibility.Visible : Visibility.Collapsed;
            if (!used) continue;
            GenIntLabels[i].Text = $"{integers[i].Label} · {integers[i].Minimum:0}–{integers[i].Maximum:0}";
            GenIntBoxes[i].Text = integers[i].Default.ToString("0", CultureInfo.InvariantCulture);
        }
        for (int i = 0; i < GenRealBoxes.Length; i++)
        {
            bool used = i < reals.Length;
            GenRealLabels[i].Visibility = GenRealBoxes[i].Visibility = used ? Visibility.Visible : Visibility.Collapsed;
            if (!used) continue;
            GenRealLabels[i].Text = $"{reals[i].Label} · {reals[i].Minimum:0.###}–{reals[i].Maximum:0.###}";
            GenRealBoxes[i].Text = reals[i].Default.ToString("0.###", CultureInfo.InvariantCulture);
        }
        GenSeedPanel.Visibility = UsesGeneratorSeed ? Visibility.Visible : Visibility.Collapsed;
        GenInfo.Visibility = Visibility.Collapsed;
    }

    private void GenerateClicked(object sender, RoutedEventArgs e) => _ = GenerateAsync();

    private async Task GenerateAsync()
    {
        if (_generating) return;
        var generator = CurrentGenerator; ForceGraphSettings settings; double[] values; int seed;
        try
        {
            NumericInput.CommitAll(this); settings = DisplayedOrCurrent;
            // Значения идут в порядке объявления параметров семейства: целые и вещественные чередуются как в списке.
            int integerIndex = 0, realIndex = 0; var list = new List<double>();
            foreach (var parameter in generator.Parameters)
                list.Add(parameter.IsInteger
                    ? int.Parse(GenIntBoxes[integerIndex++].Text, CultureInfo.InvariantCulture)
                    : double.Parse(GenRealBoxes[realIndex++].Text, NumberStyles.Float, CultureInfo.InvariantCulture));
            values = [.. list];
            seed = UsesGeneratorSeed ? int.Parse(GenSeedBox.Text, CultureInfo.InvariantCulture) : 0;
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException or OverflowException)
        {
            GenInfo.Text = ex.Message;
            GenInfo.Visibility = Visibility.Visible;
            return;
        }

        Stop(); ErrorText.Text = ""; _generating = true; GenerateButton.IsEnabled = false;
        GenInfo.Text = "Создаю граф…"; GenInfo.Visibility = Visibility.Visible;
        string? report = null;
        try
        {
            bool flat = settings.Flat, natural = settings.InitialLayout == GraphInitialLayout.Random;
            var orientation = (GraphOrientation)Math.Max(0, GenOrientBox.SelectedIndex); var weighting = (GraphWeighting)Math.Max(0, GenWeightBox.SelectedIndex);
            var generated = await Task.Run(() => GraphGenerators.Generate(generator.Kind, values, seed, flat, natural, default, orientation, weighting));
            var import = new GraphImport(generated.Document, generated.Positions, generated.HasDepth, generated.Summary);
            if (EditGraph(s => GraphFileFormats.Apply(s, import), fit: true)) report = generated.Summary;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { report = "Граф не создан. " + ex.Message; }
        finally
        {
            _generating = false; GenerateButton.IsEnabled = true;
            GenInfo.Text = report ?? ""; GenInfo.Visibility = string.IsNullOrEmpty(report) ? Visibility.Collapsed : Visibility.Visible;
        }
    }
}
