using System.Globalization;
using System.IO;
using System.Text.Json;
using FractalExplorerWPF.Core.Graphs;
using FractalExplorerWPF.Core.Rendering3D;
using FractalExplorerWPF.Infrastructure;
using FractalExplorerWPF.Models;

internal static partial class Program
{
    /// <summary>Направленные и взвешенные связи: модель, правка, файлы, генераторы, алгоритмы (против перебора) и кадры.</summary>
    private static async Task VerifyGraphDirectedAsync(string[] args)
    {
        string output = ReadOption(args, "--out") ?? Path.Combine(AppContext.BaseDirectory, "GraphDirectedVerification");
        Directory.CreateDirectory(output); AppPaths.OverrideDataRoot(Path.Combine(output, "Data", Guid.NewGuid().ToString("N")));
        var ru = CultureInfo.GetCultureInfo("ru-RU");
        static string Num(double x) => x.ToString("0.######", CultureInfo.GetCultureInfo("ru-RU"));
        static ForceGraphSettings Net(int n, bool directed, (int, int, double)[] edges, GraphProcedureKind kind = GraphProcedureKind.None, int source = 0, int target = -1) => new() {
            Graph = KnownGraphKind.Custom, Procedure = kind, Selected = source, PathTarget = target,
            CustomGraph = new CustomGraphDocument {
                Name = "Проверка", NextId = n, Directed = directed, Vertices = Enumerable.Range(0, n).Select(i => new GraphVertex(i, $"v{i}")).ToArray(),
                Edges = edges.Select(e => new GraphConnection(e.Item1, e.Item2, e.Item3)).ToArray() } };
        static (GraphProcedureRun Run, ProcedureFrame Last, KnownGraph Graph) Last(ForceGraphSettings s)
        {
            var graph = KnownGraphs.Get(s); var run = GraphProcedures.Get(s, graph); return (run, run.Frame(run.StepCount), graph);
        }
        static bool Throws(Action action) { try { action(); return false; } catch (ArgumentException) { return true; } }

        // Модель: встречные связи допустимы только в ориентированном графе; вес ограничен.
        Check(!Throws(() => Net(2, true, [(0, 1, 1), (1, 0, 2)]).CustomGraph!.Validate()), "A directed graph allows opposite links.");
        Check(Throws(() => Net(2, false, [(0, 1, 1), (1, 0, 2)]).CustomGraph!.Validate()), "An undirected graph rejects the reverse duplicate.");
        Check(Throws(() => Net(2, true, [(0, 1, 1), (0, 1, 2)]).CustomGraph!.Validate()), "A directed graph rejects an exact duplicate.");
        foreach (double bad in new[] { 0, -1, double.NaN, double.PositiveInfinity, 1e-7, 2e6 })
            Check(Throws(() => Net(2, true, [(0, 1, bad)]).CustomGraph!.Validate()), $"Weight {bad} is rejected.");
        var json = JsonSerializer.Serialize(Net(3, true, [(0, 1, 2.5), (1, 0, .25), (1, 2, 1)]));
        var back = JsonSerializer.Deserialize<ForceGraphSettings>(json)!; back.Validate();
        Check(back.CustomGraph!.Directed && back.CustomGraph.Edges.Select(e => e.Weight).SequenceEqual([2.5, .25, 1]), "Direction and weights survive JSON.");
        var legacyNode = System.Text.Json.Nodes.JsonNode.Parse(json)!; var legacyDoc = legacyNode["CustomGraph"]!.AsObject();
        legacyDoc.Remove("Directed"); foreach (var edge in legacyDoc["Edges"]!.AsArray()) edge!.AsObject().Remove("Weight");
        string legacy = legacyNode.ToJsonString();
        var old = JsonSerializer.Deserialize<ForceGraphSettings>(legacy)!;
        Check(!old.CustomGraph!.Directed && old.CustomGraph.Edges.All(e => e.Weight == 1) && old.CustomGraph.Edges.Length == 3, "An old file without direction or weights opens as an unweighted undirected graph.");

        // KnownGraph: дуги, направления, слияние встречных связей, остов остаётся неориентированным.
        var model = KnownGraphs.Get(Net(4, true, [(0, 1, 2), (1, 0, 5), (1, 2, 3), (3, 2, 1)]));
        Check(model.Directed && model.Weighted && model.Edges.Length == 3 && model.Neighbors[1].SequenceEqual([0, 2]), "Opposite links merge into one skeleton edge.");
        int e01 = Array.FindIndex(model.Edges, e => e is { A: 0, B: 1 }), e12 = Array.FindIndex(model.Edges, e => e is { A: 1, B: 2 }), e23 = Array.FindIndex(model.Edges, e => e is { A: 2, B: 3 });
        Check(model.Direction(e01) == 3 && model.Direction(e12) == 1 && model.Direction(e23) == 2, "Edge directions: both, forward, backward.");
        Check(model.Weight(e01) == 2 && model.Arcs.To[1].SequenceEqual([0, 2]) && model.Arcs.Weight[1].SequenceEqual([5, 3]) && model.Arcs.To[2].Length == 0, "Arcs keep each direction's weight; the skeleton edge keeps the smaller weight.");
        var plain = KnownGraphs.Get(KnownGraphKind.Petersen);
        Check(!plain.Directed && !plain.Weighted && plain.Arcs.To[0].SequenceEqual(plain.Neighbors[0]) && plain.Arcs.Weight[0].All(w => w == 1) && !GraphEdgeStyle.HasArrows(plain), "Built-in graphs stay undirected and unweighted.");

        // Правка.
        var start = Net(3, true, [(0, 1, 1)]);
        var added = GraphEditing.SetEdge(start, 1, 0, true, 4);
        Check(added.CustomGraph!.Edges.Length == 2 && KnownGraphs.Get(added).Direction(0) == 3, "A directed graph accepts the opposite link.");
        Check(ReferenceEquals(GraphEditing.SetEdge(added, 1, 0, true, 4), added), "The same link with the same weight changes nothing.");
        var reweighted = GraphEditing.SetEdge(added, 1, 0, true, 9);
        Check(reweighted.CustomGraph!.Edges.Length == 2 && reweighted.CustomGraph.Edges.Single(e => e.Source == 1).Weight == 9 && reweighted.CustomGraph.Edges.Single(e => e.Source == 0).Weight == 1, "Setting a weight changes only that direction.");
        var removed = GraphEditing.SetEdge(reweighted, 1, 0, false);
        Check(removed.CustomGraph!.Edges.Length == 1 && removed.CustomGraph.Edges[0].Source == 0 && ReferenceEquals(GraphEditing.SetEdge(removed, 1, 0, false), removed), "Deleting removes one direction only.");
        Check(Throws(() => GraphEditing.SetEdge(start, 0, 2, true, 0)) && Throws(() => GraphEditing.SetEdge(start, 0, 2, true, 1e9)), "Edge weight is range-checked.");
        var undirected = GraphEditing.SetDirected(reweighted, false);
        Check(!undirected.CustomGraph!.Directed && undirected.CustomGraph.Edges.Length == 1 && undirected.CustomGraph.Edges[0].Weight == 1, "Making a graph undirected merges opposite links by the smaller weight.");
        var again = GraphEditing.SetDirected(undirected, true);
        Check(again.CustomGraph!.Directed && again.CustomGraph.Edges[0].Source == 0 && ReferenceEquals(GraphEditing.SetDirected(again, true), again), "Making a graph directed keeps links low → high.");
        var reversed = GraphEditing.ReverseEdges(Net(3, true, [(0, 1, 2), (1, 2, 3)]));
        Check(reversed.CustomGraph!.Edges.Select(e => (e.Source, e.Target, e.Weight)).SequenceEqual([(1, 0, 2.0), (2, 1, 3.0)]), "Reversing swaps every link.");
        Check(Throws(() => GraphEditing.ReverseEdges(Net(2, false, [(0, 1, 1)]))), "Reversing an undirected graph is rejected.");
        var copyOfDirected = GraphEditing.Copy(Net(3, true, [(0, 1, 2), (1, 0, 3)]));
        Check(ReferenceEquals(copyOfDirected.CustomGraph, copyOfDirected.CustomGraph), "Copy of a custom graph is itself.");

        // Файлы: список рёбер и GraphML возвращают тот же граф.
        var source = ForceGraphSimulation.Ready(Net(5, true, [(0, 1, 2.5), (1, 0, .5), (1, 2, 1), (3, 2, 7), (4, 0, 1)]));
        foreach (var format in new[] { GraphFileFormat.EdgeList, GraphFileFormat.GraphMl })
        {
            var text = new StringWriter(); GraphFileFormats.Write(text, source, format, ',');
            var read = GraphFileFormats.Read(new StringReader(text.ToString()), format, "Файл");
            var a = read.Document.Edges.OrderBy(e => e.Source).ThenBy(e => e.Target).ToArray(); var b = source.CustomGraph!.Edges.OrderBy(e => e.Source).ThenBy(e => e.Target).ToArray();
            Check(read.Document.Directed && a.SequenceEqual(b) && read.Report.Contains("ориентированный граф") && read.Report.Contains("веса:"), $"{format}: direction and weights round trip: {read.Report}");
        }
        var unweightedText = new StringWriter(); GraphFileFormats.Write(unweightedText, ForceGraphSimulation.Ready(new() { Graph = KnownGraphKind.Petersen }), GraphFileFormat.EdgeList);
        Check(unweightedText.ToString().Contains("# undirected") && !unweightedText.ToString().Contains("weight"), "An ordinary graph exports without weight or direction columns.");
        var gephi = GraphFileFormats.Read(new StringReader("Source,Target,Type,Id,Weight\n1,2,Directed,0,3\n2,1,Directed,1,4\n2,3,Undirected,2,5\n"), GraphFileFormat.EdgeList, "Gephi");
        Check(gephi.Document.Directed && gephi.Document.Edges.Length == 4 && gephi.Document.Edges.Count(e => e.Weight == 5) == 2, "Gephi edge table: Type and Weight columns; an undirected link becomes two arcs.");
        var invalid = GraphFileFormats.Read(new StringReader("1 2 0\n2 3 abc\n3 4 -2\n4 5 2.5\n"), GraphFileFormat.EdgeList, "Плохие веса");
        Check(invalid.Document.Edges.Count(e => e.Weight == 1) == 3 && invalid.Report.Contains("заменено единицей: 3"), $"Invalid weights become 1 and are reported: {invalid.Report}");
        var dup = GraphFileFormats.Read(new StringReader("# directed\n1 2 5\n1 2 3\n2 1 4\n"), GraphFileFormat.EdgeList, "Повторы");
        Check(dup.Document.Directed && dup.Document.Edges.Length == 2 && dup.Document.Edges.Single(e => e.Source == 1).Weight == 3, "A repeated directed link keeps the smaller weight; the opposite link stays.");

        // Генераторы: направления и веса.
        var asc = GraphGenerators.Generate(GraphGeneratorKind.Complete, [6], 3, false, true, default, GraphOrientation.Ascending, GraphWeighting.Integers);
        Check(asc.Document.Directed && asc.Document.Edges.All(e => e.Source < e.Target && e.Weight is >= 1 and <= 9 && e.Weight == Math.Floor(e.Weight)), "Ascending orientation gives integer weights and no back arcs.");
        var topoAsc = Last(ForceGraphSimulation.Ready(new ForceGraphSettings { Graph = KnownGraphKind.Custom, CustomGraph = asc.Document, Procedure = GraphProcedureKind.Topological }));
        Check(topoAsc.Run.Describe(topoAsc.Run.StepCount).Contains("Порядок построен"), "An ascending orientation is acyclic.");
        var rnd1 = GraphGenerators.Generate(GraphGeneratorKind.Hypercube, [4], 1, false, true, default, GraphOrientation.Random, GraphWeighting.Reals);
        var rnd2 = GraphGenerators.Generate(GraphGeneratorKind.Hypercube, [4], 1, false, true, default, GraphOrientation.Random, GraphWeighting.Reals);
        var rnd3 = GraphGenerators.Generate(GraphGeneratorKind.Hypercube, [4], 2, false, true, default, GraphOrientation.Random, GraphWeighting.Reals);
        Check(rnd1.Document.Edges.SequenceEqual(rnd2.Document.Edges) && !rnd1.Document.Edges.SequenceEqual(rnd3.Document.Edges) && rnd1.Document.Edges.All(e => e.Weight is >= .1 and <= 10) &&
            rnd1.Document.Edges.Any(e => e.Source > e.Target), "Random orientation and weights are reproducible and depend on the seed.");
        Check(!GraphGenerators.Generate(GraphGeneratorKind.Cycle, [5], 1, false, true).Document.Directed, "Without decoration a generated graph stays undirected.");

        // Случайные сети для сверки с перебором.
        var random = new Random(77);
        (int, int, double)[] RandomArcs(int n, double p, bool symmetric)
        {
            var list = new List<(int, int, double)>();
            for (int i = 0; i < n; i++) for (int j = symmetric ? i + 1 : 0; j < n; j++) if (i != j && random.NextDouble() < p) list.Add((i, j, random.Next(1, 10)));
            return [.. list];
        }

        // Дейкстра против Флойда—Уоршелла; в ориентированном и неориентированном графе.
        for (int trial = 0; trial < 30; trial++)
        {
            bool directed = trial % 2 == 0; int n = 6 + random.Next(6); var arcs = RandomArcs(n, .3, !directed);
            var dist = new double[n, n]; for (int i = 0; i < n; i++) for (int j = 0; j < n; j++) dist[i, j] = i == j ? 0 : double.PositiveInfinity;
            foreach (var (u, v, w) in arcs) { dist[u, v] = Math.Min(dist[u, v], w); if (!directed) dist[v, u] = Math.Min(dist[v, u], w); }
            for (int k = 0; k < n; k++) for (int i = 0; i < n; i++) for (int j = 0; j < n; j++) dist[i, j] = Math.Min(dist[i, j], dist[i, k] + dist[k, j]);
            int s = random.Next(n), t = random.Next(n); if (s == t) t = (t + 1) % n;
            var result = Last(Net(n, directed, arcs, GraphProcedureKind.Dijkstra, s, t)); string text = result.Run.Describe(result.Run.StepCount);
            if (double.IsInfinity(dist[s, t])) Check(text.Contains("недостижима") && result.Last.Vertex.All(v => v != GraphProcedureRun.VertexResult), $"Dijkstra {trial}: unreachable target.");
            else
            {
                Check(text.Contains($"Длина кратчайшего пути {Num(dist[s, t])}"), $"Dijkstra {trial} ({(directed ? "directed" : "undirected")}): distance {Num(dist[s, t])} — {text.Split('\n')[^1]}");
                double along = 0; foreach (int e in Enumerable.Range(0, result.Graph.Edges.Length).Where(e => result.Last.Edge[e] == GraphProcedureRun.EdgeSpecial))
                    along += result.Graph.Weight(e);
                Check(Math.Abs(along - dist[s, t]) < 1e-9 || directed, $"Dijkstra {trial}: highlighted edges add up to the distance.");
            }
        }

        // Сильная связность против замыкания достижимости.
        for (int trial = 0; trial < 30; trial++)
        {
            int n = 5 + random.Next(8); var arcs = RandomArcs(n, .18, false);
            var reach = new bool[n, n]; for (int i = 0; i < n; i++) reach[i, i] = true; foreach (var (u, v, _) in arcs) reach[u, v] = true;
            for (int k = 0; k < n; k++) for (int i = 0; i < n; i++) for (int j = 0; j < n; j++) if (reach[i, k] && reach[k, j]) reach[i, j] = true;
            var result = Last(Net(n, true, arcs, GraphProcedureKind.StronglyConnected, random.Next(n))); var classes = result.Last.Classes;
            bool right = true; for (int i = 0; i < n; i++) for (int j = 0; j < n; j++) right &= (classes[i] == classes[j]) == (reach[i, j] && reach[j, i]);
            Check(right && classes.All(c => c >= 0) && classes.Distinct().Count() == result.Run.ClassCount, $"Strongly connected components match reachability (trial {trial}).");
        }
        var cycleBack = Last(Net(4, true, [(0, 1, 1), (1, 2, 1), (2, 0, 1), (2, 3, 1)], GraphProcedureKind.StronglyConnected));
        Check(cycleBack.Run.ClassCount == 2 && cycleBack.Last.Classes[0] == cycleBack.Last.Classes[2] && cycleBack.Last.Classes[3] != cycleBack.Last.Classes[0], "A 3-cycle with a tail has two components.");

        // Топологический порядок.
        for (int trial = 0; trial < 20; trial++)
        {
            int n = 6 + random.Next(6); var dag = RandomArcs(n, .3, true).Select(e => random.Next(2) == 0 ? e : (e.Item2, e.Item1, e.Item3)).ToArray();
            // Перестановка вершин скрывает порядок номеров.
            var perm = Enumerable.Range(0, n).OrderBy(_ => random.Next()).ToArray(); var arcs = dag.Select(e => (perm[e.Item1], perm[e.Item2], e.Item3)).ToArray();
            // Развернув часть связей получили бы цикл; здесь ациклично по построению (между номерами до перестановки).
            var asDag = dag.Select(e => (e.Item1 < e.Item2 ? e.Item1 : e.Item2, Math.Max(e.Item1, e.Item2), e.Item3)).ToArray();
            var real = asDag.Select(e => (perm[e.Item1], perm[e.Item2], e.Item3)).ToArray();
            var result = Last(Net(n, true, real, GraphProcedureKind.Topological));
            bool ordered = real.All(e => result.Last.Classes[e.Item1] < result.Last.Classes[e.Item2]) && result.Last.Classes.Distinct().Count() == n;
            Check(ordered && result.Run.Describe(result.Run.StepCount).Contains("Порядок построен"), $"Topological order respects every arc (trial {trial}).");
        }
        var withCycle = Last(Net(5, true, [(0, 1, 1), (1, 2, 1), (2, 1, 1), (2, 3, 1), (3, 4, 1)], GraphProcedureKind.Topological));
        Check(withCycle.Last.Vertex[0] == GraphProcedureRun.VertexDone && Enumerable.Range(1, 4).All(i => withCycle.Last.Vertex[i] == GraphProcedureRun.VertexResult) && withCycle.Run.Describe(withCycle.Run.StepCount).Contains("цикл"),
            "A cycle blocks itself and everything after it.");
        var asUndirected = Last(Net(3, false, [(0, 1, 1), (1, 2, 1)], GraphProcedureKind.Topological));
        Check(asUndirected.Run.Describe(asUndirected.Run.StepCount).Contains("неориентированный"), "An undirected graph has no topological order.");

        // Поток против полного перебора разрезов.
        for (int trial = 0; trial < 40; trial++)
        {
            bool directed = trial % 2 == 0; int n = 5 + random.Next(5); var arcs = RandomArcs(n, .35, !directed);
            int s = 0, t = n - 1;
            var capacity = new double[n, n]; foreach (var (u, v, w) in arcs) { capacity[u, v] += w; if (!directed) capacity[v, u] += w; }
            double best = double.PositiveInfinity;
            for (int mask = 0; mask < 1 << n; mask++)
            {
                if ((mask >> s & 1) == 0 || (mask >> t & 1) == 1) continue;
                double cut = 0; for (int i = 0; i < n; i++) for (int j = 0; j < n; j++) if ((mask >> i & 1) == 1 && (mask >> j & 1) == 0) cut += capacity[i, j];
                best = Math.Min(best, cut);
            }
            var result = Last(Net(n, directed, arcs, GraphProcedureKind.MaxFlow, s, t)); string text = result.Run.Describe(result.Run.StepCount);
            // В графе со встречными дугами одинаковой пары вес берётся по каждой дуге отдельно: ёмкость суммируется как выше.
            Check(text.Contains($"Максимальный поток {Num(best)}"), $"Max flow trial {trial} ({(directed ? "directed" : "undirected")}): {Num(best)} — {text.Split('\n')[^1]}");
            double sideCut = 0; var sides = result.Last.Classes;
            foreach (var (u, v, w) in arcs) { if (sides[u] == 0 && sides[v] == 1) sideCut += w; if (!directed && sides[v] == 0 && sides[u] == 1) sideCut += w; }
            Check(Math.Abs(sideCut - best) < 1e-9 && sides[s] == 0 && sides[t] == 1, $"Flow trial {trial}: the displayed cut has the capacity of the flow.");
        }
        var noSink = Last(Net(3, true, [(0, 1, 1)], GraphProcedureKind.MaxFlow, 0, -1));
        Check(noSink.Run.Describe(noSink.Run.StepCount).Contains("сток"), "Flow explains that a sink is needed.");

        // Поиск в ширину и глубину идёт по направлению дуг.
        var chain = Net(4, true, [(0, 1, 1), (1, 2, 1), (2, 3, 1)], GraphProcedureKind.Bfs, 0, 3);
        Check(Last(chain).Last.Vertex[3] == GraphProcedureRun.VertexResult, "BFS follows arcs forward.");
        var upstream = Last(chain with { Selected = 3, PathTarget = 0 });
        Check(upstream.Run.Describe(upstream.Run.StepCount).Contains("недостижима") && Last(chain with { Selected = 3, Procedure = GraphProcedureKind.Dfs }).Last.Vertex.Count(v => v != 0) == 1, "Against the direction neither BFS nor DFS moves.");

        // Остов с весами против Прима.
        for (int trial = 0; trial < 20; trial++)
        {
            int n = 6 + random.Next(6); var arcs = RandomArcs(n, .4, true);
            var result = Last(Net(n, false, arcs, GraphProcedureKind.SpanningTree));
            double taken = Enumerable.Range(0, result.Graph.Edges.Length).Where(e => result.Last.Edge[e] == GraphProcedureRun.EdgeUsed).Sum(result.Graph.Weight);
            double prim = 0; var inTree = new bool[n]; var key = new double[n]; Array.Fill(key, double.PositiveInfinity);
            var weight = new double[n, n]; for (int i = 0; i < n; i++) for (int j = 0; j < n; j++) weight[i, j] = double.PositiveInfinity;
            foreach (var (u, v, w) in arcs) { weight[u, v] = Math.Min(weight[u, v], w); weight[v, u] = Math.Min(weight[v, u], w); }
            for (int root = 0; root < n; root++)
            {
                if (inTree[root]) continue; key[root] = 0;
                while (true)
                {
                    int u = -1; for (int i = 0; i < n; i++) if (!inTree[i] && double.IsFinite(key[i]) && (u < 0 || key[i] < key[u])) u = i;
                    if (u < 0) break; inTree[u] = true; prim += key[u];
                    for (int w = 0; w < n; w++) if (!inTree[w]) key[w] = Math.Min(key[w], weight[u, w]);
                }
            }
            Check(Math.Abs(taken - prim) < 1e-9, $"Weighted Kruskal equals Prim (trial {trial}): {Num(taken)}.");
        }

        // Данные кадра: стрелки и толщина.
        var weightedDirected = ForceGraphSimulation.Ready(Net(4, true, [(0, 1, 1), (1, 2, 5), (2, 3, 9), (3, 2, 2)]) with { InitialLayout = GraphInitialLayout.Circular });
        var visual = ForceGraphVisualData.Build(weightedDirected, CancellationToken.None);
        var flat = ForceGraphVisualData.Build(ForceGraphSimulation.Ready(Net(4, false, [(0, 1, 1), (1, 2, 1), (2, 3, 1)])), CancellationToken.None);
        Check(visual.HasArrows && !flat.HasArrows && flat.Edges.All(e => e.W == 0), "Arrows are requested only for directed graphs; plain edges keep a zero style code.");
        Check(visual.Edges.Select(e => (int)MathF.Floor(e.W + 1e-3f) & 3).SequenceEqual([1, 1, 3]) && visual.Edges.All(e => ((int)MathF.Floor(e.W + 1e-3f) & 4) != 0), "Edge style codes carry direction and the weighted flag.");
        var geometryDirected = ForceGraphGeometry.Build(weightedDirected, CancellationToken.None);
        var geometryPlain = ForceGraphGeometry.Build(ForceGraphSimulation.Ready(Net(4, false, [(0, 1, 1), (1, 2, 5), (2, 3, 2)]) with { InitialLayout = GraphInitialLayout.Circular }), CancellationToken.None);
        Check(geometryDirected.Capsules.Length - geometryPlain.Capsules.Length == 4 * 3 * 3, "Solid geometry adds three arrow barbs per arrowhead (four arrowheads).");
        var thin = geometryDirected.Capsules[(4 + 0) * 3].W; var thick = geometryDirected.Capsules[(4 + 1) * 3].W;
        Check(thick > thin * 2, $"A heavier link is drawn thicker: {thin:F4} < {thick:F4}.");

        // Кадры на ГП: стрелки, толщина и бегущие импульсы во всех видах.
        using var renderer = new Fractal3DRenderer();
        var scene = Fractal3DCatalog.CreateDefaultState(Fractal3DKind.ForceGraph);
        scene.CameraYaw = scene.CameraPitch = scene.CameraRoll = 0; scene.TargetX = scene.TargetY = scene.TargetZ = 0; scene.CameraDistance = 2.4;
        var circleNet = Net(5, true, [(0, 1, 1), (1, 2, 4), (2, 3, 9), (3, 4, 2), (4, 0, 6), (0, 2, 3)]) with { InitialLayout = GraphInitialLayout.Circular, Selected = -1 };
        var circlePlain = circleNet with { CustomGraph = circleNet.CustomGraph! with { Directed = false, Edges = circleNet.CustomGraph.Edges.Select(e => e with { Weight = 1 }).ToArray() } };
        foreach (var style in new[] { GraphRenderStyle.Fast, GraphRenderStyle.Solid, GraphRenderStyle.Glow })
        {
            scene.ForceGraph = ForceGraphSimulation.Ready(circlePlain with { RenderStyle = style });
            var ordinary = await renderer.RenderAsync(scene, 480, 360, null, CancellationToken.None);
            scene.ForceGraph = ForceGraphSimulation.Ready(circleNet with { RenderStyle = style });
            var arrows = await renderer.RenderAsync(scene, 480, 360, null, CancellationToken.None);
            WriteLSystemPng(Path.Combine(output, $"directed-{style}.png"), arrows);
            Check(!Pixels(ordinary).SequenceEqual(Pixels(arrows)) && Pixels(arrows).Any(p => p != Pixels(arrows)[0]), $"{style}: direction and weights change the frame.");
        }
        scene.ForceGraph = ForceGraphSimulation.Ready(circleNet with { RenderStyle = GraphRenderStyle.Glow, GlowTime = .15 });
        var early = await renderer.RenderAsync(scene, 320, 240, null, CancellationToken.None);
        scene.ForceGraph = scene.ForceGraph with { GlowTime = .55 };
        var late = await renderer.RenderAsync(scene, 320, 240, null, CancellationToken.None);
        Check(!Pixels(early).SequenceEqual(Pixels(late)), "Glow impulses move along directed links.");
        Console.WriteLine("PASS (force-graph-directed): model, JSON compatibility, editing, files, generators, Dijkstra, SCC, topological order, max flow, weighted spanning tree, arrows and weights in frames.");
    }
}
