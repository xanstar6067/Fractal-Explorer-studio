using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using FractalExplorerWPF.Models;
using static FractalExplorerWPF.Controls.NumericInput;

namespace FractalExplorerWPF.Controls;

public partial class QuantumOrbitalEditor : UserControl
{
    private bool _loading = true;
    private QuantumOrbitalSettings _applied = new();
    private bool Mixing => SuperpositionBox.IsChecked == true;
    public event EventHandler? SettingsChanged;
    public QuantumOrbitalEditor()
    {
        InitializeComponent(); Load(new());
        RegisterState(NBox, LBox, MBox, () => (_applied.N, _applied.L), () => true);
        RegisterState(N2Box, L2Box, M2Box, () => (_applied.N2, _applied.L2), () => Mixing);
        Real(this, MixBox, "Доля второго состояния", MixSlider.Minimum, MixSlider.Maximum, active: () => Mixing, clampOverflow: true);
        Real(this, PhaseBox, "Относительная фаза", PhaseSlider.Minimum, PhaseSlider.Maximum, active: () => Mixing, clampOverflow: true);
        Real(this, ExtentBox, "Полуразмер области", 2, 256, clampOverflow: true);
        Real(this, LevelBox, "Уровень плотности", LevelSlider.Minimum, LevelSlider.Maximum, clampOverflow: true);
        Real(this, CutPositionBox, "Положение среза", CutPositionSlider.Minimum, CutPositionSlider.Maximum,
            active: () => CutBox.SelectedIndex > 0, clampOverflow: true);
        LinkSlider(MixBox, MixSlider);
        LinkSlider(PhaseBox, PhaseSlider);
        LinkSlider(LevelBox, LevelSlider);
        LinkSlider(CutPositionBox, CutPositionSlider);
    }
    private void RegisterState(TextBox n, TextBox l, TextBox m, Func<(int N, int L)> previous, Func<bool> active)
    {
        int MaxL() => Value(n, previous().N, 1, 8) - 1;
        int MaxM() => Value(l, previous().L, 0, MaxL());
        Integer(this, n, "Главное число n", 1, 8, active: active, roundFractional: true);
        Integer(this, l, "Орбитальное число l", () => 0, MaxL, active: active, roundFractional: true);
        Integer(this, m, "Магнитное число m", () => -MaxM(), MaxM, active: active, roundFractional: true);
    }
    private static int Value(TextBox box, int previous, int min, int max) =>
        Math.Clamp(ReadIntegerOrPrevious(box, ReadLastGoodInteger(box, previous)), min, max);
    private static void Text(TextBox box, double value) => box.SetCurrentValue(TextBox.TextProperty, value.ToString("R", CultureInfo.InvariantCulture));
    public QuantumOrbitalSettings Capture()
    {
        bool loading = _loading; _loading = true;
        try
        {
            Prepare(this);
            int n = Value(NBox, _applied.N, 1, 8);
            int l = Value(LBox, _applied.L, 0, n - 1);
            int n2 = Value(N2Box, _applied.N2, 1, 8);
            int l2 = Value(L2Box, _applied.L2, 0, n2 - 1);
            var s = _applied with
            {
                N = n, L = l, M = Value(MBox, _applied.M, -l, l),
                N2 = n2, L2 = l2, M2 = Value(M2Box, _applied.M2, -l2, l2),
                Basis = (QuantumOrbitalBasis)Math.Max(0, BasisBox.SelectedIndex),
                Superposition = Mixing,
                Extent = ReadRealOrPrevious(ExtentBox, _applied.Extent),
                Size = new[] { 64, 96, 128, 192 }[Math.Max(0, SizeBox.SelectedIndex)],
                Level = LevelSlider.Value,
                Mix = MixSlider.Value,
                Phase = PhaseSlider.Value,
                CutAxis = Math.Max(0, CutBox.SelectedIndex),
                CutPosition = CutPositionSlider.Value
            };
            s.Validate(); _applied = s; return s;
        }
        finally { _loading = loading; }
    }
    public void Load(QuantumOrbitalSettings? settings)
    {
        var s = settings is null ? new() : settings with { }; s.Validate();
        _loading = true;
        try
        {
            _applied = s; BasisBox.SelectedIndex = (int)s.Basis; SuperpositionBox.IsChecked = s.Superposition;
            SizeBox.SelectedIndex = Array.IndexOf(new[] { 64, 96, 128, 192 }, s.Size); CutBox.SelectedIndex = s.CutAxis;
            Text(NBox, s.N); Text(LBox, s.L); Text(MBox, s.M);
            Text(N2Box, s.N2); Text(L2Box, s.L2); Text(M2Box, s.M2); Text(ExtentBox, s.Extent);
            MixSlider.Value = s.Mix; Text(MixBox, s.Mix); PhaseSlider.Value = s.Phase; Text(PhaseBox, s.Phase);
            LevelSlider.Value = s.Level; Text(LevelBox, s.Level); CutPositionSlider.Value = s.CutPosition; Text(CutPositionBox, s.CutPosition);
            UpdateControls();
        }
        finally { _loading = false; }
    }
    private void UpdateControls()
    {
        SecondPanel.IsEnabled = Mixing;
        CutPositionSlider.IsEnabled = CutPositionBox.IsEnabled = CutBox.SelectedIndex > 0;
        int n = Value(NBox, _applied.N, 1, 8), l = Value(LBox, _applied.L, 0, n - 1);
        SummaryText.Text = $"Радиальных узлов: {n - l - 1}. " +
            (BasisBox.SelectedIndex == 0 ? $"Угловых узлов вещественной орбитали: {l}. " : "Азимутальная фаза комплексной орбитали: mφ. ") +
            "Единица длины a₀ — боровский радиус. Ось квантования — Z.";
    }
    private void OnChanged(object sender, EventArgs e)
    {
        if (_loading || SummaryText is null) return;
        UpdateControls(); SettingsChanged?.Invoke(this, EventArgs.Empty);
    }
    private void FitClicked(object sender, RoutedEventArgs e)
    {
        NumericInput.CommitAll(this); var s = Capture();
        int n = s.Superposition ? Math.Max(s.N, s.N2) : s.N;
        Text(ExtentBox, Math.Clamp(3 * n * n, 2, 256));
    }
}
