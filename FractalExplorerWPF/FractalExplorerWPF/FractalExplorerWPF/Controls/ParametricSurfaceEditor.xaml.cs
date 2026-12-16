using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using static FractalExplorerWPF.Controls.ParametricFields;
using FractalExplorerWPF.Models;

namespace FractalExplorerWPF.Controls;

public partial class ParametricSurfaceEditor : UserControl
{
    private readonly TextBox[] _longitude, _latitude, _coefficients, _domain, _segments;
    private readonly TextBox _gridLines;
    private readonly TextBox[] _formulas;
    private int _usedCoefficients;
    private bool _loading = true;
    private ParametricSurfaceSettings _saved = new();
    private bool UsesEquations => FamilyBox.SelectedIndex == (int)ParametricSurfaceFamily.Equations;
    private bool Linked => LinkBox.IsChecked == true;
    private bool ShowsGrid => GridBox.IsChecked == true;
    private readonly ParametricFields _fields;

    public event EventHandler? SettingsChanged;

    public ParametricSurfaceEditor()
    {
        InitializeComponent();
        _fields = new(this, RaiseChanged);
        _formulas = [XBox, YBox, ZBox];
        _longitude = _fields.CreateProfileFields(LongitudePanel, "Долгота", _saved.Longitude, () => !UsesEquations);
        _latitude = _fields.CreateProfileFields(LatitudePanel, "Широта", _saved.Latitude, () => !UsesEquations && !Linked);
        _coefficients = new[] { _saved.A, _saved.B, _saved.C }.Select((value, i) =>
            _fields.AddField(CoefficientsPanel, $"{(char)('a' + i)}", value, -ParametricSurfaceSettings.CoefficientLimit,
                ParametricSurfaceSettings.CoefficientLimit, () => UsesEquations && UsesCoefficient(i), slider: true)).ToArray();
        _domain =
        [
            DomainField("u от", _saved.Domain.UMin), DomainField("u до", _saved.Domain.UMax),
            DomainField("v от", _saved.Domain.VMin), DomainField("v до", _saved.Domain.VMax)
        ];
        RegisterDomainPair(_domain[0], _domain[1]);
        RegisterDomainPair(_domain[2], _domain[3]);
        _segments =
        [
            _fields.AddField(MeshPanel, "Разбиение u", _saved.USegments, ParametricSurfaceSettings.MinSegments, ParametricSurfaceSettings.MaxSegments, integer: true),
            _fields.AddField(MeshPanel, "Разбиение v", _saved.VSegments, ParametricSurfaceSettings.MinSegments, ParametricSurfaceSettings.MaxSegments, integer: true)
        ];
        _gridLines = _fields.AddField(GridPanel, "Делений вдоль каждой оси", _saved.GridLines,
            ParametricSurfaceSettings.MinGridLines, ParametricSurfaceSettings.MaxGridLines, () => ShowsGrid, integer: true);
        Load(_saved);
    }

    private TextBox DomainField(string title, double value) => _fields.AddField(DomainPanel, title, value,
        -ParametricDomain.Limit, ParametricDomain.Limit, () => UsesEquations);

    private void RegisterDomainPair(TextBox lower, TextBox upper) =>
        NumericInput.Pair(this, lower, upper, (min, max) =>
            NumericInput.TryReadReal(min, out double low) && NumericInput.TryReadReal(max, out double high) &&
            high - low >= ParametricDomain.MinimumSpan,
            "Верхняя граница должна быть больше нижней хотя бы на 0.00001.");

    public void Load(ParametricSurfaceSettings settings)
    {
        settings.Validate();
        _loading = true;
        try
        {
            var defaults = new ParametricSurfaceSettings();
            _saved = settings with
            {
                Longitude = settings.Longitude ?? defaults.Longitude, Latitude = settings.Latitude ?? defaults.Latitude,
                Domain = settings.Domain ?? defaults.Domain, Equations = settings.Equations ?? defaults.Equations
            };
            WriteProfile(_longitude, _saved.Longitude);
            WriteProfile(_latitude, _saved.Latitude);
            WriteMany(_coefficients, _saved.A, _saved.B, _saved.C);
            var domain = _saved.Domain;
            WriteMany(_domain, domain.UMin, domain.UMax, domain.VMin, domain.VMax);
            WriteMany(_segments, _saved.USegments, _saved.VSegments);
            Write(_gridLines, Math.Clamp(_saved.GridLines, ParametricSurfaceSettings.MinGridLines, ParametricSurfaceSettings.MaxGridLines));
            LinkBox.IsChecked = _saved.LinkProfiles;
            FitBox.IsChecked = _saved.Fit;
            GridBox.IsChecked = _saved.ShowGrid;
            FamilyBox.SelectedIndex = (int)_saved.Family;
            LoadDraft();
            SetDomainStatus("");
            ShowMeshStatus("");
        }
        finally { _loading = false; }
        Refresh();
    }

