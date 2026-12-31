using System.Globalization;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Data;
using FractalExplorerWPF.Controls;
using FractalExplorerWPF.Core.Graphs;
using FractalExplorerWPF.Core.NewtonMath;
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
                foreach (var field in window.GetType().GetFields(flags))
                    if (field.GetValue(window) is TextBox box) boxes.Add(box);
                void Collect(DependencyObject parent)
                {
                    if (parent is TextBox text) boxes.Add(text);
                    foreach (object child in LogicalTreeHelper.GetChildren(parent))
                        if (child is DependencyObject node) Collect(node);
                }
                Collect(window);
                foreach (TextBox box in boxes)
                {
                    if (!NumericInput.IsRegistered(box) || box.IsReadOnly) continue;
                    string original = box.Text;
                    foreach (string bad in new[] { "abc", "NaN", "1e309" })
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

    private sealed class NumericWindowCleanup(Window window) : IDisposable
    {
        public Window Window => window;
        public void Dispose() => window.Close();
    }
}
