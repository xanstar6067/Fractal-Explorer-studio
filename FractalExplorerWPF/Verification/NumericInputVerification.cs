using System.Globalization;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Data;
using FractalExplorerWPF.Controls;
using FractalExplorerWPF.Core.Graphs;
using FractalExplorerWPF.Core.NewtonMath;
using FractalExplorerWPF.Core.Rendering3D;
using FractalExplorerWPF.Models;
using FractalExplorerWPF.Infrastructure;
using FractalExplorerWPF.Theming;
using FractalExplorerWPF.Views;

internal static partial class Program
{
    private static async Task VerifyNumericInputAsync()
    {
        Application.Current.Resources.MergedDictionaries.Add(new ResourceDictionary
        { Source = new Uri("/FractalExplorerWPF;component/Theming/ThemeStyles.xaml", UriKind.Relative) });
        ThemeManager.Initialize(Application.Current);
        VerifyRecentModeNumericInput();
        await VerifyDecemberNumericInputAsync();
        VerifyDependentNumericInput();
        void Require(bool condition, string message) { if (!condition) throw new Exception(message); }
        var scope = new StackPanel();
        var count = new TextBox { Text = "500" };
        var exact = new TextBox { Text = "0.1234567890123456789012345678" };
        var zoom = new TextBox { Text = "1" };
        var lower = new TextBox { Text = "-2" };
        var upper = new TextBox { Text = "2" };
        NumericInput.Integer(scope, count, "Итерации", 50, 2000000);
        NumericInput.Decimal(scope, exact, "C", -10, 10);
        NumericInput.Zoom(scope, zoom, FloatExp.FromDouble(1e-6), FloatExp.Pow10(1000));
        var preciseZoom = FloatExp.FromDouble(1.2345678912345) * FloatExp.Pow10(750);
        var originalZoom = preciseZoom;
        var preciseZoomBox = new TextBox { Text = FractalExplorerWPF.Infrastructure.Serialization.FloatExpJsonConverter.ToDisplay(preciseZoom) };
        NumericInput.Zoom(scope, preciseZoomBox, FloatExp.FromDouble(1e-6), FloatExp.Pow10(1000), () => preciseZoom);
        preciseZoomBox.TextChanged += (_, _) =>
        {
            if (FloatExp.TryParse(preciseZoomBox.Text, out var value) && value.IsFinite && value.Sign > 0) preciseZoom = value;
        };
        preciseZoomBox.Text = "abc"; NumericInput.Commit(preciseZoomBox);
        Require(Math.Abs((preciseZoom / originalZoom).ToDouble() - 1) < 1e-14,
            "Deep zoom fallback used the rounded display instead of the applied mantissa.");
        NumericInput.Real(scope, lower, "Нижняя", -100, 100);
        NumericInput.Real(scope, upper, "Верхняя", -100, 100);
        lower.Text = "-1e500"; NumericInput.Commit(lower);
        Require(lower.Text == "-100" && NumericInput.GetHasNotice(lower), "A numeric double overflow must clamp to the lower bound.");
        lower.Text = "-2";
        exact.Text = "1e500"; NumericInput.Commit(exact);
        Require(exact.Text == "10", "A numeric decimal overflow must clamp to the upper bound.");
        exact.Text = "0.1234567890123456789012345678";
        count.Text = "1e50"; NumericInput.Commit(count);
        Require(count.Text == "2000000", "A numeric overflow in an integer field must clamp even with scientific notation.");
        count.Text = "500";
        NumericInput.OrderedPair(scope, lower, upper);
        var slider = new Slider { Minimum = .1, Maximum = 5, Value = 1 };
        var sliderBox = new TextBox();
        sliderBox.SetBinding(TextBox.TextProperty, new Binding("Value")
        { Source = slider, Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
        NumericInput.SetUseSliderBounds(sliderBox, true);
        sliderBox.GetBindingExpression(TextBox.TextProperty)!.UpdateTarget();
        sliderBox.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
        Require(NumericInput.IsRegistered(sliderBox), "Direct slider binding did not declare numeric bounds.");
        sliderBox.Text = "abc"; NumericInput.Commit(sliderBox);
        Require(slider.Value == 1 && !Validation.GetHasError(sliderBox), "Bound field did not restore the slider/clear its binding error.");
        var preciseSlider = new Slider { Minimum = .1, Maximum = 5, Value = 1.2345678912345 };
        var preciseBox = new TextBox();
        preciseBox.SetBinding(TextBox.TextProperty, new Binding("Value")
        { Source = preciseSlider, Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.Explicit, StringFormat = "F2" });
        NumericInput.SetUseSliderBounds(preciseBox, true);
        preciseBox.GetBindingExpression(TextBox.TextProperty)!.UpdateTarget();
        preciseBox.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
        NumericInput.Prepare(preciseBox);
        Require(preciseSlider.Value == 1.2345678912345, "Automatic capture rounded a slider through its displayed text.");
        preciseBox.Text = "abc"; NumericInput.Commit(preciseBox);
        Require(preciseSlider.Value == 1.2345678912345, "Restoring a formatted binding lost the applied precision.");
        preciseBox.Text = "2"; NumericInput.Commit(preciseBox);
        Require(preciseSlider.Value == 2, "Enter/apply did not update an explicit binding with a valid draft.");
        preciseSlider.Maximum = .75;
        preciseBox.Text = "1";
        Require(!NumericInput.IsValid(preciseBox), "Slider limits were captured once instead of following the current domain.");
        NumericInput.Commit(preciseBox);
        Require(preciseSlider.Value == .75, "Changed slider bounds were not used for correction.");
        var nestedEditor = new UserControl();
        var nestedPanel = new StackPanel();
        nestedEditor.Content = nestedPanel;
        var nestedBox = new TextBox();
        nestedPanel.Children.Add(nestedBox);
        nestedBox.SetBinding(TextBox.TextProperty, new Binding("Value")
        { Source = slider, Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.Explicit });
        NumericInput.SetUseSliderBounds(nestedBox, true);
        nestedBox.GetBindingExpression(TextBox.TextProperty)!.UpdateTarget();
        nestedBox.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
        nestedBox.Text = "abc"; NumericInput.CommitAll(nestedEditor);
        Require(nestedBox.Text == "1" && slider.Value == 1 && NumericInput.GetHasNotice(nestedBox),
            "An editor's apply command did not complete its automatically registered slider field.");
        var conditionalScope = new StackPanel();
        var inactiveMinimum = new TextBox { Text = "0" };
        var inactiveMaximum = new TextBox { Text = "1" };
        bool pairActive = false;
        NumericInput.Real(conditionalScope, inactiveMinimum, "Минимум", 0, 10);
        NumericInput.Real(conditionalScope, inactiveMaximum, "Максимум", 0, 10);
        NumericInput.Pair(conditionalScope, inactiveMinimum, inactiveMaximum,
            (a, b) => double.Parse(a, CultureInfo.InvariantCulture) < double.Parse(b, CultureInfo.InvariantCulture),
            "Минимум меньше максимума.", () => pairActive);
        inactiveMinimum.Text = "2"; NumericInput.CommitAll(conditionalScope);
        Require(inactiveMinimum.Text == "2", "Inactive group modified the active parameters.");
        pairActive = true; NumericInput.CommitAll(conditionalScope);
        Require(inactiveMinimum.Text == "0" && inactiveMaximum.Text == "1", "Activating a group did not restore its last valid pair.");
        var reactiveScope = new StackPanel();
        var reactiveBox = new TextBox { Text = "3" };
        reactiveBox.TextChanged += (_, _) => NumericInput.Prepare(reactiveScope);
        NumericInput.Integer(reactiveScope, reactiveBox, "Порядок полюса", 1, 12);
        reactiveBox.Text = "2.5";
        Require(reactiveBox.Text == "3" && NumericInput.GetHasNotice(reactiveBox),
            "A synchronous capture in TextChanged erased the correction feedback.");
        reactiveBox.Text = "4";
        Require(!NumericInput.GetHasNotice(reactiveBox), "Editing a corrected field did not clear its old feedback.");
        foreach (string culture in new[] { "ru-RU", "en-US" })
        {
            var previous = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
                lower.Text = "-0,5"; NumericInput.Commit(lower);
                Require(lower.Text == "-0.5", "Decimal comma is not accepted in both cultures.");
                lower.Text = "-2";
                foreach (string draft in new[] { "-", "", "1e-", "abc", "NaN", "Infinity", "1e309" })
                {
                    zoom.Text = draft;
                    Require(zoom.Text == draft, "Draft was rewritten before completion.");
                    NumericInput.Commit(zoom);
                    Require(FloatExp.TryParse(zoom.Text, out var z) && z.IsFinite && z.Sign > 0, "Invalid zoom after commit.");
                }
                zoom.Text = "1e1000"; NumericInput.Commit(zoom);
                Require(zoom.Text == "1e1000", "Deep zoom was rounded or overflowed.");
                string digits = exact.Text; NumericInput.Commit(exact);
                Require(exact.Text == digits, "Exact coordinate digits changed.");
                count.Text = "0";
                count.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, count, null)
                { RoutedEvent = Keyboard.LostKeyboardFocusEvent });
                Require(count.Text == "50" && NumericInput.GetMessage(count).Length > 0, "Blur did not clamp/explain.");
                count.Text = "999999999999999999999999"; NumericInput.Commit(count);
                Require(count.Text == "2000000", "Integer overflow did not clamp.");
                count.Text = "abc"; NumericInput.Commit(count);
                Require(count.Text == "2000000", "Last valid value was lost.");
                lower.Text = "4"; NumericInput.CommitAll(scope);
                Require(lower.Text == "-2" && upper.Text == "2", "Invalid pair was not restored together.");
            }
            finally { CultureInfo.CurrentCulture = previous; }
        }