    public ParametricSurfaceSettings Capture()
    {
        NumericInput.Prepare(this);
        ParametricDomain domain = UsesEquations ? ReadDomain() : ReadOrPrevious(ReadDomainBounds, _saved.Domain);
        var state = _saved with
        {
            Family = UsesEquations ? ParametricSurfaceFamily.Equations : ParametricSurfaceFamily.Superformula,
            Longitude = UsesEquations ? ReadOrPrevious(() => ReadProfile(_longitude), _saved.Longitude) : ReadProfile(_longitude),
            Latitude = UsesEquations || Linked ? ReadOrPrevious(() => ReadProfile(_latitude), _saved.Latitude) : ReadProfile(_latitude),
            LinkProfiles = Linked, Domain = domain,
            A = ReadCoefficient(0, _saved.A), B = ReadCoefficient(1, _saved.B), C = ReadCoefficient(2, _saved.C),
            USegments = ReadInt(_segments[0], ParametricSurfaceSettings.MinSegments, ParametricSurfaceSettings.MaxSegments),
            VSegments = ReadInt(_segments[1], ParametricSurfaceSettings.MinSegments, ParametricSurfaceSettings.MaxSegments),
            Fit = FitBox.IsChecked == true, ShowGrid = ShowsGrid,
            GridLines = ShowsGrid ? ReadGridLines() : ReadOrPrevious(ReadGridLines, _saved.GridLines)
        };
        state.Validate();
        _saved = state;
        return state;

        int ReadGridLines() => ReadInt(_gridLines, ParametricSurfaceSettings.MinGridLines, ParametricSurfaceSettings.MaxGridLines);
    }

    private ParametricDomain ReadDomain()
    {
        try
        {
            var domain = ReadDomainBounds();
            SetDomainStatus("");
            return domain;
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException)
        {
            DomainExpander.IsExpanded = true;
            SetDomainStatus(error.Message);
            throw;
        }
    }

    private ParametricDomain ReadDomainBounds()
    {
        var domain = new ParametricDomain(ReadBound(0), ReadBound(1), ReadBound(2), ReadBound(3));
        domain.Validate();
        return domain;

        double ReadBound(int i) => Read(_domain[i], -ParametricDomain.Limit, ParametricDomain.Limit);
    }

    private void SetDomainStatus(string message)
    {
        DomainStatus.Text = message;
        DomainStatus.Visibility = message.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private double ReadCoefficient(int index, double previous)
    {
        return UsesEquations && UsesCoefficient(index) ? ReadValue() : ReadOrPrevious(ReadValue, previous);
        double ReadValue() => Read(_coefficients[index], -ParametricSurfaceSettings.CoefficientLimit, ParametricSurfaceSettings.CoefficientLimit);
    }

    private static T ReadOrPrevious<T>(Func<T> read, T previous)
    {
        try { return read(); }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException) { return previous; }
    }

