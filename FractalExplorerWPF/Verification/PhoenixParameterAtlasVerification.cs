using System.Globalization;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using FractalExplorerWPF.Controls;
using FractalExplorerWPF.Core.NewtonMath;
using FractalExplorerWPF.Core.Rendering;
using FractalExplorerWPF.Models;
using FractalExplorerWPF.Theming;
using FractalExplorerWPF.Views;

internal static partial class Program
{
    private static async Task VerifyPhoenixParameterAtlasAsync()
    {
        Application.Current.Resources.MergedDictionaries.Add(new ResourceDictionary
        { Source = new Uri("/FractalExplorerWPF;component/Theming/ThemeStyles.xaml", UriKind.Relative) });
        ThemeManager.Initialize(Application.Current);
        void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
        object? Invoke(object target, string method, params object[] args) => target.GetType()
            .GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(target, args);
        T Field<T>(FrameworkElement window, string name) where T : class => (T)window.FindName(name);
        void CheckView(PhoenixState actual, PhoenixState expected, string message) =>
            Check(actual.PlaneMode == expected.PlaneMode && actual.Zoom == expected.Zoom &&
                actual.CenterX == expected.CenterX && actual.CenterY == expected.CenterY &&
                actual.CenterXExact == expected.CenterXExact && actual.CenterYExact == expected.CenterYExact, message);
        var source = new PhoenixState { Iterations = 30, C1Real = .56667m, C1Imaginary = .12m, C2Real = -.5m, C2Imaginary = -.03m,
            PlaneMode = PhoenixPlaneMode.ParameterC1, Zoom = FloatExp.Pow10(1000),
            CenterXExact = ".123456789012345678901234567890123456789", InitialPreviousReal = .07m, SecondaryPower = 1 };
        var point = PhoenixAtlasParameters.From(source);
        foreach (var variant in Enum.GetValues<PhoenixVariant>())
        {
            source.Variant = variant;
            var expected = source.Clone();
            expected.PlaneMode = PhoenixPlaneMode.Julia;
            expected.CenterX = expected.CenterY = 0; expected.CenterXExact = expected.CenterYExact = null; expected.Zoom = 1;
            byte[] actual = PhoenixParameterAtlasRenderer.Render(source, point, 40, 30, CancellationToken.None);
            var reference = new byte[40 * 30 * 4];
            PhoenixRenderer.Render(expected, reference, 40, 30, 40 * 4, 1, CancellationToken.None);
            Check(actual.SequenceEqual(reference), $"{variant}: atlas lost the formula or used a parameter map instead of a dynamic plane.");
        }
        Check(source.Zoom == FloatExp.Pow10(1000) && source.PlaneMode == PhoenixPlaneMode.ParameterC1 && source.CenterXExact is not null,
            "Atlas rendering changed the source viewport or plane.");
        using (var cts = new CancellationTokenSource())
        {
            cts.Cancel();
            try { PhoenixParameterAtlasRenderer.Render(source, point, 40, 30, cts.Token); throw new Exception("Cancellation ignored."); }
            catch (OperationCanceledException) { }
        }
        Check(ParameterAtlasRange.Around(decimal.MinValue, decimal.MaxValue, .4m, .4m).IsValid, "Extreme source values overflowed range initialization.");
        VerifyPhoenixMapCentering();

        var main = new PhoenixWindow();
        PhoenixParameterAtlasWindow? atlas = null;
        try
        {
            var input = main.CaptureState("input");
            input.CenterXExact = source.CenterXExact;
            input.CenterYExact = "-.23456789012345678901234567890123456789";
            input.Zoom = FloatExp.Pow10(1000); input.CenterX = .123m; input.CenterY = -.2m;
            input.Iterations = 30; input.PrimaryPower = 3; input.SecondaryPower = 1;
            input.InitialPreviousReal = .07m;
            main.LoadState(input);
            var juliaView = main.CaptureState("julia");
            var planes = Field<ComboBox>(main, "PlaneModeBox");
            planes.SelectedIndex = 1;
            var firstMap = main.CaptureState("default-map");
            Check(firstMap.PlaneMode == PhoenixPlaneMode.ParameterC1 && firstMap.Zoom == FloatExp.One &&
                firstMap.CenterX == 0 && firstMap.CenterY == 0, "The first visit to the map inherited the Julia view.");

            planes.SelectedIndex = 0;
            input.PlaneMode = PhoenixPlaneMode.ParameterC1;
            input.CenterX = .38m; input.CenterY = -.15m;
            input.CenterXExact = input.CenterYExact = null;
            input.Zoom = FloatExp.FromDouble(24.123456789123);
            main.LoadState(input);
            var before = main.CaptureState("before");
            CheckView(before, input, "Loading a map save misplaced its view.");
            var layout = (FrameworkElement)main.Content;
            layout.Measure(new System.Windows.Size(940, 600));
            layout.Arrange(new Rect(0, 0, 940, 600));
            var canvas = Field<Border>(main, "CanvasHost");
            Invoke(main, "ShowJuliaAt", new System.Windows.Point(canvas.ActualWidth / 2, canvas.ActualHeight / 2));
            var opened = main.CaptureState("opened");
            Check(opened.C1Real == before.CenterX && opened.C1Imaginary == before.CenterY,
                "Opening Julia from the map interpreted the point in the wrong view.");
            CheckView(opened, juliaView, "Opening Julia from the map changed the Julia view.");
            planes.SelectedIndex = 1;
            CheckView(main.CaptureState("back-to-map"), before, "Returning to the map changed its view.");

            new System.Windows.Interop.WindowInteropHelper(main).EnsureHandle();
            atlas = (PhoenixParameterAtlasWindow)Invoke(main, "CreateParameterAtlas")!;
            Check(atlas.Owner == main, "Atlas does not belong to the source Phoenix window.");
            Invoke(main, "ToggleControlsButton_OnClick", main, new RoutedEventArgs());
            layout.UpdateLayout();
            foreach ((string name, string label) in new[]
            {
                ("ParameterMapsButton", "Карты C₁/C₂"), ("ParameterAtlasButton", "Атлас форм"), ("OverviewButton", "Обзор")
            })
            {
                var button = Field<Button>(main, name);
                var position = button.TranslatePoint(new System.Windows.Point(0, button.ActualHeight), canvas);
                Check(Equals(button.Content, label) && button.ActualWidth > 0 && position.Y <= 0,
                    $"The {name} command is missing from above the canvas with the panel hidden.");
            }
            Field<ComboBox>(atlas, "GridSizeBox").SelectedIndex = 0;
            var xAxis = Field<ComboBox>(atlas, "XAxisBox");
            var yAxis = Field<ComboBox>(atlas, "YAxisBox");
            var fixedPanel = Field<WrapPanel>(atlas, "FixedPointPanel");
            var boxes = fixedPanel.Children.OfType<StackPanel>().Select(p => p.Children.OfType<TextBox>().Single()).ToArray();
            Check(boxes.Length == 4 && boxes.All(NumericInput.IsRegistered), "Phoenix fixed components bypass NumericInput.");

            // All six distinct pairs; reversing their order is supported by the same selectors.
            for (int x = 0; x < 4; x++)
            for (int y = x + 1; y < 4; y++)
            {
                xAxis.SelectedIndex = x; yAxis.SelectedIndex = y;
                Check(xAxis.SelectedIndex != yAxis.SelectedIndex, "Duplicate axes were accepted.");
                Check(boxes.Count(b => b.IsEnabled) == 2 && !boxes[x].IsEnabled && !boxes[y].IsEnabled,
                    "Axis fields were mistaken for fixed components.");
            }
            xAxis.SelectedIndex = 0; yAxis.SelectedIndex = 2;
            boxes[1].Text = "0,1234567890123456789012345678";
            boxes[3].Text = "-3e-2";
            Task oldBuild = (Task)Invoke(atlas, "BuildAtlasAsync")!;
            Field<TextBox>(atlas, "MinRealBox").Text = "0.2";
            Field<TextBox>(atlas, "MaxRealBox").Text = "0.8";
            Task newBuild = (Task)Invoke(atlas, "BuildAtlasAsync")!;
            await Task.WhenAll(oldBuild, newBuild);
            Check(!atlas.IsRendering, "Atlas is stuck busy.");
            var tiles = Field<UniformGrid>(atlas, "TilesPanel");
            Check(tiles.Children.Count == 9 && tiles.Children.OfType<Button>().All(b => b.IsEnabled), "Latest Phoenix generation is incomplete.");
            Check(atlas.SelectedParameters.C1Real == .5m && atlas.SelectedParameters.C1Imaginary == .1234567890123456789012345678m
                && atlas.SelectedParameters.C2Imaginary == -.03m, "Fixed parameters or latest axis range were lost.");
            ((Button)tiles.Children[0]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            PhoenixAtlasParameters selected = atlas.SelectedParameters;
            int windowsBefore = Application.Current.Windows.Count;
            Field<Button>(atlas, "ApplyButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var applied = main.CaptureState("applied");
            Check(PhoenixAtlasParameters.From(applied) == selected && applied.PlaneMode == PhoenixPlaneMode.Julia,
                "Applying did not transfer all four components to the dynamic plane.");
            CheckView(applied, juliaView, "Applying from the atlas changed the Julia view.");
            Check(Application.Current.Windows.Count == windowsBefore
                && applied.PrimaryPower == before.PrimaryPower && applied.SecondaryPower == before.SecondaryPower
                && applied.InitialPreviousReal == before.InitialPreviousReal && applied.Palette.Name == before.Palette.Name,
                "Applying opened a new window or changed the formula/palette.");
            planes.SelectedIndex = 1;
            CheckView(main.CaptureState("back-after-atlas"), before, "Applying from the atlas changed the map view.");

            var bitmap = (BitmapSource)Field<Image>(atlas, "SelectedPreview").Source;
            var bytes = new byte[144 * 108 * 4]; bitmap.CopyPixels(bytes, 144 * 4, 0);
            Check(bytes.SequenceEqual(PhoenixParameterAtlasRenderer.Render(before, selected, 144, 108, CancellationToken.None)),
                "A displayed tile does not match its full four-component selection.");
            boxes[1].Text = "0.2";
            Check(!Field<Button>(atlas, "ApplyButton").IsEnabled, "Changing a fixed component left a stale selection applicable.");
            await (Task)Invoke(atlas, "BuildAtlasAsync")!;
            Field<Button>(atlas, "NarrowButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            while (atlas.IsRendering) await Task.Delay(10);
            Check(Field<Button>(atlas, "BackButton").IsEnabled, "Refinement lost its range history.");
            Field<Button>(atlas, "BackButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            while (atlas.IsRendering) await Task.Delay(10);
            xAxis.SelectedIndex = yAxis.SelectedIndex;
            Check(xAxis.SelectedIndex != yAxis.SelectedIndex && !Field<Button>(atlas, "ApplyButton").IsEnabled,
                "Axis swap retained a stale selection.");
            Task cancelledBuild = (Task)Invoke(atlas, "BuildAtlasAsync")!;
            Field<Button>(atlas, "CancelAtlasButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await cancelledBuild;

            var overview = Field<Button>(main, "OverviewButton");
            foreach (PhoenixPlaneMode plane in new[] { PhoenixPlaneMode.ParameterC1, PhoenixPlaneMode.Julia })
            {
                var previous = main.CaptureState("before-overview");
                Check(previous.PlaneMode == plane && previous.Zoom != FloatExp.One, "Overview was not tested on a zoomed plane.");
                overview.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var reset = main.CaptureState("overview");
                CheckView(reset, new PhoenixState { PlaneMode = plane }, "Overview did not restore the active plane's starting view.");
                Check(Field<TextBox>(main, "ZoomBox").Text == "1" && PhoenixAtlasParameters.From(reset) == PhoenixAtlasParameters.From(previous),
                    "Overview left stale zoom text or changed the selected parameters.");

                int otherIndex = 1 - planes.SelectedIndex;
                planes.SelectedIndex = otherIndex;
                CheckView(main.CaptureState("other-view"), plane == PhoenixPlaneMode.ParameterC1 ? juliaView : before,
                    "Overview changed the other plane's view.");
                main.LoadState(previous);
                planes.SelectedIndex = otherIndex;
            }

            Task closingBuild = (Task)Invoke(atlas, "BuildAtlasAsync")!;
            main.Close();
            await closingBuild;
            Check(!atlas.IsRendering, "Closing the owner left the atlas rendering.");
        }
        finally { atlas?.Close(); main.Close(); }
        Console.WriteLine("PASS (phoenix-atlas): formulas, axis pairs, exact apply, independent viewports up to 1e1000, overview, map centering, toolbar, stale generations, cancellation and owner close.");
    }

    private static void VerifyPhoenixMapCentering()
    {
        var source = new PhoenixState { C1Real = 3.25m, C1Imaginary = -4.5m, C2Real = -5.75m, C2Imaginary = 6.125m };
        var window = new PhoenixParameterExplorerWindow(source);
        try
        {
            PhoenixSliceRange Range(string field) => (PhoenixSliceRange)typeof(PhoenixParameterExplorerWindow)
                .GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
            static (double, double, double, double) Bounds(PhoenixSliceRange range) => (range.MinX, range.MaxX, range.MinY, range.MaxY);
            var c1Range = Range("_c1Range");
            var c2Range = Range("_c2Range");
            c1Range.MaxX = c1Range.MaxY = -1;
            var root = (FrameworkElement)window.Content;
            root.Measure(new System.Windows.Size(820, 580));
            root.Arrange(new Rect(0, 0, 820, 580));
            root.UpdateLayout();
            typeof(PhoenixParameterExplorerWindow).GetMethod("UpdateMarkers", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(window, null);

            foreach (string plane in new[] { "C1", "C2" })
            {
                var button = (Button)window.FindName(plane + "CenterButton");
                var host = (Border)window.FindName(plane + "PlaneHost");
                var marker = (Canvas)window.FindName(plane + "MarkerLayer");
                var vertical = (Line)window.FindName(plane + "MarkerVertical");
                var horizontal = (Line)window.FindName(plane + "MarkerHorizontal");
                bool c1 = plane == "C1";
                var range = c1 ? c1Range : c2Range;
                var otherRange = c1 ? c2Range : c1Range;
                var otherBounds = Bounds(otherRange);
                double width = range.MaxX - range.MinX, height = range.MaxY - range.MinY;
                if (!Equals(button.Content, "К выбранной точке") || button.ActualWidth <= 0 || host.ActualWidth <= 0 ||
                    marker.Visibility != Visibility.Collapsed)
                    throw new Exception($"The {plane} centering test did not start with the selected point offscreen.");
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if (marker.Visibility != Visibility.Visible || vertical.X1 != host.ActualWidth / 2 || horizontal.Y1 != host.ActualHeight / 2 ||
                    range.MaxX - range.MinX != width || range.MaxY - range.MinY != height || Bounds(otherRange) != otherBounds)
                    throw new Exception($"Centering {plane} did not place its marker in the middle or moved or zoomed the wrong map.");
            }

            if (window.SelectedC1Real != source.C1Real || window.SelectedC1Imaginary != source.C1Imaginary ||
                window.SelectedC2Real != source.C2Real || window.SelectedC2Imaginary != source.C2Imaginary)
                throw new Exception("Centering the maps changed the selected parameters.");

            var c1Button = (Button)window.FindName("C1CenterButton");
            ((TextBox)window.FindName("C1RealBox")).Text = decimal.MaxValue.ToString(CultureInfo.InvariantCulture);
            c1Button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (!(c1Range.MinX < (double)decimal.MaxValue && c1Range.MaxX > (double)decimal.MaxValue))
                throw new Exception("Centering on an extreme decimal coordinate collapsed the map's visible range.");

            ((RadioButton)window.FindName("Mode3D")).IsChecked = true;
            if (c1Button.Visibility != Visibility.Collapsed ||
                ((Button)window.FindName("C2CenterButton")).Visibility != Visibility.Collapsed)
                throw new Exception("The 2D centering controls remained visible on the 3D slices.");
        }
        finally { window.Close(); }
    }
}
