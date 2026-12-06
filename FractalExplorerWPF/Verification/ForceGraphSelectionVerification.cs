using System.IO;
using System.Numerics;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using FractalExplorerWPF.Controls;
using FractalExplorerWPF.Core.Graphs;
using FractalExplorerWPF.Core.Rendering3D;
using FractalExplorerWPF.Infrastructure;
using FractalExplorerWPF.Models;
using FractalExplorerWPF.Views;

internal static partial class Program
{
    /// <summary>Группа отмеченных вершин: модель, операции, подсветка, рамка и перенос мышью, групповые правки, кадры.</summary>
    private static async Task VerifyGraphSelectionAsync(string[] args)
    {
        string output = ReadOption(args, "--out") ?? Path.Combine(AppContext.BaseDirectory, "GraphSelectionVerification");
        Directory.CreateDirectory(output); AppPaths.OverrideDataRoot(Path.Combine(output, "Data", Guid.NewGuid().ToString("N")));
        static bool Throws(Action action) { try { action(); return false; } catch (ArgumentException) { return true; } }
        static ForceGraphSettings Ready(KnownGraphKind kind, bool flat = false) => ForceGraphSimulation.Ready(new() { Graph = kind, Flat = flat });
        static ForceGraphSettings Path6() => ForceGraphSimulation.Ready(GraphEditing.Copy(ForceGraphSimulation.Ready(new() {
            Graph = KnownGraphKind.Custom, CustomGraph = new CustomGraphDocument { NextId = 6, Vertices = Enumerable.Range(0, 6).Select(i => new GraphVertex(i, $"v{i}")).ToArray(),
                Edges = Enumerable.Range(0, 5).Select(i => new GraphConnection(i, i + 1)).ToArray() } })));

        // Модель и JSON.
        var p = Ready(KnownGraphKind.Petersen);
        (p with { Marked = [1, 3, 5] }).Validate();
        foreach (int[] bad in new[] { new[] { 3, 1 }, new[] { 2, 2 }, new[] { -1 }, new[] { 10 } })
            Check(Throws(() => (p with { Marked = bad }).Validate()), $"Marked {string.Join(",", bad)} is rejected.");
        var json = JsonSerializer.Serialize(p with { Marked = [0, 4, 9] });
        Check(JsonSerializer.Deserialize<ForceGraphSettings>(json)!.Marked.SequenceEqual([0, 4, 9]), "The group survives JSON.");
        var legacy = System.Text.Json.Nodes.JsonNode.Parse(json)!; legacy.AsObject().Remove("Marked");
        Check(JsonSerializer.Deserialize<ForceGraphSettings>(legacy.ToJsonString())!.Marked.Length == 0, "A file without a group opens with an empty one.");
        var clone = (p with { Marked = [2] }).DeepClone(); Check(!ReferenceEquals(clone.Marked, (p with { Marked = [2] }).Marked) && clone.Marked.SequenceEqual([2]), "DeepClone copies the group.");

        // Операции над группой.
        Check(GraphMarking.Set(p, [5, 1, 5, 3, 99, -4]).Marked.SequenceEqual([1, 3, 5]), "Set sorts, drops repeats and out-of-range indices.");
        Check(GraphMarking.All(p).Marked.Length == 10 && GraphMarking.Clear(GraphMarking.All(p)).Marked.Length == 0, "All and clear.");
        var toggled = GraphMarking.Toggle(GraphMarking.Toggle(p, 4), 2);
        Check(toggled.Marked.SequenceEqual([2, 4]) && GraphMarking.Toggle(toggled, 2).Marked.SequenceEqual([4]) && ReferenceEquals(GraphMarking.Toggle(p, 77), p), "Toggle adds, removes, ignores a bad index.");
        Check(GraphMarking.Invert(GraphMarking.Set(p, [0, 1])).Marked.SequenceEqual(Enumerable.Range(2, 8)) && GraphMarking.Invert(GraphMarking.Invert(GraphMarking.Set(p, [3, 7]))).Marked.SequenceEqual([3, 7]), "Invert is an involution.");
        var chain = Path6();
        Check(GraphMarking.Grow(GraphMarking.Set(chain, [2])).Marked.SequenceEqual([1, 2, 3]) && GraphMarking.Grow(GraphMarking.Grow(GraphMarking.Set(chain, [0]))).Marked.SequenceEqual([0, 1, 2]), "Growing adds neighbors step by step.");
        Check(GraphMarking.Border(GraphMarking.Set(chain, [1, 2, 3])).Marked.SequenceEqual([1, 3]) && GraphMarking.Border(GraphMarking.All(chain)).Marked.Length == 0, "Border keeps vertices with a neighbor outside the group.");
        // Рамка: проекция вершин по оси X, вершины за камерой отбрасываются.
        var line = chain with { Particles = Enumerable.Range(0, 6).Select(i => GraphParticle.At(new(i, i == 5 ? 1 : 0, 0))).ToArray() };
        var inRect = GraphMarking.InRectangle(line, v => v.X > 4.5 ? null : (v.X * 10, v.Y * 10), 5, -1, 31, 1);
        Check(inRect.SequenceEqual([1, 2, 3]), $"Rectangle takes only visible vertices inside: {string.Join(",", inRect)}.");

        // Сдвиг, закрепление.
        var movable = GraphMarking.Set(line with { Particles = line.Particles.Select(q => q with { VX = 1 }).ToArray() }, [1, 2]);
        var moved = GraphMarking.Translate(movable, new(.5f, .25f, .75f))!;
        Check(moved.Particles[1].Position == new Vector3(1.5f, .25f, .75f) && moved.Particles[2].Position == new Vector3(2.5f, .25f, .75f) && moved.Particles[1].Velocity == Vector3.Zero &&
            moved.Particles[0] == movable.Particles[0] && moved.Particles[3] == movable.Particles[3], "Translate moves only the group and zeroes its velocity.");
        var flat = GraphMarking.Set(Ready(KnownGraphKind.Petersen, flat: true), [0, 1]); var flatMoved = GraphMarking.Translate(flat, new(.1f, .2f, 5))!;
        Check(flatMoved.Particles[0].Z == 0 && flatMoved.Particles[1].Z == 0 && flatMoved.Particles[0].X == flat.Particles[0].X + .1f, "A flat graph stays in z=0.");
        Check(GraphMarking.Translate(movable, new(2000, 0, 0)) is null && GraphMarking.Translate(movable, new(float.NaN, 0, 0)) is null && GraphMarking.Translate(p, Vector3.One) is null, "Out-of-range, nonfinite or empty shifts are refused.");
        var pinned = GraphMarking.Pin(GraphMarking.Set(p, [2, 4]), true);
        Check(pinned.Particles.Where(q => q.Pinned).Count() == 2 && pinned.Particles[2].Pinned && pinned.Particles[4].Pinned && !GraphMarking.Pin(pinned, false).Particles.Any(q => q.Pinned), "Pin and release the whole group.");

        // Правки: группа цвета, удаление, оставить только.
        var custom = GraphMarking.Set(GraphEditing.Copy(p), [0, 2, 4]);
        var grouped = GraphMarking.SetGroup(custom, 7);
        Check(grouped.CustomGraph!.Vertices.Select(v => v.Group).SequenceEqual([7, 0, 7, 0, 7, 0, 0, 0, 0, 0]) && grouped.Marked.SequenceEqual([0, 2, 4]) && Throws(() => GraphMarking.SetGroup(custom, 300)) && Throws(() => GraphMarking.SetGroup(GraphMarking.Clear(custom), 1)),
            "Color group is set for the marked vertices only.");
        Check(GraphMarking.SetGroup(GraphMarking.Set(p, [1]), 3).Graph == KnownGraphKind.Custom, "A built-in example becomes a custom graph before editing.");
        var edgeCount = KnownGraphs.Get(custom).Edges.Length;
        var deleted = GraphMarking.Delete(custom); var gd = KnownGraphs.Get(deleted);
        Check(deleted.Particles.Length == 7 && deleted.Marked.Length == 0 && gd.Edges.Length == KnownGraphs.Get(custom).Edges.Count(e => !(new[] { 0, 2, 4 }.Contains(e.A) || new[] { 0, 2, 4 }.Contains(e.B))) && gd.Edges.Length < edgeCount, "Deleting removes vertices with their links.");
        var keep = GraphMarking.KeepOnly(custom); var gk = KnownGraphs.Get(keep);
        Check(keep.Particles.Length == 3 && gk.Edges.Length == KnownGraphs.Get(custom).Edges.Count(e => new[] { 0, 2, 4 }.Contains(e.A) && new[] { 0, 2, 4 }.Contains(e.B)), "Keep-only leaves the induced subgraph.");
        Check(Throws(() => GraphMarking.Delete(GraphMarking.All(custom))) && Throws(() => GraphMarking.Delete(GraphMarking.Clear(custom))) && deleted.Particles[0].Position == custom.Particles[1].Position, "The last vertex is protected and positions are kept.");
        var single = GraphEditing.RemoveVertex(GraphMarking.Set(custom, [1, 3, 5]), 3);
        Check(single.Marked.SequenceEqual([1, 4]), "Removing one vertex renumbers the group.");
        Check(GraphEditing.New(custom).Marked.Length == 0 && GraphEditing.AddVertex(custom).Marked.SequenceEqual([0, 2, 4]), "A new graph clears the group; adding a vertex keeps it.");

        // Подсветка в данных кадра и геометрии.
        float Emphasis(ForceGraphVisualData d, int i) => Math.Abs(d.Vertices[i * 2 + 1].W);
        var dim = GraphMarking.Set(p, [0, 1]); var visual = ForceGraphVisualData.Build(dim, CancellationToken.None);
        var plain = ForceGraphVisualData.Build(p, CancellationToken.None);
        Check(Emphasis(visual, 0) == 1.5f && Emphasis(visual, 1) == 1.5f && Emphasis(visual, 2) < .5f && Emphasis(plain, 2) == 1f, "Marked vertices are highlighted and the rest dimmed.");
        var g = KnownGraphs.Get(dim); int inside = Array.FindIndex(g.Edges, e => e.A == 0 && e.B == 1), touching = Array.FindIndex(g.Edges, e => e.A == 0 && e.B != 1), outside = Array.FindIndex(g.Edges, e => e.A > 1 && e.B > 1);
        Check(visual.Edges[inside].Z == 1.5f && visual.Edges[touching].Z is > .16f and < 1f && visual.Edges[outside].Z == .16f, "Edge highlight: inside, touching, outside.");
        var selected = ForceGraphVisualData.Build(dim with { Selected = 5 }, CancellationToken.None); var selectedOnly = ForceGraphVisualData.Build(p with { Selected = 5 }, CancellationToken.None);
        Check(Emphasis(selected, 5) == Emphasis(selectedOnly, 5) && Emphasis(selected, 2) == Emphasis(selectedOnly, 2) && Emphasis(selected, 0) >= Emphasis(selectedOnly, 0), "With a selected vertex the neighborhood rules are kept.");
        var geometry = ForceGraphGeometry.Build(dim, CancellationToken.None);
        Check(geometry.Capsules[0 * 3 + 2].W == 1.5f && geometry.Capsules[2 * 3 + 2].W < .5f, "Solid geometry carries the same highlight.");
        var running = ForceGraphVisualData.Build(dim with { Procedure = GraphProcedureKind.Bfs }, CancellationToken.None);
        var runningPlain = ForceGraphVisualData.Build(p with { Procedure = GraphProcedureKind.Bfs }, CancellationToken.None);
        Check(Enumerable.Range(0, 10).All(i => Emphasis(running, i) == Emphasis(runningPlain, i)), "A running algorithm keeps its own highlight.");

        // Панель и окно.
        EnsureWindowThemeStyles();
        var state = Fractal3DCatalog.CreateDefaultState(Fractal3DKind.ForceGraph);
        state.CameraYaw = state.CameraPitch = state.CameraRoll = 0; state.CameraDistance = 3; state.TargetX = state.TargetY = state.TargetZ = 0;
        state.AutoRotate = false; state.RotationInertia = false;
        state.ForceGraph = state.ForceGraph with { Selected = -1, Particles = Enumerable.Range(0, 10).Select(i =>
            GraphParticle.At(i == 0 ? Vector3.Zero : new(MathF.Cos(i * 2 * MathF.PI / 9) * .9f, MathF.Sin(i * 2 * MathF.PI / 9) * .9f, 0))).ToArray() };
        var window = new Fractal3DWindow(state.Kind);
        try
        {
            window.LoadState(state);
            var root = (UIElement)window.Content; root.Measure(new Size(1400, 900)); root.Arrange(new Rect(0, 0, 1400, 900)); root.UpdateLayout();
            var layer = (FrameworkElement)window.FindName("SavePreviewLayer"); var canvas = (FrameworkElement)window.FindName("CanvasHost");
            var editor = (ForceGraphEditor)window.FindName("GraphEditor"); var marquee = (FrameworkElement)window.FindName("GraphMarquee");
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var type = typeof(Fractal3DWindow); var poseProperty = type.GetProperty("Pose", flags)!;
            type.GetField("_probeSupported", flags)!.SetValue(window, false);
            void Release() => canvas.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.MouseUpEvent });
            void Click(string name) => ((Button)editor.FindName(name)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Point Screen(int i)
            {
                var pose = (Fractal3DPose)poseProperty.GetValue(window)!; var (x, y) = Fractal3DCamera.Project(pose, state.FieldOfView, editor.Capture().Particles[i].Position, layer.ActualWidth, layer.ActualHeight);
                return new(x, y);
            }
            var middle = new Point(layer.ActualWidth / 2, layer.ActualHeight / 2);
            Check(Math.Abs(Screen(0).X - middle.X) < 1 && Math.Abs(Screen(0).Y - middle.Y) < 1, "Vertex 0 is drawn in the middle.");
            var corner = new Point(2, 2); var right = new Point(layer.ActualWidth - 2, layer.ActualHeight - 2);

            // Рамка Shift по фону.
            Check(window.HandleGraphPointerDown(corner, ModifierKeys.Shift, 1) && marquee.Visibility == Visibility.Visible && editor.DraggedVertex == -1, "Shift on the background starts a rectangle.");
            var halfEnd = new Point(middle.X - 1, layer.ActualHeight - 2);
            window.HandleGraphPointerMove(halfEnd, true);
            Check(marquee.Width > 10 && Math.Abs(marquee.Width - (halfEnd.X - corner.X)) < 1.5, "The rectangle follows the cursor.");
            window.EndGraphMarquee(halfEnd, apply: true);
            var left = Enumerable.Range(0, 10).Where(i => Screen(i).X < halfEnd.X).ToArray();
            Check(marquee.Visibility == Visibility.Collapsed && left.Length is > 0 and < 10 && editor.MarkedVertices.SequenceEqual(left), $"The rectangle marks the vertices inside: {string.Join(",", editor.MarkedVertices)}.");
            Check(window.HandleGraphPointerDown(new(middle.X - 8, 2), ModifierKeys.Shift | ModifierKeys.Control, 1), "Ctrl+Shift starts an additive rectangle.");
            window.HandleGraphPointerMove(right, true); window.EndGraphMarquee(right, apply: true);
            Check(editor.MarkedVertices.Length == 10, "An additive rectangle extends the group.");
            Check(window.HandleGraphPointerDown(corner, ModifierKeys.Shift, 1), "Rectangle again."); window.HandleGraphPointerMove(new(corner.X + 20, corner.Y + 20), true);
            window.EndGraphMarquee(new(corner.X + 20, corner.Y + 20), apply: true);
            Check(editor.MarkedVertices.Length == 0, "A rectangle that holds no vertices replaces the group with an empty one.");
            Check(window.HandleGraphPointerDown(corner, ModifierKeys.Shift, 1), "A click…"); window.EndGraphMarquee(corner, apply: true);
            editor.MarkVertices([1, 2], add: false);
            Check(window.HandleGraphPointerDown(corner, ModifierKeys.Shift, 1), "…without dragging…"); window.EndGraphMarquee(corner, apply: true);
            Check(editor.MarkedVertices.Length == 0, "…clears the group.");
            Check(window.HandleGraphPointerDown(corner, ModifierKeys.Shift, 1), "Rectangle that is cancelled."); editor.MarkVertices([3], add: false);
            window.EndGraphMarquee(right, apply: false);
            Check(editor.MarkedVertices.SequenceEqual([3]) && marquee.Visibility == Visibility.Collapsed, "A cancelled rectangle changes nothing.");

            // Ctrl + щелчок.
            editor.ClearMarked();
            Check(window.HandleGraphPointerDown(middle, ModifierKeys.Control, 1) && editor.DraggedVertex == -1 && editor.MarkedVertices.SequenceEqual([0]), "Ctrl+click adds the vertex to the group.");
            Check(window.HandleGraphPointerDown(middle, ModifierKeys.Control, 1) && editor.MarkedVertices.Length == 0, "Ctrl+click on a member removes it.");

            // Перенос группы.
            editor.MarkVertices([0, 1], add: false); var before = editor.Capture().Particles.ToArray();
            Check(window.HandleGraphPointerDown(middle, ModifierKeys.None, 1) && editor.DraggedVertex == 0, "A group member can be grabbed.");
            window.HandleGraphPointerMove(new(middle.X + 30, middle.Y - 10), true);
            var after = editor.Capture().Particles; Release();
            var delta0 = after[0].Position - before[0].Position; var delta1 = after[1].Position - before[1].Position;
            Check(delta0.Length() > .01f && (delta0 - delta1).Length() < 1e-5f && Enumerable.Range(2, 8).All(i => after[i] == before[i]) && editor.MarkedVertices.SequenceEqual([0, 1]), "Dragging a member moves the whole group rigidly; the others stay.");
            Check(window.HandleGraphPointerDown(Screen(5), ModifierKeys.None, 1) && editor.DraggedVertex == 5, "A vertex outside the group is still moved alone.");
            var solo = editor.Capture().Particles.ToArray(); window.HandleGraphPointerMove(new(Screen(5).X + 25, Screen(5).Y), true); var soloAfter = editor.Capture().Particles; Release();
            Check(soloAfter[5].Position != solo[5].Position && soloAfter[0] == solo[0] && soloAfter[1] == solo[1], "…while the group stays.");

            // Укладка не сдвигает удерживаемую группу.
            editor.MarkVertices([0, 1], add: false); editor.Load(editor.Capture()); editor.DraggedVertex = 0;
            var held = editor.Capture().Particles.ToArray(); await editor.AdvanceAsync(20); var advanced = editor.Capture().Particles; editor.DraggedVertex = -1;
            Check(advanced[0].Position == held[0].Position && advanced[1].Position == held[1].Position && advanced[0].Pinned == held[0].Pinned && advanced[1].Pinned == held[1].Pinned &&
                Enumerable.Range(2, 8).Any(i => advanced[i].Position != held[i].Position), "While a member is held the forces keep the whole group in place and restore its pins.");

            // Вкладки панели: один раздел виден, остальные остаются в дереве; кнопки запуска доступны всегда.
            FrameworkElement Part(string name) => (FrameworkElement)editor.FindName(name);
            string[] panels = ["TabGraphPanel", "TabLayoutPanel", "TabSelectPanel", "TabViewPanel"];
            for (int tab = 0; tab < ForceGraphEditor.TabCount; tab++)
            {
                editor.ShowTab(tab);
                Check(editor.ActiveTab == tab && panels.Select((n, i) => (Part(n).Visibility == Visibility.Visible) == (i == tab)).All(v => v), $"Only tab {tab} is visible.");
                Check(((RadioButton)Part(new[] { "TabGraphButton", "TabLayoutButton", "TabSelectButton", "TabViewButton" }[tab])).IsChecked == true && Part("PlayButton").Visibility == Visibility.Visible && Part("PlayButton").Parent is not null, $"Tab {tab}: button checked, play controls always shown.");
            }
            Check(new[] { ("TabGraphPanel", "TopologyExpander"), ("TabGraphPanel", "GeneratorExpander"), ("TabSelectPanel", "GroupExpander"), ("TabSelectPanel", "AnalysisExpander"), ("TabSelectPanel", "ProcedureExpander"), ("TabViewPanel", "DisplayExpander") }
                .All(pair => Part(pair.Item2).Parent == Part(pair.Item1)), "Each section sits in its tab.");
            ((RadioButton)Part("TabSelectButton")).IsChecked = true; Check(editor.ActiveTab == 2 && Part("TabSelectPanel").Visibility == Visibility.Visible, "Clicking a tab button switches the tab.");
            editor.ShowTab(99); Check(editor.ActiveTab == ForceGraphEditor.TabCount - 1, "A wrong tab number is clamped.");
            editor.ShowTab(0);

            // Кнопки панели.
            editor.MarkVertices([1], add: false); Click("MarkGrowButton");
            Check(editor.MarkedVertices.Length == 1 + KnownGraphs.Get(editor.Capture()).Neighbors[1].Length, "The panel grows the group by neighbors.");
            Click("MarkInvertButton"); Click("MarkInvertButton"); Click("MarkClearButton");
            Check(editor.MarkedVertices.Length == 0 && !((Button)editor.FindName("MarkClearButton")).IsEnabled, "Invert twice, then clear.");
            editor.SelectVertex(3); Click("MarkComponentButton");
            Check(editor.MarkedVertices.Length == 10, "The component button marks everything reachable.");
            Click("MarkClearButton"); editor.SelectVertex(3); Click("MarkToggleButton");
            Check(editor.MarkedVertices.SequenceEqual([3]), "Toggle marks the selected vertex.");
            Click("MarkPinButton"); Check(editor.Capture().Particles[3].Pinned && ((Button)editor.FindName("MarkPinButton")).Content.ToString() == "Освободить", "Pinning the group is shown on the button.");
            Click("MarkPinButton"); Check(!editor.Capture().Particles[3].Pinned, "…and reverses.");
            Check(!((Button)editor.FindName("MarkDeleteButton")).IsEnabled && !((Button)editor.FindName("MarkGroupButton")).IsEnabled, "Editing the structure needs a custom graph.");
            Click("CopyGraphButton"); editor.MarkVertices([0, 1, 2], add: false);
            var groupBox = (TextBox)editor.FindName("MarkGroupBox"); groupBox.Text = "9"; Click("MarkGroupButton");
            Check(editor.Capture().CustomGraph!.Vertices.Take(4).Select(v => v.Group).SequenceEqual([9, 9, 9, 0]) && editor.MarkedVertices.SequenceEqual([0, 1, 2]), "The panel sets the color group.");
            groupBox.Text = "999"; NumericInput.CommitAll(window); Check(groupBox.Text == "255", "The group field is limited to 255.");
            Click("MarkDeleteButton");
            Check(editor.Capture().Particles.Length == 7 && editor.MarkedVertices.Length == 0, "The panel deletes the group.");
            Click("UndoGraphButton");
            Check(editor.Capture().Particles.Length == 10 && editor.MarkedVertices.SequenceEqual([0, 1, 2]), "Undo restores the vertices and the group.");
            Click("RedoGraphButton"); Click("UndoGraphButton");
            editor.MarkVertices([0, 1, 2], add: false); Click("MarkKeepButton");
            Check(editor.Capture().Particles.Length == 3, "The panel keeps only the group.");
            Check(editor.Capture().Particles.Length == 3 && window.CaptureState("selection").ForceGraph.Marked.Length == 0, "The saved scene holds the current group.");
            editor.MarkVertices([0, 2], add: false);
            var saved = window.CaptureState("selection"); window.LoadState(saved);
            Check(editor.MarkedVertices.SequenceEqual([0, 2]), "Scene save and load keep the group.");
            Click("MarkAllButton"); Check(editor.MarkedVertices.Length == 3, "The panel marks all.");
        }
        finally { window.Close(); await System.Windows.Threading.Dispatcher.Yield(); }