    private void OnFamilyChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        Refresh();
        RaiseChanged();
    }

    private void OnViewChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        Refresh();
        RaiseChanged();
    }

    private void Refresh()
    {
        SuperPanel.Visibility = UsesEquations ? Visibility.Collapsed : Visibility.Visible;
        EquationsPanel.Visibility = UsesEquations ? Visibility.Visible : Visibility.Collapsed;
        LatitudeExpander.Visibility = Linked ? Visibility.Collapsed : Visibility.Visible;
        GridPanel.Visibility = ShowsGrid ? Visibility.Visible : Visibility.Collapsed;
        CoefficientsExpander.Visibility = _usedCoefficients == 0 ? Visibility.Collapsed : Visibility.Visible;
        for (int i = 0; i < _coefficients.Length; i++)
            ((FrameworkElement)((FrameworkElement)_coefficients[i].Parent).Parent).Visibility =
                UsesCoefficient(i) ? Visibility.Visible : Visibility.Collapsed;
        RefreshDraftStatus();
    }

    private bool UsesCoefficient(int i) => (_usedCoefficients & (1 << i)) != 0;

    private void LoadDraft()
    {
        XBox.Text = _saved.Equations.X;
        YBox.Text = _saved.Equations.Y;
        ZBox.Text = _saved.Equations.Z;
        foreach (var box in _formulas) NumericInput.ShowIssue(box, "");
        try { SetUsedCoefficients(_saved.Equations.Compile()); }
        catch (ArgumentException) when (!UsesEquations) { _usedCoefficients = 0; }
    }

    private void SetUsedCoefficients(Core.NewtonMath.CompiledRealSpaceExpression[] formulas)
    {
        _usedCoefficients = 0;
        for (int i = 0; i < 3; i++)
            if (formulas.Any(f => f.UsesParameter((char)('a' + i)))) _usedCoefficients |= 1 << i;
    }

    private void OnDraftChanged(object sender, TextChangedEventArgs e)
    {
        if (_loading) return;
        NumericInput.ShowIssue((TextBox)sender, "");
        RefreshDraftStatus();
    }

    private ParametricEquations Draft() => new(XBox.Text.Trim(), YBox.Text.Trim(), ZBox.Text.Trim());

    private void RefreshDraftStatus()
    {
        bool changed = Draft() != _saved.Equations;
        ApplyButton.IsEnabled = RevertButton.IsEnabled = changed;
        FormulaStatus.Text = changed
            ? "Есть черновик. Кадр и сохранения используют применённые формулы."
            : "Формулы применены. Активные коэффициенты и границы обновляют форму автоматически.";
    }

    private void ApplyClicked(object sender, RoutedEventArgs e) => ApplyDraft();

    private void OnPreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (UsesEquations && e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control && ApplyButton.IsEnabled)
        {
            ApplyDraft();
            e.Handled = true;
        }
    }

    private void ApplyDraft()
    {
        NumericInput.CommitAll(this);
        try { ReadDomain(); }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException)
        {
            FormulaStatus.Text = error.Message;
            return;
        }

        var draft = Draft();
        var compiled = new Core.NewtonMath.CompiledRealSpaceExpression[3];
        string[] text = [draft.X, draft.Y, draft.Z];
        for (int i = 0; i < text.Length; i++)
        {
            try { compiled[i] = ParametricEquations.CompileAxis(text[i], "xyz"[i].ToString()); }
            catch (ArgumentException error)
            {
                NumericInput.ShowIssue(_formulas[i], error.Message);
                FormulaStatus.Text = error.Message;
                _formulas[i].Focus();
                return;
            }
        }
        _saved = _saved with { Equations = draft };
        SetUsedCoefficients(compiled);
        foreach (var box in _formulas) NumericInput.ShowIssue(box, "");
        Refresh();
        RaiseChanged();
    }

    private void RevertClicked(object sender, RoutedEventArgs e)
    {
        _loading = true;
        try { LoadDraft(); }
        finally { _loading = false; }
        Refresh();
    }

    private void PeriodicDomainClicked(object sender, RoutedEventArgs e) => SetDomain(new(0, 2 * Math.PI, 0, 2 * Math.PI));
    private void SphericalDomainClicked(object sender, RoutedEventArgs e) => SetDomain(new());
    private void SquareDomainClicked(object sender, RoutedEventArgs e) => SetDomain(new(-1, 1, -1, 1));

    private void SetDomain(ParametricDomain domain) =>
        SetValues(_domain, domain.UMin, domain.UMax, domain.VMin, domain.VMax);

    private void CoarseMeshClicked(object sender, RoutedEventArgs e) => SetValues(_segments, 48, 32);
    private void DefaultMeshClicked(object sender, RoutedEventArgs e) => SetValues(_segments, 112, 72);
    private void FineMeshClicked(object sender, RoutedEventArgs e) => SetValues(_segments, 192, 144);

    private void SetValues(TextBox[] boxes, params double[] values)
    {
        NumericInput.CommitAll(this);
        _loading = true;
        try { WriteMany(boxes, values); }
        finally { _loading = false; }
        RaiseChanged();
    }

    private void ResetProfiles(object sender, RoutedEventArgs e)
    {
        var defaults = new ParametricSurfaceSettings();
        ChangeProfiles(defaults.Longitude, defaults.Latitude, false);
    }

    private void RandomizeProfiles(object sender, RoutedEventArgs e)
    {
        ChangeProfiles(RandomProfile(11), RandomProfile(7), Linked);
    }

    private void ChangeProfiles(SuperformulaProfile longitude, SuperformulaProfile latitude, bool link)
    {
        NumericInput.CommitAll(this);
        _loading = true;
        try
        {
            WriteProfile(_longitude, longitude);
            if (!link) WriteProfile(_latitude, latitude);
            LinkBox.IsChecked = link;
        }
        finally { _loading = false; }
        Refresh();
        RaiseChanged();
    }

    internal void ShowMeshStatus(string message)
    {
        MeshStatus.Text = message;
        MeshStatus.Visibility = message.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void RaiseChanged()
    {
        if (!_loading) SettingsChanged?.Invoke(this, EventArgs.Empty);
    }
}
