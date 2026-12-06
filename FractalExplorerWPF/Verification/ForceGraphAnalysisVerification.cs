using System.IO;
using System.Text.Json;
using FractalExplorerWPF.Core.Graphs;
using FractalExplorerWPF.Core.Rendering3D;
using FractalExplorerWPF.Infrastructure;
using FractalExplorerWPF.Models;

internal static partial class Program
{
    private static KnownGraph CustomGraphFrom(int vertices, params (int, int)[] edges)
    {
        var document = new CustomGraphDocument {
            Name = "Проверка", NextId = vertices,
            Vertices = Enumerable.Range(0, vertices).Select(i => new GraphVertex(i, $"v{i}")).ToArray(),
            Edges = edges.Select(e => new GraphConnection(e.Item1, e.Item2)).ToArray() };
        return KnownGraphs.Get(new ForceGraphSettings { Graph = KnownGraphKind.Custom, CustomGraph = document });
    }

    /// <summary>Метрики, сообщества, приближение, отмена, сохранения и (при наличии Direct3D 11) кадр с окраской и размером по показателю.</summary>
    private static async Task VerifyGraphAnalysisAsync(string[] args)
    {
        string output = ReadOption(args, "--out") ?? Path.Combine(AppContext.BaseDirectory, "GraphAnalysisVerification");
        Directory.CreateDirectory(output); AppPaths.OverrideDataRoot(Path.Combine(output, "Data", Guid.NewGuid().ToString("N")));
        static void Near(double actual, double expected, string message, double tolerance = 1e-9) =>
            Check(Math.Abs(actual - expected) <= tolerance, $"{message}: {actual} vs {expected}.");

        // Граф Петерсена: всё известно аналитически.
        var petersen = KnownGraphs.Get(KnownGraphKind.Petersen); var a = GraphAnalysis.Of(petersen);
        var summary = a.Summary();
        Check(summary.Vertices == 10 && summary.Edges == 15 && summary.Components == 1 && summary.Diameter == 2 && !summary.PathsApproximate && summary.Triangles == 0, "Petersen summary.");
        Near(summary.AveragePath, 15.0 / 9, "Petersen average path"); Near(summary.Density, 1.0 / 3, "Petersen density");
        Check(a.Values(GraphMetric.Coreness).All(v => v == 3) && a.Values(GraphMetric.Clustering).All(v => v == 0), "Petersen coreness and clustering.");
        Check(a.Values(GraphMetric.Closeness).All(v => Math.Abs(v - .6) < 1e-12), "Petersen closeness is 9 / 15.");
        Check(a.Values(GraphMetric.PageRank).All(v => Math.Abs(v - .1) < 1e-9), "Regular graph has uniform PageRank.");
        // 30 несмежных пар с единственным кратчайшим путём через одну вершину → по 3 на вершину, шкала (n−1)(n−2)/2 = 36.
        Check(a.Values(GraphMetric.Betweenness).All(v => Math.Abs(v - 3.0 / 36) < 1e-12), "Petersen betweenness.");

        // K6 и звезда.
        var k6 = GraphAnalysis.Of(KnownGraphs.Get(KnownGraphKind.Complete)).Summary();
        Check(k6.Triangles == 20 && k6.Degeneracy == 5 && k6.Diameter == 1, "K6 triangles, core and diameter.");
        Near(k6.AverageClustering, 1, "K6 clustering"); Near(k6.Transitivity, 1, "K6 transitivity");
        var star = GraphAnalysis.Of(CustomGraphFrom(6, (0, 1), (0, 2), (0, 3), (0, 4), (0, 5)));
        Near(star.Values(GraphMetric.Betweenness)[0], 1, "Star centre carries every pair"); Near(star.Values(GraphMetric.Closeness)[0], 1, "Star centre closeness");
        Check(star.Values(GraphMetric.Betweenness).Skip(1).All(v => v == 0) && star.Values(GraphMetric.Coreness).All(v => v == 1), "Star leaves and 1-core.");
        Check(star.Rank(GraphMetric.PageRank, 0) == 1 && star.Rank(GraphMetric.PageRank, 3) == 2, "Rank uses ties.");

        // Несвязный граф: две компоненты, изолированная вершина, отдельный треугольник.
        var split = GraphAnalysis.Of(CustomGraphFrom(8, (0, 1), (1, 2), (2, 3), (3, 0), (1, 3), (4, 5), (5, 6), (6, 4)));
        var parts = split.Components(); var sizes = split.ComponentSizes();
        Check(sizes.SequenceEqual([4, 3, 1]) && parts[0] == 0 && parts[4] == 1 && parts[7] == 2, "Components are numbered by size.");
        Check(split.Values(GraphMetric.Closeness)[7] == 0 && split.Values(GraphMetric.Closeness)[4] > 0, "Isolated vertex has zero closeness.");
        var splitSummary = split.Summary();
        Check(splitSummary.Isolated == 1 && splitSummary.Components == 3 && splitSummary.Triangles == 3 && splitSummary.LargestComponent == 4, "Disconnected summary.");
        Check(split.Normalized(GraphMetric.Component).Max() <= 1 && split.Normalized(GraphMetric.PageRank).All(v => v is >= 0 and <= 1), "Normalised channels stay in 0…1.");

        // Louvain: две клики по пять вершин с одним мостом. Q известна: 2·(10/21 − (1/2)²).
        var cliques = GraphAnalysis.Of(CustomGraphFrom(10, [.. Enumerable.Range(0, 5).SelectMany(i => Enumerable.Range(i + 1, 4 - i).Select(j => (i, j))),
            .. Enumerable.Range(5, 5).SelectMany(i => Enumerable.Range(i + 1, 9 - i).Select(j => (i, j))), (0, 5)]));
        var two = cliques.Communities();
        Check(two.Count == 2 && two.Labels.Take(5).Distinct().Count() == 1 && two.Labels.Skip(5).Distinct().Count() == 1 && two.Labels[0] != two.Labels[9], "Louvain splits two cliques.");
        Near(two.Modularity, 2 * (10.0 / 21 - .25), "Louvain modularity of two cliques");
        var noEdges = GraphAnalysis.Of(CustomGraphFrom(4)).Communities();
        Check(noEdges.Count == 4 && noEdges.Modularity == 0, "Edgeless graph: singletons.");

        // Сеть с заданными четырьмя сообществами: найденные группы должны совпадать с ними почти полностью.
        var network = KnownGraphs.Get(KnownGraphKind.Communities, 1000); var found = GraphAnalysis.Of(network).Communities();
        int agreed = 0;
        foreach (var group in found.Labels.Select((label, i) => (label, planted: network.Groups[i])).GroupBy(x => x.label))
            agreed += group.GroupBy(x => x.planted).Max(g => g.Count());
        Check(found.Modularity > .3 && agreed >= 950 && found.Sizes[0] >= found.Sizes[^1], $"Louvain recovers planted communities: modularity {found.Modularity:F3}, purity {agreed}/1000.");
        Check(found.Labels.SequenceEqual(GraphAnalysis.Create(network, 1000, 384).Communities().Labels), "Louvain is deterministic across instances.");

        // Приближение: те же показатели от выборки источников против точного расчёта на сети с хабами.
        var scaleFree = KnownGraphs.Get(KnownGraphKind.PreferentialAttachment, 1500);
        var exact = GraphAnalysis.Create(scaleFree, 5000, 384); var sampled = GraphAnalysis.Create(scaleFree, 1000, 256);
        Check(!exact.IsApproximate && sampled.IsApproximate, "Sampling threshold is reported.");
        foreach (var metric in new[] { GraphMetric.Betweenness, GraphMetric.Closeness })
        {
            double[] x = exact.Values(metric), y = sampled.Values(metric);
            double mx = x.Average(), my = y.Average(), cov = 0, vx = 0, vy = 0;
            for (int i = 0; i < x.Length; i++) { cov += (x[i] - mx) * (y[i] - my); vx += (x[i] - mx) * (x[i] - mx); vy += (y[i] - my) * (y[i] - my); }
            double correlation = cov / Math.Sqrt(vx * vy);
            int overlap = x.Select((v, i) => (v, i)).OrderByDescending(p => p.v).Take(20).Select(p => p.i).Intersect(y.Select((v, i) => (v, i)).OrderByDescending(p => p.v).Take(20).Select(p => p.i)).Count();
            Check(correlation > .9 && overlap >= 14, $"Sampled {metric}: correlation {correlation:F3}, top-20 overlap {overlap}.");
        }
        var path = (exact.Summary(), sampled.Summary());
        Check(path.Item2.Diameter <= path.Item1.Diameter && path.Item2.Diameter >= path.Item1.Diameter - 1 && Math.Abs(path.Item1.AveragePath - path.Item2.AveragePath) < .1 && path.Item2.PathsApproximate,
            $"Sampled paths: diameter {path.Item2.Diameter} vs {path.Item1.Diameter}, mean {path.Item2.AveragePath:F3} vs {path.Item1.AveragePath:F3}.");

        // Детерминизм на крупной сети: два независимых экземпляра дают одинаковые массивы, независимо от числа ядер.
        var facebook = KnownGraphs.Get(KnownGraphKind.Facebook);
        var one = GraphAnalysis.Create(facebook, 1000, 384); var again = GraphAnalysis.Create(facebook, 1000, 384);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        foreach (var metric in Enum.GetValues<GraphMetric>())
            Check(one.Values(metric).SequenceEqual(again.Values(metric)), $"Facebook {metric} is reproducible.");
        var big = one.Summary();
        Check(big.Vertices == 4039 && big.Edges == 88234 && big.Components == 1 && big.Triangles == 1612010, $"SNAP Facebook has 1 612 010 triangles: {big.Triangles}.");
        Check(Math.Abs(big.AverageClustering - .6055) < .001 && Math.Abs(big.Transitivity - .5192) < .001 && big.Diameter is >= 7 and <= 8 && big.Degeneracy == 115,
            $"SNAP Facebook published statistics: C̄ {big.AverageClustering:F4}, T {big.Transitivity:F4}, diameter ≥ {big.Diameter}, core {big.Degeneracy}.");
        Check(watch.Elapsed.TotalSeconds < 30, $"All metrics of a 4 039-vertex network finish in reasonable time: {watch.Elapsed.TotalSeconds:F1} s.");

        // Максимальный размер: 10 000 вершин и 200 000 рёбер.
        var large = KnownGraphs.Get(KnownGraphKind.PreferentialAttachment, 10000); var largeAnalysis = GraphAnalysis.Create(large, 1000, 384);
        watch.Restart();
        foreach (var metric in Enum.GetValues<GraphMetric>()) Check(largeAnalysis.Values(metric).All(double.IsFinite), $"10 000 vertices: {metric} is finite.");
        Check(watch.Elapsed.TotalSeconds < 60, $"All metrics of a 10 000-vertex network: {watch.Elapsed.TotalSeconds:F1} s.");

        // Отмена ничего не кэширует.
        var cancelled = GraphAnalysis.Create(facebook, 1000, 384); using (var cancellation = new CancellationTokenSource())
        {
            cancellation.Cancel();
            try { cancelled.Values(GraphMetric.Betweenness, cancellation.Token); Check(false, "A cancelled computation throws."); }
            catch (OperationCanceledException) { }
            Check(!cancelled.IsReady(GraphMetric.Betweenness) && cancelled.Values(GraphMetric.Betweenness).Length == 4039, "A cancelled computation leaves no partial result.");
        }

        // Размеры и каналы цвета для отрисовки.
        var plain = ForceGraphSimulation.Ready(new() { Graph = KnownGraphKind.Petersen });
        Check(GraphAnalysis.ColorChannel(plain, petersen) is null && GraphAnalysis.SizeScales(plain, petersen) is null, "Defaults keep the old degree colouring and uniform size.");
        var styled = plain with { ColorMetric = GraphMetric.Betweenness, SizeMetric = GraphMetric.PageRank };
        var channel = GraphAnalysis.ColorChannel(styled, petersen)!; var scales = GraphAnalysis.SizeScales(styled, petersen)!;
        Check(channel.Length == 10 && scales.All(s => s is >= GraphAnalysis.MinimumScale and <= GraphAnalysis.MaximumScale), "Colour channel and size scales have the right range.");
        var visual = ForceGraphVisualData.Build(styled with { Selected = 2 }, CancellationToken.None);
        Check(Enumerable.Range(0, 10).All(i => visual.Vertices[i * 2 + 1].X == channel[i] && Math.Abs(visual.Vertices[i * 2].W - (float)styled.VertexRadius * scales[i] * (i == 2 ? 1.3f : 1)) < 1e-6),
            "Visual data carries the chosen metric and size.");
        var geometry = ForceGraphGeometry.Build(styled, CancellationToken.None);
        Check(Enumerable.Range(0, 10).All(i => geometry.Capsules[i * 3 + 2].X == channel[i] && Math.Abs(geometry.Capsules[i * 3].W - (float)styled.VertexRadius * scales[i]) < 1e-6), "Volume capsules carry the same channels.");
        var legacy = ForceGraphVisualData.Build(plain, CancellationToken.None);
        Check(Enumerable.Range(0, 10).All(i => legacy.Vertices[i * 2 + 1].X == 1 && legacy.Vertices[i * 2].W == (float)plain.VertexRadius), "Default visual data is unchanged for regular graphs.");

        // Запись сообществ в группы.
        var grouped = GraphEditing.ApplyGroups(plain, Enumerable.Range(0, 10).Select(i => i == 0 ? 400 : i % 3).ToArray());
        grouped.Validate();
        Check(grouped.Graph == KnownGraphKind.Custom && grouped.Particles.SequenceEqual(plain.Particles) && grouped.CustomGraph!.Vertices[0].Group == 255 && grouped.CustomGraph.Vertices[4].Group == 1 &&
            KnownGraphs.Get(grouped).Edges.SequenceEqual(petersen.Edges), "Communities become groups of an editable copy; layout and links stay exact.");
        Check(GraphAnalysis.Of(KnownGraphs.Get(grouped)) != a && KnownGraphs.Get(grouped).Groups[0] == 255, "Edited graph has its own analysis cache.");
        var again2 = GraphEditing.ApplyGroups(grouped, grouped.CustomGraph!.Vertices.Select(v => v.Group).ToArray());
        Check(ReferenceEquals(again2, grouped), "Applying unchanged groups is a no-op.");
        try { GraphEditing.ApplyGroups(plain, [1, 2]); Check(false, "Wrong label count is rejected."); } catch (ArgumentException) { Check(true, "Wrong label count is rejected."); }

        // Совместимость JSON: старые файлы без полей читаются прежним видом; новые поля возвращаются точно.
        var oldJson = JsonSerializer.Serialize(plain); using (var doc = JsonDocument.Parse(oldJson))
            Check(!doc.RootElement.TryGetProperty("SizeMetric", out _), "Default size metric is not written.");
        var old = JsonSerializer.Deserialize<ForceGraphSettings>(oldJson.Replace("\"ColorMetric\": 0,", "").Replace("\"ColorMetric\":0,", ""))!; old.Validate();
        Check(old.ColorMetric == GraphMetric.Degree && old.SizeMetric is null, "Older saves read as degree colouring and uniform size.");
        var round = JsonSerializer.Deserialize<ForceGraphSettings>(JsonSerializer.Serialize(styled))!; round.Validate();
        Check(round.ColorMetric == GraphMetric.Betweenness && round.SizeMetric == GraphMetric.PageRank && round.Particles.SequenceEqual(styled.Particles), "Metric choice survives JSON.");
        try { (plain with { ColorMetric = (GraphMetric)99 }).Validate(); Check(false, "Unknown colour metric is rejected."); } catch (ArgumentException) { Check(true, "Unknown colour metric is rejected."); }
        try { (plain with { SizeMetric = (GraphMetric)99 }).Validate(); Check(false, "Unknown size metric is rejected."); } catch (ArgumentException) { Check(true, "Unknown size metric is rejected."); }

        // Панель: выбор показателей читается в настройки, сообщает окну о смене цвета и загружается обратно.
        var editor = new FractalExplorerWPF.Controls.ForceGraphEditor(); int raised = 0;
        editor.ColorMetricChanged += (_, _) => raised++;
        editor.Load(plain);
        ((System.Windows.Controls.ComboBox)editor.FindName("ColorMetricBox")).SelectedIndex = (int)GraphMetric.Closeness;
        ((System.Windows.Controls.ComboBox)editor.FindName("SizeMetricBox")).SelectedIndex = (int)GraphMetric.Clustering + 1;
        var captured = editor.Capture();
        Check(raised == 1 && captured.ColorMetric == GraphMetric.Closeness && captured.SizeMetric == GraphMetric.Clustering, "Panel reads colour/size metric and reports the colour change once.");
        ((System.Windows.Controls.ComboBox)editor.FindName("SizeMetricBox")).SelectedIndex = 0;
        Check(editor.Capture().SizeMetric is null, "First size entry means uniform size.");
        ((System.Windows.Controls.Expander)editor.FindName("AnalysisExpander")).IsExpanded = true;
        editor.Load(styled with { Selected = 3 });
        Check(editor.Capture().ColorMetric == GraphMetric.Betweenness && editor.Capture().SizeMetric == GraphMetric.PageRank && raised == 1, "Loading settings restores the choice without a colour-change event.");
        Check(((System.Windows.Controls.TextBlock)editor.FindName("SelectedMetrics")).Text.Contains("k-оболочка 3"), "Selected-vertex metrics are shown.");
        editor.Load(ForceGraphSimulation.Ready(new() { Graph = KnownGraphKind.Cube }));
        Check(((System.Windows.Controls.Button)editor.FindName("ApplyGroupsButton")).IsEnabled == false, "Group button is disabled until communities are found.");

        // Сцена и GPU: показатель меняет кадр во всех трёх видах; камера не перестраивает буферы.
        var scene = Fractal3DCatalog.CreateDefaultState(Fractal3DKind.ForceGraph);
        scene.ForceGraph = ForceGraphSimulation.Ready(new() { Graph = KnownGraphKind.Communities, NodeCount = 400 }); scene.ColoringMode = Fractal3DColoringMode.OrbitTrap;
        {
            // Камера по умолчанию рассчитана на малый пример: вписываем сеть, чтобы PNG показывал граф целиком.
            var points = scene.ForceGraph.Particles.Select(p => p.Position).ToArray();
            var centre = points.Aggregate(System.Numerics.Vector3.Zero, (sum, p) => sum + p) / points.Length;
            scene.TargetX = centre.X; scene.TargetY = centre.Y; scene.TargetZ = centre.Z;
            scene.CameraDistance = (points.Max(p => System.Numerics.Vector3.Distance(p, centre)) + scene.ForceGraph.VertexRadius) / Math.Sin(scene.FieldOfView * Math.PI / 360) * 1.1;
        }
        using var renderer = new Fractal3DRenderer();
        foreach (var style in new[] { GraphRenderStyle.Fast, GraphRenderStyle.Solid, GraphRenderStyle.Glow })
        {
            scene.ForceGraph = scene.ForceGraph with { RenderStyle = style, ColorMetric = GraphMetric.Degree, SizeMetric = null };
            byte[] baseline = Pixels(await renderer.RenderAsync(scene, 640, 480, null, CancellationToken.None));
            scene.ForceGraph = scene.ForceGraph with { ColorMetric = GraphMetric.Community };
            var colored = await renderer.RenderAsync(scene, 640, 480, null, CancellationToken.None);
            Check(!baseline.SequenceEqual(Pixels(colored)), $"{style}: community colouring changes the frame.");
            if (style == GraphRenderStyle.Fast) WriteLSystemPng(Path.Combine(output, "communities.png"), colored);
            scene.ForceGraph = scene.ForceGraph with { SizeMetric = GraphMetric.Betweenness };
            var sized = await renderer.RenderAsync(scene, 640, 480, null, CancellationToken.None);
            Check(!Pixels(colored).SequenceEqual(Pixels(sized)), $"{style}: size metric changes the frame.");
            if (style == GraphRenderStyle.Fast) WriteLSystemPng(Path.Combine(output, "betweenness-size.png"), sized);
        }
        scene.ForceGraph = scene.ForceGraph with { RenderStyle = GraphRenderStyle.Fast };
        await renderer.RenderAsync(scene, 160, 120, null, CancellationToken.None);
        int uploads = renderer.GraphRasterUploads; var orbit = scene.Clone(); orbit.CameraYaw += 25;
        await renderer.RenderAsync(orbit, 160, 120, null, CancellationToken.None);
        Check(renderer.GraphRasterUploads == uploads, "Rotating the camera does not rebuild metric buffers.");
        Console.WriteLine("PASS (force-graph-analysis): exact metrics, Louvain, sampling vs exact, reproducibility, cancellation, rendering channels, groups, saves and GPU frames.");
    }
}
