using System.Numerics;
using FractalExplorerWPF.Core.Graphs;
using FractalExplorerWPF.Infrastructure;
using FractalExplorerWPF.Models;

internal static partial class Program
{
    /// <summary>Генераторы графов без ГП и окон: размеры, степени, детерминизм по seed, пределы и перенос в настройки.</summary>
    private static void VerifyGraphGenerators()
    {
        static GeneratedGraph Make(GraphGeneratorKind kind, int seed = 1, bool flat = false, bool positions = true, params double[] values) =>
            GraphGenerators.Generate(kind, values, seed, flat, positions);
        static int[] Degrees(GeneratedGraph g)
        {
            var degrees = new int[g.Document.Vertices.Length];
            foreach (var e in g.Document.Edges) { degrees[e.Source]++; degrees[e.Target]++; }
            return degrees;
        }
        static bool Rejects(GraphGeneratorKind kind, params double[] values)
        {
            try { GraphGenerators.Generate(kind, values, 1, false, true); return false; } catch (ArgumentException) { return true; }
        }
        static bool Connected(GeneratedGraph g)
        {
            int n = g.Document.Vertices.Length; var next = Enumerable.Range(0, n).Select(_ => new List<int>()).ToArray();
            foreach (var e in g.Document.Edges) { next[e.Source].Add(e.Target); next[e.Target].Add(e.Source); }
            var seen = new bool[n]; var queue = new Queue<int>([0]); seen[0] = true; int count = 1;
            while (queue.Count > 0) foreach (int w in next[queue.Dequeue()]) if (!seen[w]) { seen[w] = true; count++; queue.Enqueue(w); }
            return count == n;
        }
        static string Signature(GeneratedGraph g) => string.Join(',', g.Document.Edges.Select(e => $"{e.Source}-{e.Target}"));
        static bool Triangle(GeneratedGraph g)
        {
            var set = g.Document.Edges.Select(e => (e.Source, e.Target)).ToHashSet();
            foreach (var (a, b) in set) for (int c = 0; c < g.Document.Vertices.Length; c++)
                if (c != a && c != b && (set.Contains((a, c)) || set.Contains((c, a))) && (set.Contains((b, c)) || set.Contains((c, b)))) return true;
            return false;
        }

        // Каждое семейство даёт корректный документ (Validate вызывается внутри) и ожидаемые размеры.
        foreach (var d in GraphGenerators.All)
        {
            var g = GraphGenerators.Generate(d.Kind, d.Parameters.Select(p => p.Default).ToArray(), 7, false, true);
            g.Document.Validate();
            Check(g.Summary.Length > 0 && g.Document.Vertices.Length >= 1, $"Default parameters of «{d.Name}» build a valid graph: {g.Summary}");
        }
        var path = Make(GraphGeneratorKind.Path, values: 10);
        Check(path.Document.Edges.Length == 9 && Degrees(path).Count(x => x == 1) == 2 && Connected(path), "Path P10 has 9 edges and two ends.");
        var cycle = Make(GraphGeneratorKind.Cycle, values: 12);
        Check(cycle.Document.Edges.Length == 12 && Degrees(cycle).All(x => x == 2), "Cycle C12 is 2-regular.");
        Check(Make(GraphGeneratorKind.Complete, values: 8).Document.Edges.Length == 28, "K8 has 28 edges.");
        Check(Make(GraphGeneratorKind.Complete, values: 632).Document.Edges.Length == 632 * 631 / 2, "K632 fits the edge limit exactly.");
        var star = Make(GraphGeneratorKind.Star, values: 12);
        Check(star.Document.Vertices.Length == 13 && Degrees(star)[0] == 12, "Star S12 has a centre of degree 12.");
        var wheel = Make(GraphGeneratorKind.Wheel, values: 12);
        Check(wheel.Document.Edges.Length == 24 && Degrees(wheel)[12] == 12 && Degrees(wheel).Take(12).All(x => x == 3), "Wheel W12 has rim degree 3 and hub degree 12.");
        var bipartite = Make(GraphGeneratorKind.CompleteBipartite, values: [3, 4]);
        Check(bipartite.Document.Edges.Length == 12 && bipartite.Document.Vertices.Count(v => v.Group == 1) == 4 && !Triangle(bipartite), "K3,4 is triangle-free with groups per part.");
        var petersen = Make(GraphGeneratorKind.GeneralizedPetersen, values: [5, 2]);
        Check(petersen.Document.Vertices.Length == 10 && petersen.Document.Edges.Length == 15 && Degrees(petersen).All(x => x == 3) && !Triangle(petersen) && Connected(petersen),
            "GP(5,2) is the 3-regular triangle-free Petersen graph.");
        var kneser = Make(GraphGeneratorKind.Kneser, values: [5, 2]);
        Check(kneser.Document.Vertices.Length == 10 && kneser.Document.Edges.Length == 15 && Degrees(kneser).All(x => x == 3), "KG(5,2) matches Petersen's size and degree.");
        var cube = Make(GraphGeneratorKind.Hypercube, values: 4);
        Check(cube.Document.Vertices.Length == 16 && cube.Document.Edges.Length == 32 && Degrees(cube).All(x => x == 4) && cube.Document.Vertices.Count(v => v.Group == 2) == 6,
            "Q4 is 4-regular with binomial groups.");
        var grid = Make(GraphGeneratorKind.Grid, values: [8, 8, 1]);
        Check(grid.Document.Edges.Length == 112 && grid.Positions is { Length: 64 }, "8×8 grid has 112 edges and natural positions.");
        var grid3 = Make(GraphGeneratorKind.Grid, values: [3, 3, 3]);
        Check(grid3.Document.Edges.Length == 54 && grid3.HasDepth, "3×3×3 grid has 54 edges and depth.");
        var torus = Make(GraphGeneratorKind.Torus, values: [12, 8, 1]);
        Check(torus.Document.Edges.Length == 192 && Degrees(torus).All(x => x == 4) && torus.HasDepth, "12×8 torus is 4-regular and embedded in space.");
        Check(Make(GraphGeneratorKind.Torus, flat: true, values: [12, 8, 1]).HasDepth == false, "Flat mode keeps the torus in the plane.");
        Check(Degrees(Make(GraphGeneratorKind.Torus, values: [2, 5, 1])).All(x => x == 3), "Axes shorter than 3 are not wrapped (no duplicate edges).");
        var tree = Make(GraphGeneratorKind.Tree, values: [2, 5]);
        Check(tree.Document.Vertices.Length == 63 && tree.Document.Edges.Length == 62 && Connected(tree) && tree.Document.Vertices.Max(v => v.Group) == 5, "Binary tree of depth 5 has 63 vertices and level groups.");
        Check(Make(GraphGeneratorKind.Tree, values: [1, 6]).Document.Vertices.Length == 7, "Branching 1 gives a path.");

        // Случайные семейства.
        var none = Make(GraphGeneratorKind.ErdosRenyi, values: [30, 0]);
        var all = Make(GraphGeneratorKind.ErdosRenyi, values: [20, 1]);
        Check(none.Document.Edges.Length == 0 && all.Document.Edges.Length == 190, "G(n,0) is empty and G(n,1) is complete.");
        var er = Make(GraphGeneratorKind.ErdosRenyi, 5, values: [500, .02]);
        double expected = .02 * 500 * 499 / 2;
        Check(Math.Abs(er.Document.Edges.Length - expected) < .06 * expected, $"G(500,.02) has about {expected:0} edges: {er.Document.Edges.Length}.");
        Check(Signature(er) == Signature(Make(GraphGeneratorKind.ErdosRenyi, 5, values: [500, .02])) && Signature(er) != Signature(Make(GraphGeneratorKind.ErdosRenyi, 6, values: [500, .02])),
            "The same seed reproduces a graph and another seed changes it.");
        var regular = Make(GraphGeneratorKind.RandomRegular, 3, values: [100, 3]);
        Check(Degrees(regular).All(x => x == 3) && regular.Document.Edges.Length == 150, "Random 3-regular graph keeps every degree.");
        Check(Degrees(Make(GraphGeneratorKind.RandomRegular, 4, values: [51, 4])).All(x => x == 4), "Random 4-regular graph keeps every degree.");
        Check(Signature(regular) != Signature(Make(GraphGeneratorKind.RandomRegular, 9, values: [100, 3])), "Random regular graphs depend on the seed.");
        var ba = Make(GraphGeneratorKind.BarabasiAlbert, 2, values: [500, 3]);
        var baDegrees = Degrees(ba);
        Check(ba.Document.Edges.Length == 6 + 496 * 3 && baDegrees.Min() >= 3 && baDegrees.Max() >= 20 && Connected(ba), $"Barabási–Albert has a hub (max degree {baDegrees.Max()}).");
        var ring = Make(GraphGeneratorKind.WattsStrogatz, 1, values: [100, 3, 0]);
        Check(Degrees(ring).All(x => x == 6) && ring.Document.Edges.Length == 300, "β = 0 leaves the regular ring lattice.");
        var small = Make(GraphGeneratorKind.WattsStrogatz, 1, values: [100, 3, 1]);
        Check(small.Document.Edges.Length == 300 && Signature(small) != Signature(ring) && Degrees(small).Sum() == 600, "β = 1 rewires but keeps the number of edges.");
        var block = Make(GraphGeneratorKind.BlockModel, 1, values: [400, 4, .2, .005]);
        var groupOf = block.Document.Vertices.Select(v => v.Group).ToArray();
        int inside = block.Document.Edges.Count(e => groupOf[e.Source] == groupOf[e.Target]);
        Check(groupOf.Distinct().Count() == 4 && inside > 4 * (block.Document.Edges.Length - inside), $"Block model: {inside} inner and {block.Document.Edges.Length - inside} outer edges.");
        var geo = Make(GraphGeneratorKind.Geometric, 8, values: [200, 2, .12]);
        int brute = 0; var points = geo.Positions!;
        for (int i = 0; i < points.Length; i++) for (int j = i + 1; j < points.Length; j++) if (Vector3.Distance(points[i], points[j]) <= .12f + 1e-6f && Vector3.DistanceSquared(points[i], points[j]) <= .12f * .12f) brute++;
        Check(geo.Document.Edges.Length == brute && points.All(p => p.Z == 0 && p.X is >= 0 and <= 1), $"Geometric graph matches brute force ({brute} edges).");
        Check(Make(GraphGeneratorKind.Geometric, 8, values: [200, 3, .2]).HasDepth, "A 3D geometric graph has depth.");

        // Пределы и ошибки.
        Check(Rejects(GraphGeneratorKind.Complete, 633), "K633 exceeds the parameter range.");
        Check(Rejects(GraphGeneratorKind.CompleteBipartite, 500, 500), "Bipartite graph over the edge limit is rejected.");
        Check(Rejects(GraphGeneratorKind.Grid, 101, 101, 2), "A grid over the vertex limit is rejected.");
        Check(Rejects(GraphGeneratorKind.Tree, 20, 5), "A tree over the vertex limit is rejected.");
        Check(Rejects(GraphGeneratorKind.ErdosRenyi, 10000, 1), "A dense random graph over the edge limit is rejected.");
        Check(Rejects(GraphGeneratorKind.RandomRegular, 11, 3), "Odd n·d is rejected for regular graphs.");
        Check(Rejects(GraphGeneratorKind.GeneralizedPetersen, 6, 3), "GP(6,3) is rejected: k must be below n/2.");
        Check(Rejects(GraphGeneratorKind.Kneser, 5, 3), "KG(5,3) is rejected: k must not exceed n/2.");
        Check(Rejects(GraphGeneratorKind.BarabasiAlbert, 4, 5), "Barabási–Albert with n ≤ m is rejected.");
        Check(Rejects(GraphGeneratorKind.ErdosRenyi, 10, 1.5) && Rejects(GraphGeneratorKind.Path, 2.5), "Out-of-range or fractional parameters are rejected.");
        Check(Rejects(GraphGeneratorKind.Path), "A wrong number of parameters is rejected.");

        // Перенос в настройки: естественные координаты, режим «плоско», укладка по умолчанию.
        var settings = new ForceGraphSettings { Seed = 11 };
        var applied = GraphFileFormats.Apply(settings, new GraphImport(cycle.Document, cycle.Positions, cycle.HasDepth, cycle.Summary));
        double radiusSpread = applied.Particles.Select(p => p.Position.Length()).Max() - applied.Particles.Select(p => p.Position.Length()).Min();
        Check(applied.Graph == KnownGraphKind.Custom && applied.Particles.Length == 12 && applied.Step == 0 && radiusSpread < .1, "A generated cycle starts on its natural ring.");
        var ready = GraphFileFormats.Apply(settings with { InitialLayout = GraphInitialLayout.Circular }, new GraphImport(grid.Document, null, false, grid.Summary));
        Check(ready.Particles.Length == 64 && ready.Particles.All(p => float.IsFinite(p.Position.X)), "Without positions the chosen initial layout is used.");
        var big = Make(GraphGeneratorKind.Grid, 1, true, false, values: [100, 100, 1]);
        Check(big.Document.Vertices.Length == 10000 && big.Positions is null, "A 10 000-vertex grid is accepted; positions are dropped when not wanted.");
        Console.WriteLine("PASS (force-graph-generators): " + GraphGenerators.All.Count + " families, sizes and degrees, seeds, limits and placement.");
    }
}
