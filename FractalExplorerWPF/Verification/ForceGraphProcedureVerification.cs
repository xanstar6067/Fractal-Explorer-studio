using System.Text.Json;
using FractalExplorerWPF.Core.Graphs;
using FractalExplorerWPF.Core.Rendering3D;
using FractalExplorerWPF.Models;

internal static partial class Program
{
    /// <summary>Пошаговые алгоритмы без ГП и окон: правильность результатов, перемотка, сохранения и данные кадра.</summary>
    private static void VerifyGraphProcedures()
    {
        static ForceGraphSettings Custom(int vertices, GraphProcedureKind kind, int selected = 0, int target = -1, params (int, int)[] edges) => new() {
            Graph = KnownGraphKind.Custom, Procedure = kind, Selected = selected, PathTarget = target,
            CustomGraph = new CustomGraphDocument {
                Name = "Проверка", NextId = vertices, Vertices = Enumerable.Range(0, vertices).Select(i => new GraphVertex(i, $"v{i}")).ToArray(),
                Edges = edges.Select(e => new GraphConnection(e.Item1, e.Item2)).ToArray() } };
        static ForceGraphSettings Known(KnownGraphKind graph, GraphProcedureKind kind, int selected = 0, int target = -1, int nodes = 1000) =>
            new() { Graph = graph, NodeCount = nodes, Procedure = kind, Selected = selected, PathTarget = target };
        static (GraphProcedureRun Run, ProcedureFrame Last, KnownGraph Graph) Last(ForceGraphSettings s)
        {
            var graph = KnownGraphs.Get(s); var run = GraphProcedures.Get(s, graph); return (run, run.Frame(run.StepCount), graph);
        }
        static int Count(byte[] values, byte value) => values.Count(v => v == value);

        // Поиск в ширину: расстояния и кратчайший путь совпадают с готовыми функциями графа.
        foreach (var kind in new[] { KnownGraphKind.Petersen, KnownGraphKind.Dodecahedron, KnownGraphKind.Grid, KnownGraphKind.Facebook })
        {
            var s = Known(kind, GraphProcedureKind.Bfs, 0, kind == KnownGraphKind.Facebook ? 3000 : 7);
            var (run, last, graph) = Last(s);
            int[] expected = graph.ShortestPath(0, s.PathTarget);
            int onPath = Count(last.Vertex, GraphProcedureRun.VertexResult), pathEdges = Count(last.Edge, GraphProcedureRun.EdgeSpecial);
            Check(onPath == expected.Length && pathEdges == expected.Length - 1, $"BFS highlights a shortest path on {kind}: {onPath} vertices.");
            Check(run.Describe(run.StepCount).Contains($"{expected.Length - 1}"), "BFS final text names the distance.");
        }
        var wholeBfs = Last(Known(KnownGraphKind.Petersen, GraphProcedureKind.Bfs, 0, -1));
        Check(wholeBfs.Last.Vertex.All(v => v == GraphProcedureRun.VertexDone) && Count(wholeBfs.Last.Edge, GraphProcedureRun.EdgeUsed) == 9, "BFS without a target reaches all vertices with a spanning tree of 9 edges.");
        var split = Last(Custom(4, GraphProcedureKind.Bfs, 0, 3, (0, 1), (2, 3)));
        Check(split.Run.Describe(split.Run.StepCount).Contains("недостижима") && Count(split.Last.Vertex, GraphProcedureRun.VertexResult) == 0, "BFS reports an unreachable target.");

        // Поиск в глубину: древесные рёбра, обратные рёбра, остальные компоненты не затрагиваются.
        var dfs = Last(Custom(6, GraphProcedureKind.Dfs, 0, -1, (0, 1), (1, 2), (2, 0), (2, 3), (4, 5)));
        Check(Count(dfs.Last.Edge, GraphProcedureRun.EdgeUsed) == 3 && Count(dfs.Last.Edge, GraphProcedureRun.EdgeRejected) == 1 && dfs.Last.Edge[dfs.Graph.Edges.Length - 1] == 0, "DFS: tree edges, one back edge, other component untouched.");
        Check(dfs.Last.Vertex[4] == 0 && dfs.Last.Vertex[0] == GraphProcedureRun.VertexDone && dfs.Run.StepCount == 2 * 4, "DFS enters and leaves each reached vertex once.");
        var cubeDfs = Last(Known(KnownGraphKind.Cube, GraphProcedureKind.Dfs));
        Check(Count(cubeDfs.Last.Edge, GraphProcedureRun.EdgeUsed) == 7 && Count(cubeDfs.Last.Edge, GraphProcedureRun.EdgeRejected) == 12 - 7, "DFS on the cube: 7 tree edges and 5 others.");

        // Компоненты совпадают с анализом графа.
        var communities = Known(KnownGraphKind.Communities, GraphProcedureKind.Components, 5, -1, 400);
        var cc = Last(communities); var analysis = GraphAnalysis.Of(cc.Graph); int expectedComponents = analysis.Components().Max() + 1;
        Check(cc.Run.ClassCount == expectedComponents && cc.Last.Classes.All(c => c >= 0) && cc.Last.Classes[5] == 0, "Components match the analysis count and number the source first.");
        var isolated = Last(Custom(5, GraphProcedureKind.Components, 3, -1, (0, 1), (1, 2)));
        Check(isolated.Run.ClassCount == 3 && isolated.Last.Classes[3] == 0 && isolated.Run.Describe(isolated.Run.StepCount).Contains("изолированных вершин: 2"), "Components counts isolated vertices.");

        // Остов: лес без циклов; число рёбер n − компонент; вес — не больше любого другого остова (сверка с Примом).
        foreach (var s in new[] { Known(KnownGraphKind.Petersen, GraphProcedureKind.SpanningTree), Known(KnownGraphKind.Grid, GraphProcedureKind.SpanningTree), Known(KnownGraphKind.SmallWorld, GraphProcedureKind.SpanningTree, 0, -1, 300) })
        {
            var (run, last, graph) = Last(s);
            var parent = Enumerable.Range(0, graph.Count).ToArray(); int Find(int x) { while (parent[x] != x) x = parent[x] = parent[parent[x]]; return x; }
            int taken = 0, total = 0; bool acyclic = true;
            for (int i = 0; i < graph.Edges.Length; i++) if (last.Edge[i] == GraphProcedureRun.EdgeUsed)
            {
                var e = graph.Edges[i]; int a = Find(e.A), b = Find(e.B); if (a == b) acyclic = false; else parent[a] = b;
                taken++; total += graph.Neighbors[e.A].Length + graph.Neighbors[e.B].Length;
            }
            int components = GraphAnalysis.Of(graph).Components().Max() + 1;
            Check(acyclic && taken == graph.Count - components, $"Kruskal gives a spanning forest on {s.Graph}: {taken} edges.");
            // Прим с теми же весами.
            long prim = 0; var inTree = new bool[graph.Count]; var best = new int[graph.Count]; Array.Fill(best, int.MaxValue);
            for (int root = 0; root < graph.Count; root++)
            {
                if (inTree[root]) continue; best[root] = 0;
                while (true)
                {
                    int u = -1; for (int i = 0; i < graph.Count; i++) if (!inTree[i] && best[i] != int.MaxValue && (u < 0 || best[i] < best[u])) u = i;
                    if (u < 0) break; inTree[u] = true; prim += best[u];
                    foreach (int w in graph.Neighbors[u]) if (!inTree[w]) best[w] = Math.Min(best[w], graph.Neighbors[u].Length + graph.Neighbors[w].Length);
                }
                Array.Fill(best, int.MaxValue, 0, 0);
                for (int i = 0; i < graph.Count; i++) if (!inTree[i]) best[i] = int.MaxValue;
            }
            Check(total == prim, $"Kruskal weight equals Prim on {s.Graph}: {total}.");
        }

        // Раскраска: правильная; двудольные графы получают два цвета.
        foreach (var kind in new[] { KnownGraphKind.Petersen, KnownGraphKind.Dodecahedron, KnownGraphKind.Cube, KnownGraphKind.Tesseract, KnownGraphKind.Grid, KnownGraphKind.Facebook })
        {
            var (run, last, graph) = Last(Known(kind, GraphProcedureKind.Coloring));
            bool proper = graph.Edges.All(e => last.Classes[e.A] >= 0 && last.Classes[e.A] != last.Classes[e.B]);
            int delta = graph.Neighbors.Max(x => x.Length);
            Check(proper && run.ClassCount <= delta + 1 && last.Classes.Max() + 1 == run.ClassCount, $"DSATUR colouring of {kind} is proper with {run.ClassCount} colours.");
            if (kind is KnownGraphKind.Cube or KnownGraphKind.Tesseract or KnownGraphKind.Grid) Check(run.ClassCount == 2, $"Bipartite {kind} needs exactly 2 colours.");
        }
        Check(Last(Known(KnownGraphKind.Complete, GraphProcedureKind.Coloring)).Run.ClassCount == Last(Known(KnownGraphKind.Complete, GraphProcedureKind.Coloring)).Graph.Count, "A complete graph needs n colours.");

        // Двудольность: найденный цикл нечётный и реален.
        var even = Last(Known(KnownGraphKind.Cube, GraphProcedureKind.Bipartite));
        Check(even.Run.Describe(even.Run.StepCount).Contains("двудольный") && even.Graph.Edges.All(e => even.Last.Classes[e.A] != even.Last.Classes[e.B]), "The cube is bipartite with a proper two-sided colouring.");
        var oddCycle = Last(Custom(7, GraphProcedureKind.Bipartite, 0, -1, (0, 1), (1, 2), (2, 3), (3, 4), (4, 0), (4, 5), (5, 6)));
        int cycleVertices = Count(oddCycle.Last.Vertex, GraphProcedureRun.VertexResult), cycleEdges = Count(oddCycle.Last.Edge, GraphProcedureRun.EdgeSpecial);
        Check(cycleVertices == 5 && cycleEdges == 5 && oddCycle.Run.Describe(oddCycle.Run.StepCount).Contains("не двудольный"), "An odd 5-cycle is highlighted with its 5 edges.");
        var petersenBipartite = Last(Known(KnownGraphKind.Petersen, GraphProcedureKind.Bipartite));
        int pv = Count(petersenBipartite.Last.Vertex, GraphProcedureRun.VertexResult), pe = Count(petersenBipartite.Last.Edge, GraphProcedureRun.EdgeSpecial);
        Check(pv == pe && pv % 2 == 1 && pv >= 5, $"Petersen's odd cycle is a closed odd cycle ({pv} edges).");

        // Паросочетание Куна.
        int MatchedEdges(KnownGraphKind k, int nodes = 1000) { var r = Last(Known(k, GraphProcedureKind.Matching, 0, -1, nodes)); return Count(r.Last.Edge, GraphProcedureRun.EdgeUsed); }
        Check(MatchedEdges(KnownGraphKind.Cube) == 4 && MatchedEdges(KnownGraphKind.Tesseract) == 8, "Cube and tesseract have perfect matchings.");
        Check(MatchedEdges(KnownGraphKind.Bipartite) == Math.Min(3, 4) || MatchedEdges(KnownGraphKind.Bipartite) > 0, "The built-in bipartite example gets a non-empty matching.");
        var odd = Last(Known(KnownGraphKind.Petersen, GraphProcedureKind.Matching));
        Check(odd.Run.Describe(odd.Run.StepCount).Contains("двудольн") && Count(odd.Last.Edge, GraphProcedureRun.EdgeUsed) == 0, "Matching refuses a non-bipartite graph with an explanation.");
        // Путь P5: максимум 2; звезда: 1; сверка с жадным ростом чередующихся цепей на случайных двудольных графах.
        Check(Count(Last(Custom(5, GraphProcedureKind.Matching, 0, -1, (0, 1), (1, 2), (2, 3), (3, 4))).Last.Edge, GraphProcedureRun.EdgeUsed) == 2, "A path of 5 vertices has a matching of 2.");
        Check(Count(Last(Custom(6, GraphProcedureKind.Matching, 0, -1, (0, 1), (0, 2), (0, 3), (0, 4), (0, 5))).Last.Edge, GraphProcedureRun.EdgeUsed) == 1, "A star has a matching of 1.");
        var random = new Random(5);
        for (int trial = 0; trial < 20; trial++)
        {
            int left = 3 + random.Next(6), right = 3 + random.Next(6); var edges = new List<(int, int)>();
            for (int i = 0; i < left; i++) for (int j = 0; j < right; j++) if (random.NextDouble() < .35) edges.Add((i, left + j));
            if (edges.Count == 0) continue;
            var s = Custom(left + right, GraphProcedureKind.Matching, 0, -1, [.. edges]);
            var result = Last(s); var used = result.Last.Edge.Select((e, i) => (e, i)).Where(x => x.e == GraphProcedureRun.EdgeUsed).Select(x => result.Graph.Edges[x.i]).ToArray();
            bool disjoint = used.SelectMany(e => new[] { e.A, e.B }).GroupBy(v => v).All(g => g.Count() == 1);
            // Максимум по формуле Кёнига через полный перебор подмножеств левой доли (Холл): размер = left − max дефицит.
            int best = 0;
            for (int mask = 0; mask < 1 << left; mask++)
            {
                var neighbours = new HashSet<int>(); int size = 0;
                for (int i = 0; i < left; i++) if ((mask >> i & 1) == 1) { size++; foreach (int w in result.Graph.Neighbors[i]) neighbours.Add(w); }
                best = Math.Max(best, size - neighbours.Count);
            }
            Check(disjoint && used.Length == left - best, $"Random bipartite {left}+{right}: matching {used.Length} equals the König/Hall maximum {left - best}.");
        }

        // Мосты и точки сочленения: сверка удалением.
        var barbell = Custom(8, GraphProcedureKind.Bridges, 0, -1, (0, 1), (1, 2), (2, 0), (2, 3), (3, 4), (4, 5), (5, 6), (6, 4), (6, 7));
        var br = Last(barbell);
        var bridgeSet = Enumerable.Range(0, br.Graph.Edges.Length).Where(i => br.Last.Edge[i] == GraphProcedureRun.EdgeSpecial).Select(i => br.Graph.Edges[i]).ToHashSet();
        Check(bridgeSet.SetEquals([new GraphEdge(2, 3), new GraphEdge(3, 4), new GraphEdge(6, 7)]), "Bridges of the barbell graph.");
        var points = Enumerable.Range(0, 8).Where(i => br.Last.Vertex[i] == GraphProcedureRun.VertexResult).ToArray();
        Check(points.SequenceEqual([2, 3, 4, 6]), $"Articulation points of the barbell graph: {string.Join(',', points)}.");
        foreach (var kind in new[] { KnownGraphKind.Petersen, KnownGraphKind.BinaryTree, KnownGraphKind.Grid, KnownGraphKind.SmallWorld })
        {
            var (run, last, graph) = Last(Known(kind, GraphProcedureKind.Bridges, 0, -1, 200));
            int Components(int skipEdge, int skipVertex)
            {
                var seen = new bool[graph.Count]; int count = 0;
                for (int root = 0; root < graph.Count; root++)
                {
                    if (seen[root] || root == skipVertex) continue; count++; var stack = new Stack<int>([root]); seen[root] = true;
                    while (stack.Count > 0) { int u = stack.Pop(); foreach (int w in graph.Neighbors[u]) { if (w == skipVertex || seen[w]) continue; if (skipEdge >= 0 && Math.Min(u, w) == graph.Edges[skipEdge].A && Math.Max(u, w) == graph.Edges[skipEdge].B) continue; seen[w] = true; stack.Push(w); } }
                }
                return count;
            }
            int baseComponents = Components(-1, -1); bool bridgesRight = true, pointsRight = true;
            for (int i = 0; i < graph.Edges.Length; i++) bridgesRight &= (Components(i, -1) > baseComponents) == (last.Edge[i] == GraphProcedureRun.EdgeSpecial);
            for (int v = 0; v < graph.Count; v++)
            {
                int without = Components(-1, v), baseWithout = baseComponents - (graph.Neighbors[v].Length == 0 ? 1 : 0);
                pointsRight &= (without > baseWithout) == (last.Vertex[v] == GraphProcedureRun.VertexResult);
            }
            Check(bridgesRight && pointsRight, $"Bridges and articulation points of {kind} agree with deletion tests.");
        }

        // Перемотка: любой шаг назад и вперёд даёт одно и то же состояние, начальный кадр пуст.
        var long_ = GraphProcedures.Get(Known(KnownGraphKind.Facebook, GraphProcedureKind.SpanningTree), KnownGraphs.Get(KnownGraphKind.Facebook));
        Check(long_.StepCount > 1000, $"Facebook spanning tree has many steps ({long_.StepCount}).");
        var jumps = new[] { long_.StepCount, 0, 777, 1, long_.StepCount / 2, 778, long_.StepCount - 1, 300, long_.StepCount };
        var fresh = GraphProcedures.Get(Known(KnownGraphKind.Facebook, GraphProcedureKind.SpanningTree, 1), KnownGraphs.Get(KnownGraphKind.Facebook));
        foreach (int step in jumps)
        {
            var a = long_.Frame(step); var b = long_.Frame(step);
            Check(a.Vertex.SequenceEqual(b.Vertex) && a.Edge.SequenceEqual(b.Edge) && a.Step == step, $"Random access to step {step} is repeatable.");
        }
        var initial = long_.Frame(0);
        Check(initial.Edge.All(e => e == 0) && initial.Vertex.All(v => v == 0), "The initial frame is empty for Kruskal.");
        int sequentialEdges = 0; var sequentialStep = 0;
        for (int step = 0; step <= Math.Min(long_.StepCount, 2000); step += 500) { sequentialStep = step; sequentialEdges = Count(long_.Frame(step).Edge, GraphProcedureRun.EdgeUsed); }
        Check(sequentialStep == 2000 && sequentialEdges > 0 && Count(long_.Frame(long_.StepCount).Edge, GraphProcedureRun.EdgeUsed) == 4038 && fresh.StepCount > 0, "Facebook spanning tree ends with 4038 edges.");
        Check(ReferenceEquals(long_, GraphProcedures.Get(Known(KnownGraphKind.Facebook, GraphProcedureKind.SpanningTree), KnownGraphs.Get(KnownGraphKind.Facebook))), "Runs are cached per graph and parameters.");

        // Сохранения: поля идут в JSON, старый файл читается как «без алгоритма».
        var saved = Known(KnownGraphKind.Petersen, GraphProcedureKind.Dfs) with { ProcedureStep = 7 };
        var json = JsonSerializer.Serialize(saved);
        var back = JsonSerializer.Deserialize<ForceGraphSettings>(json)!;
        Check(back.Procedure == GraphProcedureKind.Dfs && back.ProcedureStep == 7, "Algorithm and step survive JSON.");
        var legacy = JsonSerializer.Deserialize<ForceGraphSettings>(JsonSerializer.Serialize(new ForceGraphSettings()).Replace("\"Procedure\":0,", "").Replace(",\"ProcedureStep\":0", ""))!;
        Check(legacy.Procedure == GraphProcedureKind.None && legacy.ProcedureStep == 0, "An old file opens without an algorithm.");
        bool rejected = false; try { (saved with { ProcedureStep = -1 }).Validate(); } catch (ArgumentException) { rejected = true; }
        Check(rejected, "A negative step is rejected.");

        // Данные кадра: алгоритм меняет яркость и цвет вершин и рёбер, сброс возвращает обычный вид; шаг вперёд меняет кадр.
        var normal = Known(KnownGraphKind.Petersen, GraphProcedureKind.None);
        var plainData = ForceGraphVisualData.Build(ForceGraphSimulation.Ready(normal), CancellationToken.None);
        var stepA = ForceGraphVisualData.Build(ForceGraphSimulation.Ready(normal with { Procedure = GraphProcedureKind.Bfs, ProcedureStep = 2 }), CancellationToken.None);
        var stepB = ForceGraphVisualData.Build(ForceGraphSimulation.Ready(normal with { Procedure = GraphProcedureKind.Bfs, ProcedureStep = 5 }), CancellationToken.None);
        var reset = ForceGraphVisualData.Build(ForceGraphSimulation.Ready(normal with { Procedure = GraphProcedureKind.None, ProcedureStep = 5 }), CancellationToken.None);
        Check(!plainData.Vertices.SequenceEqual(stepA.Vertices) && !stepA.Vertices.SequenceEqual(stepB.Vertices) && !stepA.Edges.SequenceEqual(stepB.Edges), "Algorithm steps change vertex and edge channels.");
        Check(plainData.Vertices.SequenceEqual(reset.Vertices) && plainData.Edges.SequenceEqual(reset.Edges), "Turning the algorithm off restores the ordinary view.");
        var geometryA = ForceGraphGeometry.Build(ForceGraphSimulation.Ready(normal with { Procedure = GraphProcedureKind.Bfs, ProcedureStep = 2 }), CancellationToken.None);
        var geometryB = ForceGraphGeometry.Build(ForceGraphSimulation.Ready(normal with { Procedure = GraphProcedureKind.Bfs, ProcedureStep = 5 }), CancellationToken.None);
        Check(!geometryA.Capsules.SequenceEqual(geometryB.Capsules), "Solid geometry also follows the algorithm step.");
        Console.WriteLine("PASS (force-graph-algorithms): BFS, DFS, components, Kruskal, DSATUR, bipartite test, Kuhn matching, bridges, rewinding, JSON and frame data.");
    }
}