        // Кадры на ГП: группа меняет изображение во всех видах.
        using var renderer = new Fractal3DRenderer();
        var scene = Fractal3DCatalog.CreateDefaultState(Fractal3DKind.ForceGraph);
        scene.CameraYaw = scene.CameraPitch = scene.CameraRoll = 0; scene.TargetX = scene.TargetY = scene.TargetZ = 0; scene.CameraDistance = 2.4;
        var baseGraph = Ready(KnownGraphKind.Petersen) with { InitialLayout = GraphInitialLayout.Circular };
        foreach (var style in new[] { GraphRenderStyle.Fast, GraphRenderStyle.Solid, GraphRenderStyle.Glow })
        {
            scene.ForceGraph = baseGraph with { RenderStyle = style };
            var ordinary = await renderer.RenderAsync(scene, 480, 360, null, CancellationToken.None);
            scene.ForceGraph = baseGraph with { RenderStyle = style, Marked = [0, 1, 2, 3, 4] };
            var marked = await renderer.RenderAsync(scene, 480, 360, null, CancellationToken.None);
            WriteLSystemPng(Path.Combine(output, $"group-{style}.png"), marked);
            Check(!Pixels(ordinary).SequenceEqual(Pixels(marked)), $"{style}: the group changes the frame.");
            scene.ForceGraph = baseGraph with { RenderStyle = style, Marked = [] };
            var again = await renderer.RenderAsync(scene, 480, 360, null, CancellationToken.None);
            Check(Pixels(ordinary).SequenceEqual(Pixels(again)), $"{style}: clearing the group restores the frame.");
        }
        Console.WriteLine("PASS (force-graph-selection): model and JSON, group operations, rectangle, Ctrl-toggle, rigid dragging, panel actions with undo, highlight in frames.");
    }
}