        var factories = new List<Func<Window>>
        {
            () => new MandelbrotWindow(MandelbrotVariant.Mandelbrot), () => new NewtonPoolsWindow(),
            () => new CollatzWindow(), () => new NovaWindow(NovaVariant.Julia), () => new PhoenixWindow(),
            () => new DomainColoringWindow(), () => new BuddhabrotWindow(), () => new SerpinskyWindow(),
            () => new ApollonianWindow(), () => new IfsWindow(), () => new FlameWindow(),
            () => new DlaWindow(), () => new InverseCollatzTreeWindow(), () => new McMullenWindow(),
            () => new TranscendentalJuliaWindow()
        };
        foreach (var kind in Enum.GetValues<BasinExplorerKind>()) factories.Add(() => new BasinExplorerWindow(kind));
        foreach (var kind in Enum.GetValues<MathematicalLaboratoryKind>()) factories.Add(() => new MathematicalLaboratoryWindow(kind));
        foreach (var kind in Enum.GetValues<Fractal3DKind>()) factories.Add(() => new Fractal3DWindow(kind));
        foreach (var kind in Enum.GetValues<DynamicSystemKind>()) factories.Add(() => new DynamicSystemWindow(kind));
        foreach (var variant in Enum.GetValues<MandelbrotVariant>())
            if (variant != MandelbrotVariant.Mandelbrot) factories.Add(() => new MandelbrotWindow(variant));
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        int fields = 0;
        var unregisteredSpinners = new SortedSet<string>();
        foreach (var factory in factories)
        {
            using var cleanup = new NumericWindowCleanup(factory());
            Window window = cleanup.Window;
            var capture = window.GetType().GetMethod(window is Fractal3DWindow ? "CaptureViewFields" : "CaptureState", flags)!;
            try
            {
                PrepareWindowForCapture(window);
                capture.Invoke(window, ["numeric-input"]);
                var boxes = new HashSet<TextBox>();
                var visibleBoxes = new HashSet<TextBox>();
                foreach (var field in window.GetType().GetFields(flags))
                    if (field.GetValue(window) is TextBox box) boxes.Add(box);
                void Collect(DependencyObject parent, bool panelVisible)
                {
                    if (parent is UIElement { Visibility: not Visibility.Visible } && parent != window)
                        panelVisible = false;
                    if (parent is TextBox text)
                    {
                        boxes.Add(text);
                        if (panelVisible) visibleBoxes.Add(text);
                    }
                    foreach (object child in LogicalTreeHelper.GetChildren(parent))
                        if (child is DependencyObject node) Collect(node, panelVisible);
                }
                Collect(window, panelVisible: true);
                foreach (TextBox box in boxes)
                {
                    if (visibleBoxes.Contains(box) && !box.IsReadOnly && NumericSpinner.GetIsEnabled(box) && !NumericInput.IsRegistered(box))
                    {
                        if (NumericInput.GetUseSliderBounds(box))
                            box.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
                        if (!NumericInput.IsRegistered(box)) unregisteredSpinners.Add($"{window.GetType().Name}.{box.Name}");
                    }
                    if (!NumericInput.IsRegistered(box) || box.IsReadOnly) continue;
                    string original = box.Text;
                    foreach (string bad in new[] { "abc", "NaN", "Infinity" })
                    {
                        box.Text = bad;
                        NumericInput.CommitAll(window);
                        Require(NumericInput.IsValid(box), $"{window.GetType().Name}.{box.Name} still invalid: {box.Text}");
                        PrepareWindowForCapture(window);
                        capture.Invoke(window, ["numeric-input"]);
                    }
                    box.Text = original; fields++;
                }
            }
            catch (TargetInvocationException e) { throw new Exception(window.GetType().Name, e.InnerException); }
        }
        Require(unregisteredSpinners.Count == 0, $"Spinners without numeric input rules: {string.Join(", ", unregisteredSpinners)}.");
        foreach (var (factory, field, bad, expected) in new (Func<Window>, string, string, string)[]
        {
            (() => new NewtonPoolsWindow(), "IterationsBox", "0", "1"),
            (() => new ApollonianWindow(), "DepthBox", "0", "1"),
            (() => new CollatzWindow(), "MaximumPeriodBox", "0", "1"),
            (() => new PhoenixWindow(), "OrbitTrapRadiusBox", "-1", "0"),
            (() => new DlaWindow(), "GridSizeBox", "202", "203")
        })
        {
            using var cleanup = new NumericWindowCleanup(factory());
            var box = (TextBox)cleanup.Window.FindName(field);
            box.Text = bad;
            PrepareWindowForCapture(cleanup.Window);
            cleanup.Window.GetType().GetMethod("CaptureState", flags)!.Invoke(cleanup.Window, ["numeric-input"]);
            Require(box.Text == expected, $"{field}: expected {expected}, got {box.Text}");
        }
        using (var cleanup = new NumericWindowCleanup(new MathematicalLaboratoryWindow(MathematicalLaboratoryKind.Rauzy)))
        {
            ((ComboBox)cleanup.Window.FindName("ModeBox")).SelectedIndex = 0;
            var box = (TextBox)cleanup.Window.FindName("TertiaryBox"); box.Text = "abc";
            PrepareWindowForCapture(cleanup.Window);
            cleanup.Window.GetType().GetMethod("CaptureState", flags)!.Invoke(cleanup.Window, ["numeric-input"]);
            Require(!box.IsEnabled && NumericInput.IsValid(box), "Disabled Rauzy field still blocks capture.");
        }
        // The original symptom: a bad numeric value must not finish before starting a new render.
        using (var cleanup = new NumericWindowCleanup(new MandelbrotWindow(MandelbrotVariant.Mandelbrot)))
        {
            var window = cleanup.Window;
            var iterations = (TextBox)window.FindName("IterationsBox");
            var ambient = (TextBox)window.FindName("DistanceAmbientBox");
            var image = (Image)window.FindName("StablePreviewImage");
            var old = System.Windows.Media.Imaging.BitmapSource.Create(1, 1, 96, 96,
                System.Windows.Media.PixelFormats.Bgra32, null, new byte[4], 4);
            image.Source = old;
            iterations.Text = "0"; ambient.Text = "2";
            NumericInput.CommitAll(window);
            await (Task)window.GetType().GetMethod("RenderPreviewAsync", flags)!.Invoke(window, null)!;
            Require(iterations.Text == "50" && ambient.Text == "1", "Build did not correct active/hidden fields.");
            Require(image.Source is not null && !ReferenceEquals(image.Source, old), "New render did not publish a frame after correction.");
        }
        // Apply must read the completed matrix instead of silently passing the cached values.
        foreach (Window editor in new Window[]
        {
            new IfsTransformEditorWindow([new IfsAffineTransform { A = .5, E = .5, Probability = 1 }]),
            new FlameTransformEditorWindow(FlameState.CreateDefaults())
        })
        {
            using var cleanup = new NumericWindowCleanup(editor);
            var box = (TextBox)editor.FindName("ABox");
            box.Text = "NaN";
            editor.GetType().GetMethod("Commit", flags)!.Invoke(editor, null);
            Require(NumericInput.IsValid(box), "Matrix apply retained a nonfinite draft.");
        }
        using (var cleanup = new NumericWindowCleanup(new BuddhabrotPaletteWindow(new BuddhabrotPaletteManager())))
        {
            var editor = cleanup.Window;
            editor.GetType().GetMethod("Copy_OnClick", flags)!.Invoke(editor, [editor, new RoutedEventArgs()]);
            var gamma = (TextBox)editor.FindName("GammaBox");
            gamma.Text = "0";
            Require((bool)editor.GetType().GetMethod("SaveEdits", flags)!.Invoke(editor, null)! && gamma.Text == "0.1",
                "Palette apply still silently rejects the numeric draft.");
        }
        using (var cleanup = new NumericWindowCleanup(new GrayScottWindow()))
        {
            var minimum = (TextBox)cleanup.Window.FindName("RangeMinimumBox");
            var maximum = (TextBox)cleanup.Window.FindName("RangeMaximumBox");
            string a = minimum.Text, b = maximum.Text;
            minimum.Text = maximum.Text;
            NumericInput.CommitAll(cleanup.Window);
            Require(minimum.Text == a && maximum.Text == b, "Gray–Scott did not restore the color range pair.");
        }
        using (var cleanup = new NumericWindowCleanup(new DomainColoringWindow()))
        {
            var formula = (TextBox)cleanup.Window.FindName("FormulaBox");
            formula.Text = "z^";
            await (Task)cleanup.Window.GetType().GetMethod("RenderPreviewAsync", flags)!.Invoke(cleanup.Window, null)!;
            Require(formula.Text == "z^" && NumericInput.GetHasNotice(formula), "A formula error must identify the field without guessing a replacement.");
            formula.Text = "z";
            await (Task)cleanup.Window.GetType().GetMethod("RenderPreviewAsync", flags)!.Invoke(cleanup.Window, null)!;
            Require(!NumericInput.GetHasNotice(formula), "Correcting the formula did not clear its field feedback.");
        }
        using (var cleanup = new NumericWindowCleanup(new DynamicSystemWindow(DynamicSystemKind.Lyapunov)))
        {
            var boxes = (Dictionary<string, TextBox>)cleanup.Window.GetType().GetField("_boxes", flags)!.GetValue(cleanup.Window)!;
            boxes["Pattern"].Text = "xyz";
            bool rejected = false;
            try { cleanup.Window.GetType().GetMethod("CaptureState", flags)!.Invoke(cleanup.Window, ["pattern"]); }
            catch (TargetInvocationException e) when (e.InnerException is InvalidOperationException) { rejected = true; }
            Require(rejected && NumericInput.GetHasNotice(boxes["Pattern"]), "Pattern errors must identify the field.");
        }
        foreach (Window window in new Window[] { new TuringWindow(), new SnowCrystalWindow(), new SandpileWindow(), new LSystemWindow(),
            new JuliaConstantPickerWindow(MandelbrotVariant.Mandelbrot, 0, 0),
            new Fractal3DConstantPickerWindow(Fractal3DCatalog.CreateDefaultState(Fractal3DKind.Juliabulb)),
            new PhoenixParameterExplorerWindow(new PhoenixState()),
            new MandelbrotPaletteWindow(new MandelbrotPaletteManager()), new GrayScottPaletteWindow(new GrayScottPaletteManager()),
            new DomainColoringPaletteWindow(new DomainColoringPaletteManager()), new InverseCollatzPaletteWindow(new InverseCollatzPaletteManager()),
            new Fractal3DPaletteWindow(new Fractal3DPaletteManager(), Fractal3DPalettes.Classic()) })
        {
            using var cleanup = new NumericWindowCleanup(window);
            foreach (var field in window.GetType().GetFields(flags))
            {
                if (field.GetValue(window) is not TextBox box || !NumericInput.IsRegistered(box)) continue;
                box.Text = "NaN";
                NumericInput.CommitAll(window);
                Require(NumericInput.IsValid(box), $"{window.GetType().Name}.{box.Name} did not restore its numeric draft.");
            }
        }
        Console.WriteLine($"PASS (numeric-input): drafts, blur, cultures, clamping, fallback, exact decimals, 1e1000, pairs; {factories.Count} window configurations, {fields} registered fields.");
    }

    private static void VerifyRecentModeNumericInput()
    {
        var previousCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            var porous = new Percolation3DEditor();
            Box(porous, "SizeBox").Text = "14,6";
            Box(porous, "SeedBox").Text = "1e500";
            Box(porous, "ProbabilityBox").Text = "0,45";
            Box(porous, "CutPositionBox").Text = "-0.25";
            NumericInput.CommitAll(porous);
            var medium = porous.Capture();
            Check(medium.Size == 15 && medium.Seed == int.MaxValue && medium.Probability == .45 &&
                  medium.CutPosition == 0 && NumericInput.GetHasNotice(Box(porous, "CutPositionBox")),
                "3D percolation completes size, seed, probability and inactive section input.");

            var parametric = new ParametricSurfaceEditor();
            parametric.Load(new() { Family = ParametricSurfaceFamily.Equations, Domain = new(-1, 1, -2, 2) });
            var domain = ((Panel)parametric.FindName("DomainPanel")).Children.OfType<Panel>()
                .Select(row => row.Children.OfType<TextBox>().Single()).ToArray();
            var mesh = ((Panel)parametric.FindName("MeshPanel")).Children.OfType<Panel>()
                .Select(row => row.Children.OfType<TextBox>().Single()).ToArray();
            domain[0].Text = "12";
            domain[3].Text = "1e500";
            mesh[0].Text = "17,6";
            NumericInput.CommitAll(parametric);
            var surface = parametric.Capture();
            Check(surface.Domain == new ParametricDomain(-1, 1, -2, 100) && surface.USegments == 18 &&
                  NumericInput.GetHasNotice(domain[0]) && NumericInput.GetHasNotice(domain[1]),
                "Parametric domains restore both endpoints of an invalid interval and clamp independent inputs.");

            var orbital = new QuantumOrbitalEditor();
            orbital.Load(new() { N = 4, L = 3, M = -3 });
            var n = Box(orbital, "NBox");
            var l = Box(orbital, "LBox");
            var m = Box(orbital, "MBox");
            n.Text = "7";
            NumericInput.Commit(n);
            l.Text = "6";
            NumericInput.Commit(l);
            n.Text = "";
            Check(NumericInput.IsValid(l) && NumericInput.IsValid(m),
                "A draft in n must not invalidate l or m against the last committed quantum numbers.");
            n.Text = "2,6";
            var level = Box(orbital, "LevelBox");
            level.Text = "0,000005";
            Check(SliderValue(orbital, "LevelSlider") == .000005,
                "A decimal comma updates the orbital density slider without clamping a supported low value.");
            level.Text = "0";
            Check(level.Text == "0" && SliderValue(orbital, "LevelSlider") == .000005,
                "The orbital density slider must not coerce an unfinished input.");
            NumericInput.CommitAll(orbital);
            var wavefunction = orbital.Capture();
            Check(wavefunction.N == 3 && wavefunction.L == 2 && wavefunction.M == -2 &&
                  wavefunction.Level == .000001 && NumericInput.GetHasNotice(level),
                "Quantum numbers and the orbital density floor clamp visibly and reach the model.");

            var polytope = new Polytope4DEditor();
            var xy = Box(polytope, "XYBox");
            xy.Text = "-12,5";
            Check(xy.Text == "-12,5" && SliderValue(polytope, "XYSlider") == -12.5,
                "4D rotation keeps the decimal draft intact and updates the slider.");
            xy.Text = "-1e500";
            Check(SliderValue(polytope, "XYSlider") == -12.5, "An out-of-range draft must not move the 4D rotation slider.");
            Box(polytope, "SpeedBox").Text = "99";
            NumericInput.CommitAll(polytope);
            var body = polytope.Capture();
            Check(body.XY == -180 && body.Speed == 60 && NumericInput.GetHasNotice(xy),
                "4D rotation and animation speed clamp before capture.");

            using var cleanup = new NumericWindowCleanup(new MathematicalLaboratoryWindow(MathematicalLaboratoryKind.Percolation));
            var lab = (MathematicalLaboratoryWindow)cleanup.Window;
            Box(lab, "PrimaryBox").Text = "18,6";
            Box(lab, "TertiaryBox").Text = "-1e500";
            var probability = Box(lab, "ParameterBox");
            probability.Text = "1e500";
            NumericInput.CommitAll(lab);
            var flat = lab.CaptureState("percolation numeric input");
            Check(flat.PrimaryValue == 19 && flat.TertiaryValue == int.MinValue &&
                  flat.Parameter == 1 && NumericInput.GetHasNotice(probability),
                "Critical percolation clamps and captures size, seed and probability.");
        }
        finally { CultureInfo.CurrentCulture = previousCulture; }

        static TextBox Box(FrameworkElement editor, string name) => (TextBox)editor.FindName(name);
        static double SliderValue(FrameworkElement editor, string name) => ((Slider)editor.FindName(name)).Value;
    }

    private static async Task VerifyDecemberNumericInputAsync()
    {
        using (var cleanup = new NumericWindowCleanup(new MathematicalLaboratoryWindow(MathematicalLaboratoryKind.Hofstadter)))
        {
            var lab = (MathematicalLaboratoryWindow)cleanup.Window;
            var denominator = Box(lab, "SecondaryBox");
            var numerator = Box(lab, "TertiaryBox");
            denominator.Text = "7";
            numerator.Text = "1000";
            var state = lab.CaptureState("Hofstadter numeric input");
            Check(state.SecondaryValue == 7 && state.TertiaryValue == 7 && NumericInput.GetHasNotice(numerator),
                "The highlight numerator clamps to the denominator before capture.");
            denominator.Text = "3";
            NumericInput.CommitAll(lab);
            state = RoundTrip(lab.CaptureState("Hofstadter numeric input"));
            Check(state.SecondaryValue == 3 && state.TertiaryValue == 3, "A reduced denominator clamps and saves the dependent numerator.");
        }

        using (var cleanup = new NumericWindowCleanup(new MathematicalLaboratoryWindow(MathematicalLaboratoryKind.DoyleSpirals)))
        {
            var lab = (MathematicalLaboratoryWindow)cleanup.Window;
            Box(lab, "PrimaryBox").Text = "5";
            var arms = Box(lab, "SecondaryBox");
            arms.Text = "1000";
            NumericInput.CommitAll(lab);
            var state = RoundTrip(lab.CaptureState("Doyle numeric input"));
            Check(state.PrimaryValue == 5 && state.SecondaryValue == 2 && NumericInput.GetHasNotice(arms),
                "The edited Doyle count is kept and the dependent arm count clamps before saving.");
        }

        using (var cleanup = new NumericWindowCleanup(new MathematicalLaboratoryWindow(MathematicalLaboratoryKind.Schrodinger2D)))
        {
            var lab = (MathematicalLaboratoryWindow)cleanup.Window;
            var panel = (SchrodingerEditor)lab.FindName("WavePanel");
            Box(lab, "PrimaryBox").Text = "-5";
            Box(lab, "ParameterBox").Text = "9";
            Box(panel, "HeightBox").Text = "-1";
            Box(panel, "StepsPerFrameBox").Text = "9999";
            ((Button)panel.FindName("PlayButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var state = RoundTrip(lab.CaptureState("Schrodinger numeric input"));
            Check(state.Animate && state.PrimaryValue == 3 && state.Parameter == 1.6 &&
                  state.Schrodinger is { Height: 0, StepsPerFrame: SchrodingerSettings.MaxStepsPerFrame },
                "Schrodinger play clamps both panels before capturing and saving the settings.");
        }

        using (var cleanup = new NumericWindowCleanup(new LbmWindow()))
        {
            var lab = (LbmWindow)cleanup.Window;
            var width = Box(lab, "GridSizeBox");
            var resized = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            lab.IsEnabledChanged += (_, e) => { if ((bool)e.NewValue) resized.TrySetResult(); };
            width.Text = "64,9";
            ((Button)lab.FindName("ApplyGridButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await resized.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var state = lab.CaptureState("LBM numeric input");
            var store = new LbmSaveStore();
            var saved = store.Save(state);
            Check(width.Text == "64" && NumericInput.GetHasNotice(width) &&
                  store.LoadSlots().Slots.Single(slot => slot.FilePath == saved.FilePath).State.GridWidth == 64,
                "LBM applies the nearest even grid width and saves the resized flow.");
        }

        var graph = new ForceGraphEditor();
        var families = (ComboBox)graph.FindName("GenFamilyBox");
        var generate = typeof(ForceGraphEditor).GetMethod("GenerateAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        families.SelectedIndex = (int)GraphGeneratorKind.ErdosRenyi;
        Box(graph, "GenInt0").Text = "3";
        var real = Box(graph, "GenReal0");
        real.Text = "2";
        await (Task)generate.Invoke(graph, null)!;
        Check(real.Text == "1" && NumericInput.GetHasNotice(real) &&
              graph.Capture().CustomGraph is { Edges.Length: 3 },
            "The generator clamps probability before creating the graph.");

        families.SelectedIndex = (int)GraphGeneratorKind.Geometric;
        Box(graph, "GenInt0").Text = "2";
        real.Text = "0";
        NumericInput.CommitAll(graph);
        Check(real.Text == "0.001" && NumericInput.GetHasNotice(real), "The geometric generator uses its own positive radius minimum.");

        families.SelectedIndex = (int)GraphGeneratorKind.GeneralizedPetersen;
        Box(graph, "GenInt0").Text = "5";
        var step = Box(graph, "GenInt1");
        step.Text = "400";
        await (Task)generate.Invoke(graph, null)!;
        Check(step.Text == "2" && NumericInput.GetHasNotice(step) &&
              graph.Capture().CustomGraph is { Vertices.Length: 10, Edges.Length: 15 },
            "The generator clamps the star step against the number of vertices before building.");

        static TextBox Box(FrameworkElement scope, string name) => (TextBox)scope.FindName(name);
        static MathematicalLaboratoryState RoundTrip(MathematicalLaboratoryState state)
        {
            var store = new MathematicalLaboratorySaveStore(state.Kind);
            var saved = store.Save(state);
            return store.LoadSlots().Slots.Single(slot => slot.FilePath == saved.FilePath).State;
        }
    }

    private static void VerifyDependentNumericInput()
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        using (var cleanup = new NumericWindowCleanup(new BasinExplorerWindow(BasinExplorerKind.Muller)))
        {
            var window = cleanup.Window;
            Set(window, ("MullerOffsetRealBox", "0"), ("MullerOffsetImaginaryBox", "0"));
            NumericInput.CommitAll(window);
            var state = (BasinExplorerState)window.GetType().GetMethod("ReadState", flags)!.Invoke(window, ["Muller input", true])!;
            Check(state.MullerOffset != System.Numerics.Complex.Zero &&
                NumericInput.GetHasNotice((TextBox)window.FindName("MullerOffsetRealBox")),
                "The basin restores the last usable complex offset before building.");
        }

        using (var cleanup = new NumericWindowCleanup(new DynamicSystemWindow(DynamicSystemKind.Attractors2D, Attractor2DKind.SprottQuadratic)))
        {
            var window = cleanup.Window;
            var fields = (Dictionary<int, TextBox>)window.GetType().GetField("_quadraticBoxes", flags)!.GetValue(window)!;
            fields[0].Text = "900";
            var captured = (DynamicSystemState)window.GetType().GetMethod("CaptureState", flags)!.Invoke(window, ["Sprott input"])!;
            Check(captured.QuadraticCoefficients![0] == 10 && NumericInput.GetHasNotice(fields[0]), "Sprott clamps the coefficient before capturing.");
        }

        using (var cleanup = new NumericWindowCleanup(new DynamicSystemWindow(DynamicSystemKind.Popcorn)))
        {
            var window = cleanup.Window;
            var fields = (Dictionary<string, TextBox>)window.GetType().GetField("_popcornBoxes", flags)!.GetValue(window)!;
            fields["GridSize"].Text = "512";
            fields["OrbitIterations"].Text = "1000";
            var captured = (DynamicSystemState)window.GetType().GetMethod("CaptureState", flags)!.Invoke(window, ["Popcorn input"])!;
            Check(captured.Popcorn.GridSize == 512 && captured.Popcorn.OrbitIterations == 381 &&
                NumericInput.GetHasNotice(fields["OrbitIterations"]), "Popcorn uses the largest orbit that fits the chosen seed grid.");
        }

        using (var cleanup = new NumericWindowCleanup(new MathematicalLaboratoryWindow(MathematicalLaboratoryKind.HyperbolicGeometry)))
        {
            var window = (MathematicalLaboratoryWindow)cleanup.Window;
            ((ComboBox)window.FindName("ModeBox")).SelectedIndex = 3;
            Set(window, ("SecondaryBox", "3"), ("TertiaryBox", "1"));
            var state = window.CaptureState("Hyperbolic input");
            Check(state.SecondaryValue == 3 && state.TertiaryValue == 7, "The hyperbolic tiling clamps q to the minimum for p.");
        }

        using (var cleanup = new NumericWindowCleanup(new MandelbrotWindow(MandelbrotVariant.Hybrid)))
        {
            var window = cleanup.Window;
            var settings = new HybridFormulaSettings
            {
                Steps = [.. Enumerable.Repeat(31, 8).Select(repeats => new HybridFormulaStep { Repeats = repeats }), new()]
            };
            window.GetType().GetMethod("LoadHybridSettings", flags)!.Invoke(window, [settings]);
            var rows = (List<(ComboBox Formula, TextBox Power, TextBox Repeats)>)window.GetType().GetField("_hybridRows", flags)!.GetValue(window)!;
            rows[^1].Repeats.Text = "32";
            NumericInput.CommitAll(window);
            Check(rows[^1].Repeats.Text == "8" && NumericInput.GetHasNotice(rows[^1].Repeats),
                "The hybrid cycle clamps the edited repeat count to the remaining steps.");
        }

        var newton = new Newton3DEditor();
        Set(newton, ("IterationsBox", "16"), ("BoundaryBox", "120"));
        var newtonSettings = newton.Capture();
        Check(newtonSettings.MaxIterations == 16 && newtonSettings.BoundaryIterations == 15,
            "The 3D Newton threshold clamps below the selected iteration count.");

        var honeycomb = new HyperbolicHoneycombEditor();
        honeycomb.Load(new());
        Set(honeycomb, ("ObserverXBox", ".8"), ("ObserverYBox", ".8"));
        Click(honeycomb, "ApplyPosition");
        var observer = honeycomb.Capture();
        Check(Math.Abs(observer.ObserverX - .85 / Math.Sqrt(2)) < 1e-14 && observer.ObserverX == observer.ObserverY &&
            NumericInput.GetHasNotice((TextBox)honeycomb.FindName("ObserverXBox")), "An observer outside the ball is moved to its boundary.");

        var reaction = new TuringReactionEditor();
        reaction.Load(TuringReactionSettings.Default(TuringReactionModel.Brusselator));
        Set(reaction, ("ABox", ".001"), ("BBox", "8"));
        Click(reaction, "Apply_OnClick");
        Check(reaction.Settings.A == .008 && reaction.Settings.B == 8, "Turing applies the nearest admissible activation.");
        reaction.Load(TuringReactionSettings.Default(TuringReactionModel.GiererMeinhardt));
        Set(reaction, ("ABox", "7"), ("BBox", ".01"));
        Click(reaction, "Apply_OnClick");
        Check(Math.Abs(reaction.Settings.A - (Math.Sqrt(10) - .01)) < 1e-14 &&
            reaction.Settings.Equilibrium.V <= 1000, "Turing applies the Gierer–Meinhardt equilibrium bound.");

        using (var cleanup = new NumericWindowCleanup(new Fractal3DWindow(Fractal3DKind.Lyapunov3D)))
        {
            var window = (Fractal3DWindow)cleanup.Window;
            var previous = window.CaptureState("Lyapunov range").Lyapunov;
            Set(window, ("LyapunovMinABox", "50"), ("LyapunovMaxABox", "-1"));
            var current = window.CaptureState("Lyapunov restored range").Lyapunov;
            Check(current.MinA == previous.MinA && current.MaxA == previous.MaxA,
                "Lyapunov restores a usable interval when clamping crosses its bounds.");
        }

        foreach (var window in new Window[] { new GrayScottWindow(), new TuringWindow() })
        {
            using var cleanup = new NumericWindowCleanup(window);
            Set(window, ("FrameWidthBox", "9999"), ("FrameHeightBox", "9999"));
            NumericInput.CommitAll(window);
            Check(((TextBox)window.FindName("FrameWidthBox")).Text == "8192" &&
                ((TextBox)window.FindName("FrameHeightBox")).Text == "2048", "The simulation frame clamps to the pixel budget.");
        }

        var exportType = typeof(ImageExportManagerWindow);
        var configuration = new ImageExportConfiguration { FileNamePrefix = "input", RenderAsync = (_, _, _) => throw new InvalidOperationException() };
        using (var cleanup = new NumericWindowCleanup((Window)exportType.GetConstructor(flags, null, [typeof(ImageExportConfiguration)], null)!.Invoke([configuration])))
        {
            var window = cleanup.Window;
            Click(window, "Window_OnLoaded");
            Set(window, ("WidthBox", "-2"), ("HeightBox", "99999"));
            Check((bool)exportType.GetMethod("TryCreatePlan", flags)!.Invoke(window, [null])! &&
                ((TextBox)window.FindName("WidthBox")).Text == "1" &&
                ((TextBox)window.FindName("HeightBox")).Text == "16384", "Export plans use clamped dimensions.");
        }

        var host = new SuspendedSimulationHost();
        var lenia = new Lenia3DEditor(host);
        lenia.Show(new());
        ((ComboBox)lenia.FindName("LeniaSizeBox")).SelectedIndex = 0;
        Set(lenia, ("LeniaRadiusBox", "100"));
        Click(lenia, "LeniaRestart_OnClick");
        Check(lenia.Simulation.Settings is { Size: 32, Radius: 15 }, "Lenia restarts with a radius that fits the new grid.");

        var cahn = new CahnHilliard3DEditor(host);
        cahn.Show(new());
        Set(cahn, ("CahnMobilityBox", "2"), ("CahnDtBox", "20"));
        Click(cahn, "CahnRestart_OnClick");
        Check(cahn.Simulation.Settings is { Mobility: 2, TimeStep: 1 }, "Cahn–Hilliard restarts with a bounded time step.");

        var ginzburg = new GinzburgLandau3DEditor(host);
        ginzburg.Show(new());
        Set(ginzburg, ("GlC1Box", "3"), ("GlSpacingBox", ".5"), ("GlDtBox", "1"));
        Click(ginzburg, "GlRestart_OnClick");
        Check(Math.Abs(ginzburg.Simulation.Settings.TimeStep - .00375) < 1e-15, "Ginzburg–Landau clamps the time step using the diffusion limit.");

        var excitable = new Excitable3DEditor(host);
        excitable.Show(new());
        Set(excitable, ("ExABox", "10"), ("ExBBox", "10"), ("ExEpsilonBox", ".005"), ("ExDtBox", ".1"));
        Click(excitable, "ExRestart_OnClick");
        Check(excitable.Simulation.Settings is { A: 1.2, B: .2, TimeStep: .00125 },
            "Excitable media apply the selected reaction and time-step bounds.");

        var swift = new SwiftHohenberg3DEditor(host);
        swift.Show(new());
        Set(swift, ("ShQBox", "1.5"), ("ShSpacingBox", "2"));
        Click(swift, "ShRestart_OnClick");
        Check(Math.Abs(swift.Simulation.Settings.Spacing - .8) < 1e-15, "Swift–Hohenberg clamps the spacing for the chosen wave number.");

        var crystal = new PhaseFieldCrystal3DEditor(host);
        crystal.Show(new());
        Set(crystal, ("PfcQBox", "1.4"), ("PfcSpacingBox", "2"), ("PfcMobilityBox", "2"), ("PfcDtBox", ".03"));
        Click(crystal, "PfcRestart_OnClick");
        Check(crystal.Simulation.Settings is { TimeStep: .015, WaveNumber: 1.4 } &&
            Math.Abs(crystal.Simulation.Settings.Spacing - 1.2 / 1.4) < 1e-15, "PFC restarts within both stability bounds.");

        var store = new Fractal3DSaveStore(Fractal3DKind.Lenia3D);
        var stateToSave = Fractal3DCatalog.CreateDefaultState(Fractal3DKind.Lenia3D);
        stateToSave.SaveName = "Lenia numeric input";
        stateToSave.Lenia = lenia.Simulation.Settings;
        string path = store.Save(stateToSave).FilePath;
        Check(store.LoadSlots().Slots.Single(slot => slot.FilePath == path).State.Lenia == stateToSave.Lenia,
            "The applied, clamped Lenia settings round-trip through the save store.");

        static void Set(FrameworkElement scope, params (string Name, string Value)[] edits)
        {
            foreach (var (name, value) in edits) ((TextBox)scope.FindName(name)).Text = value;
        }
        static void Click(FrameworkElement scope, string handler) =>
            scope.GetType().GetMethod(handler, flags)!.Invoke(scope, [scope, new RoutedEventArgs()]);
    }

    private sealed class SuspendedSimulationHost : IFractal3DSimulationHost
    {
        public Direct3DDeviceHost DeviceHost => throw new InvalidOperationException("The input test must not start a GPU simulation.");
        public PreparationOverlay SimulationPreparation { get; } = new();
        public bool IsClosing => false;
        public bool IsSuspended => true;
        public Fractal3DPose Pose => default;
        public void BeginSimulationPreparation(string message) { }
        public void ShowTransport(string time, string playText, bool playEnabled, bool stepEnabled) { }
        public void RequestDraftFrame() { }
        public void ScheduleRender() { }
        public void RestartRender() { }
        public void ShowStatus(string text) => throw new InvalidOperationException(text);
        public void ShowPreparationError(string message) => throw new InvalidOperationException(message);
        public void UpdateCancelAvailability() { }
        public void SetControlsEnabled(bool enabled) { }
        public void SetColoringModeName(Fractal3DColoringMode mode, string name) { }
        public bool TryPickCutPlane(MouseButtonEventArgs e, int axis, double position, out System.Numerics.Vector3 point)
        {
            point = default;
            return false;
        }
        public void MoveCameraTo(Fractal3DPose pose) { }
        public void FitCameraTo(System.Numerics.Vector3 center, double radius) { }
    }

    private sealed class NumericWindowCleanup(Window window) : IDisposable
    {
        public Window Window => window;
        public void Dispose() => window.Close();
    }
}
