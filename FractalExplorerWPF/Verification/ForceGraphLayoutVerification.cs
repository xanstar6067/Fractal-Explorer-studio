using System.IO;
using System.Numerics;
using System.Text.Json;
using FractalExplorerWPF.Core.Graphs;
using FractalExplorerWPF.Models;

internal static partial class Program
{
    /// <summary>Отношение среднего расстояния внутри заданных групп к среднему расстоянию между группами: чем меньше, тем лучше они разделены.</summary>
    private static double GroupSeparation(GraphParticle[] points, int[] groups)
    {
        double inside = 0, outside = 0; long nIn = 0, nOut = 0;
        for (int i = 0; i < points.Length; i += 3)
            for (int j = i + 1; j < points.Length; j++)
            {
                double d = Vector3.Distance(points[i].Position, points[j].Position);
                if (groups[i] == groups[j]) { inside += d; nIn++; } else { outside += d; nOut++; }
            }
        return inside / Math.Max(1, nIn) / (outside / Math.Max(1, nOut));
    }

    private static async Task VerifyGraphLayoutsAsync(string[] args)
    {
        string output = ReadOption(args, "--out") ?? Path.Combine(AppContext.BaseDirectory, "GraphLayoutVerification");
        Directory.CreateDirectory(output); FractalExplorerWPF.Infrastructure.AppPaths.OverrideDataRoot(Path.Combine(output, "Data", Guid.NewGuid().ToString("N")));
        static float EdgeLengthSpread(GraphParticle[] p, KnownGraph g)
        {
            var lengths = g.Edges.Select(e => Vector3.Distance(p[e.A].Position, p[e.B].Position)).ToArray();
            return (lengths.Max() - lengths.Min()) / lengths.Average();
        }

        // Спектральная раскладка симметричных графов даёт правильные тела.
        var dodecahedron = KnownGraphs.Get(KnownGraphKind.Dodecahedron);
        var shape = GraphLayouts.Spectral(dodecahedron, false, 1);
        double[] radii = shape.Select(p => (double)p.Position.Length()).ToArray();
        Check((radii.Max() - radii.Min()) / radii.Average() < .06 && EdgeLengthSpread(shape, dodecahedron) < .08,
            $"Dodecahedron embeds as a regular solid: radius spread {(radii.Max() - radii.Min()) / radii.Average():F3}, edge spread {EdgeLengthSpread(shape, dodecahedron):F3}.");
        var cube = KnownGraphs.Get(KnownGraphKind.Cube); var cubeShape = GraphLayouts.Spectral(cube, false, 1);
        Check(EdgeLengthSpread(cubeShape, cube) < .08 && cubeShape.Select(p => p.Position.Length()).Distinct().Count() > 1, $"Cube embeds as a cube: edge spread {EdgeLengthSpread(cubeShape, cube):F3}.");
        var cycle = KnownGraphs.Get(KnownGraphKind.Cycle); var ring = GraphLayouts.Spectral(cycle, true, 1);
        double[] angles = ring.Select(p => Math.Atan2(p.Y, p.X)).ToArray();
        double step = Enumerable.Range(0, 12).Select(i => Math.Abs(Math.IEEERemainder(angles[(i + 1) % 12] - angles[i], 2 * Math.PI))).Average();
        Check(ring.All(p => p.Z == 0) && Math.Abs(step - Math.PI / 6) < .1 && ring.Select(p => p.Position.Length()).Max() / ring.Select(p => p.Position.Length()).Min() < 1.1,
            $"Flat cycle becomes a regular circle: mean step {step:F3} rad.");
        var chain = GraphLayouts.Spectral(CustomGraphFrom(7, (0, 1), (1, 2), (2, 3), (3, 4), (4, 5), (5, 6)), true, 1);
        bool increasing = Enumerable.Range(0, 6).All(i => chain[i + 1].X > chain[i].X), decreasing = Enumerable.Range(0, 6).All(i => chain[i + 1].X < chain[i].X);
        Check(increasing || decreasing, "A path is ordered along the Fiedler axis.");

        // Несвязный граф, изолированные вершины и пары: компоненты не накладываются.
        var scattered = CustomGraphFrom(12, (0, 1), (1, 2), (2, 0), (3, 4), (5, 6), (6, 7), (7, 5), (8, 9));
        var scatteredShape = GraphLayouts.Spectral(scattered, false, 5);
        var parts = GraphAnalysis.Of(scattered).Components();
        double nearest = double.MaxValue;
        for (int i = 0; i < 12; i++) for (int j = i + 1; j < 12; j++) if (parts[i] != parts[j]) nearest = Math.Min(nearest, Vector3.Distance(scatteredShape[i].Position, scatteredShape[j].Position));
        Check(scatteredShape.All(p => float.IsFinite(p.Position.LengthSquared())) && nearest > .15, $"Components are placed apart: nearest distance {nearest:F3}.");
        Check(GraphLayouts.Spectral(CustomGraphFrom(1), false, 1).Length == 1 && GraphLayouts.Spectral(CustomGraphFrom(2, (0, 1)), true, 1).All(p => p.Z == 0), "One- and two-vertex graphs work.");

        // Итерационный метод совпадает с плотным разложением на невырожденном графе.
        var medium = KnownGraphs.Get(KnownGraphKind.PreferentialAttachment, 150);
        var dense = GraphLayouts.Spectral(medium, true, 1); var iterative = GraphLayouts.Spectral(medium, true, 1, default, 10, 20000);
        double correlation = Correlation(dense.Select(p => (double)p.X).ToArray(), iterative.Select(p => (double)p.X).ToArray());
        Check(Math.Abs(correlation) > .995, $"Subspace iteration reproduces the dense Fiedler coordinate: |r| = {Math.Abs(correlation):F5}.");
        Check(dense.SequenceEqual(GraphLayouts.Spectral(medium, true, 1)) && !dense.SequenceEqual(GraphLayouts.Spectral(medium, true, 2)), "Spectral layout is deterministic; the seed changes only the tie-breaking jitter.");

        // Группы на сети с заданными сообществами должны разделиться в обеих раскладках.
        var network = KnownGraphs.Get(KnownGraphKind.Communities, 1000);
        var spectral = GraphLayouts.Spectral(network, false, 1);
        double spectralRatio = GroupSeparation(spectral, network.Groups);
        Console.WriteLine($"  spectral group separation: {spectralRatio:F3}");
        Check(spectralRatio < .6, $"Spectral layout separates planted communities: {spectralRatio:F3}.");
        var facebook = KnownGraphs.Get(KnownGraphKind.Facebook);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var large = GraphLayouts.Spectral(facebook, false, 1);
        Check(large.All(p => float.IsFinite(p.Position.LengthSquared())) && watch.Elapsed.TotalSeconds < 5, $"Spectral layout of 4 039 vertices: {watch.Elapsed.TotalSeconds:F2} s.");
        var circle = GraphLayouts.Circular(petersenGraph(), false, 3);
        Check(circle.Length == 10 && Math.Abs(circle[0].Position.Length() - circle[5].Position.Length()) < .1 && GraphLayouts.Circular(petersenGraph(), true, 3).All(p => p.Z == 0), "Circular layout.");
        static KnownGraph petersenGraph() => KnownGraphs.Get(KnownGraphKind.Petersen);

        // Начальное расположение в симуляции: без подготовительных шагов, точное продолжение, обратная совместимость.
        var spectralStart = ForceGraphSimulation.Ready(new() { Graph = KnownGraphKind.Dodecahedron, InitialLayout = GraphInitialLayout.Spectral });
        Check(spectralStart.Step == 0 && spectralStart.Particles.SequenceEqual(GraphLayouts.Spectral(dodecahedron, false, 42)), "Spectral start is shown as is, without preparatory steps.");
        var randomStart = ForceGraphSimulation.Ready(new() { Graph = KnownGraphKind.Dodecahedron });
        Check(randomStart.Step == 360, "Random start keeps the preparatory relaxation.");
        var relaxed = ForceGraphSimulation.Advance(spectralStart, 240);
        Check(ForceGraphSimulation.Advance(ForceGraphSimulation.Advance(spectralStart, 100), 140).Particles.SequenceEqual(relaxed.Particles) &&
            EdgeLengthSpread(relaxed.Particles, dodecahedron) < .2, "A spectral start relaxes into a regular solid and resumes exactly.");

        // ForceAtlas2.
        var recommended = GraphLayouts.Recommended(GraphLayoutAlgorithm.ForceAtlas2);
        ForceGraphSettings Atlas(ForceGraphSettings s) => s with { Algorithm = GraphLayoutAlgorithm.ForceAtlas2, Attraction = recommended.Attraction, Repulsion = recommended.Repulsion, Centering = recommended.Centering, Damping = recommended.Damping };
        var atlasStart = ForceGraphSimulation.Initialize(Atlas(new() { Graph = KnownGraphKind.Communities, NodeCount = 1000, Seed = 3 }));
        var atlas = ForceGraphSimulation.Advance(atlasStart, 600);
        Check(ForceGraphSimulation.Advance(ForceGraphSimulation.Advance(atlasStart, 200), 400).Particles.SequenceEqual(atlas.Particles), "ForceAtlas2 resumes exactly across step chunks.");
        double atlasRatio = GroupSeparation(atlas.Particles, network.Groups);
        double springRatio = GroupSeparation(ForceGraphSimulation.Advance(ForceGraphSimulation.Initialize(new() { Graph = KnownGraphKind.Communities, NodeCount = 1000, Seed = 3 }), 600).Particles, network.Groups);
        Console.WriteLine($"  group separation: spectral {spectralRatio:F3}, springs {springRatio:F3}, ForceAtlas2 {atlasRatio:F3}; speed {ForceGraphSimulation.MaximumSpeed(atlas):F3}");
        Check(atlasRatio < .6 && ForceGraphSimulation.MaximumSpeed(atlas) < 4, $"ForceAtlas2 separates communities: {atlasRatio:F3}.");
        var fbAtlas = ForceGraphSimulation.Advance(ForceGraphSimulation.Initialize(Atlas(new() { Graph = KnownGraphKind.Facebook })), 300);
        Check(fbAtlas.Particles.All(p => float.IsFinite(p.Position.LengthSquared()) && p.Position.Length() < 200), "ForceAtlas2 stays finite on SNAP Facebook.");
        var starLeaves = Atlas(ForceGraphSimulation.Ready(new() { Graph = KnownGraphKind.Petersen }));
        var pinned = starLeaves with { Particles = starLeaves.Particles.Select((p, i) => i == 0 ? p with { Pinned = true } : p).ToArray() };
        var moved = ForceGraphSimulation.Advance(pinned, 200);
        Check(moved.Particles[0] == pinned.Particles[0] && !moved.Particles.Skip(1).SequenceEqual(pinned.Particles.Skip(1)), "A pinned vertex does not move under ForceAtlas2.");
        var flat = ForceGraphSimulation.Advance(ForceGraphSimulation.Project(Atlas(ForceGraphSimulation.Ready(new() { Graph = KnownGraphKind.Cube }))), 100);
        Check(flat.Particles.All(p => p.Z == 0 && p.VZ == 0), "Flat mode keeps z at zero under ForceAtlas2.");
        var tuned = new[] { ForceGraphSimulation.Advance(atlasStart with { LinLog = true }, 200), ForceGraphSimulation.Advance(atlasStart with { DissuadeHubs = true }, 200), ForceGraphSimulation.Advance(atlasStart, 200) };
        Check(!tuned[0].Particles.SequenceEqual(tuned[2].Particles) && !tuned[1].Particles.SequenceEqual(tuned[2].Particles), "LinLog and hub dissuasion change the dynamics.");
        // Приближение Barnes–Hut по закону 1/d с массами совпадает с точным перебором.
        var compare = Atlas(ForceGraphSimulation.Initialize(new() { Graph = KnownGraphKind.Communities, NodeCount = 600, Seed = 9 })) with { Theta = .35 };
        var exactStep = ForceGraphSimulation.Advance(compare with { Solver = GraphForceSolver.Exact }, 1).Particles;
        var treeStep = ForceGraphSimulation.Advance(compare with { Solver = GraphForceSolver.BarnesHut }, 1).Particles;
        double error = 0, reference = 0;
        for (int i = 0; i < exactStep.Length; i++) { error += (exactStep[i].Velocity - treeStep[i].Velocity).LengthSquared(); reference += exactStep[i].Velocity.LengthSquared(); }
        Check(Math.Sqrt(error / reference) < .03, $"Barnes–Hut with masses and 1/d matches exact summation: RMS {Math.Sqrt(error / reference):P2}.");
        // Прежний режим пружин не изменился: тот же результат с весами и без (проверка пути без весов).
        var springs = ForceGraphSimulation.Ready(new() { Graph = KnownGraphKind.Dodecahedron });
        Check(ForceGraphSimulation.Advance(springs, 50).Particles.SequenceEqual(ForceGraphSimulation.Advance(springs with { Algorithm = GraphLayoutAlgorithm.Springs, LinLog = true, DissuadeHubs = true }, 50).Particles), "Atlas-only options do not touch the spring model.");

        // JSON и проверка настроек.
        var styled = atlas with { LinLog = true, InitialLayout = GraphInitialLayout.Circular };
        var round = JsonSerializer.Deserialize<ForceGraphSettings>(JsonSerializer.Serialize(styled))!; round.Validate();
        Check(round.Algorithm == GraphLayoutAlgorithm.ForceAtlas2 && round.LinLog && round.InitialLayout == GraphInitialLayout.Circular && round.Particles.SequenceEqual(styled.Particles), "Layout choices survive JSON.");
        var legacy = JsonSerializer.Deserialize<ForceGraphSettings>("{}")!;
        Check(legacy.Algorithm == GraphLayoutAlgorithm.Springs && legacy.InitialLayout == GraphInitialLayout.Random && !legacy.LinLog && !legacy.DissuadeHubs, "Older files read as springs with a random start.");
        try { (springs with { Algorithm = (GraphLayoutAlgorithm)9 }).Validate(); Check(false, "Unknown algorithm is rejected."); } catch (ArgumentException) { Check(true, "Unknown algorithm is rejected."); }
        try { (springs with { InitialLayout = (GraphInitialLayout)9 }).Validate(); Check(false, "Unknown initial layout is rejected."); } catch (ArgumentException) { Check(true, "Unknown initial layout is rejected."); }

        // Панель: смена алгоритма подставляет рекомендуемые силы и сохраняет положения; выбор раскладки применяется сразу.
        var editor = new FractalExplorerWPF.Controls.ForceGraphEditor();
        editor.Load(ForceGraphSimulation.Ready(new() { Graph = KnownGraphKind.Dodecahedron }));
        var before = editor.Capture();
        ((System.Windows.Controls.ComboBox)editor.FindName("AlgorithmBox")).SelectedIndex = (int)GraphLayoutAlgorithm.ForceAtlas2;
        var switched = editor.Capture();
        Check(switched.Algorithm == GraphLayoutAlgorithm.ForceAtlas2 && switched.Attraction == recommended.Attraction && switched.Repulsion == recommended.Repulsion &&
            switched.Particles.SequenceEqual(before.Particles), "Switching the algorithm applies its recommended forces and keeps positions.");
        ((System.Windows.Controls.ComboBox)editor.FindName("AlgorithmBox")).SelectedIndex = (int)GraphLayoutAlgorithm.Springs;
        Check(editor.Capture().Attraction == 2 && editor.Capture().Centering == .12, "Switching back restores the spring forces.");
        ((System.Windows.Controls.ComboBox)editor.FindName("LayoutBox")).SelectedIndex = (int)GraphInitialLayout.Spectral;
        var placed = editor.Capture();
        Check(placed.InitialLayout == GraphInitialLayout.Spectral && placed.Step == 0 && placed.Particles.SequenceEqual(GraphLayouts.Spectral(dodecahedron, false, 42)) && !editor.IsPlaying,
            "Choosing a layout in the panel places it immediately, paused.");
        ((System.Windows.Controls.ComboBox)editor.FindName("LayoutBox")).SelectedIndex = (int)GraphInitialLayout.Circular;
        Check(editor.Capture().Particles.SequenceEqual(GraphLayouts.Circular(dodecahedron, false, 42)), "Circular layout from the panel.");

        // Кадры: спектральная раскладка додекаэдра и Facebook по ForceAtlas2.
        var scene = Fractal3DCatalog.CreateDefaultState(Fractal3DKind.ForceGraph);
        using var renderer = new FractalExplorerWPF.Core.Rendering3D.Fractal3DRenderer();
        async Task SaveAsync(string name, ForceGraphSettings settings)
        {
            scene.ForceGraph = settings with { RenderStyle = GraphRenderStyle.Glow };
            var points = settings.Particles.Select(p => p.Position).ToArray(); var centre = points.Aggregate(Vector3.Zero, (a, b) => a + b) / points.Length;
            scene.TargetX = centre.X; scene.TargetY = centre.Y; scene.TargetZ = centre.Z;
            scene.CameraDistance = (points.Max(p => Vector3.Distance(p, centre)) + settings.VertexRadius) / Math.Sin(scene.FieldOfView * Math.PI / 360) * 1.1;
            var image = await renderer.RenderAsync(scene, 640, 480, null, CancellationToken.None);
            Check(Pixels(image).Distinct().Count() > 20, $"{name}: frame is not blank.");
            WriteLSystemPng(Path.Combine(output, name + ".png"), image);
        }
        await SaveAsync("dodecahedron-spectral", spectralStart);
        await SaveAsync("communities-spectral", ForceGraphSimulation.Initialize(new() { Graph = KnownGraphKind.Communities, NodeCount = 1000, InitialLayout = GraphInitialLayout.Spectral }) with { ColorMetric = GraphMetric.Community });
        await SaveAsync("communities-atlas", atlas with { ColorMetric = GraphMetric.Community });
        await SaveAsync("facebook-atlas", fbAtlas with { ColorMetric = GraphMetric.Degree });
        Console.WriteLine("PASS (force-graph-layouts): spectral solids, components, iteration vs dense, ForceAtlas2 dynamics and Barnes–Hut, panel switching, saves and frames.");
    }

    private static double Correlation(double[] x, double[] y)
    {
        double mx = x.Average(), my = y.Average(), cov = 0, vx = 0, vy = 0;
        for (int i = 0; i < x.Length; i++) { cov += (x[i] - mx) * (y[i] - my); vx += (x[i] - mx) * (x[i] - mx); vy += (y[i] - my) * (y[i] - my); }
        return cov / Math.Sqrt(vx * vy);
    }
}
