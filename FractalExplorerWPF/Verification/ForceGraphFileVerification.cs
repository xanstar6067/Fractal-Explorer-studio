using System.IO;
using System.Numerics;
using System.Xml;
using FractalExplorerWPF.Core.Graphs;
using FractalExplorerWPF.Infrastructure;
using FractalExplorerWPF.Models;

internal static partial class Program
{
    /// <summary>Import/export of graph files without GPU or windows: parsing, limits, round trips and layout placement.</summary>
    private static void VerifyGraphFiles()
    {
        static GraphImport Parse(string text, GraphFileFormat format = GraphFileFormat.EdgeList) =>
            GraphFileFormats.Read(new StringReader(text), format, "Файл");
        static bool Says(GraphImport import, string text) => import.Report.Contains(text, StringComparison.OrdinalIgnoreCase);
        static void Rejects<TException>(Action action, string message) where TException : Exception
        {
            try { action(); } catch (TException) { Check(true, message); return; }
            Check(false, message);
        }
        static HashSet<(int, int)> EdgeSet(CustomGraphDocument d) => d.Edges.Select(e => (Math.Min(e.Source, e.Target), Math.Max(e.Source, e.Target))).ToHashSet();

        // Edge list: comments, header, mixed separators, quoting, loops, repeats, reverse edges, weights and isolated vertices.
        var list = Parse("# comment\n% matrix-market comment\nsource,target,weight\n1,2,0.5\n2,1\n3\t4\n5 5\n \"7\" ; 3\n9\n1,2\n");
        var d = list.Document;
        Check(d.Vertices.Select(v => v.Id).SequenceEqual([1, 2, 3, 4, 5, 7, 9]) && d.NextId == 10, "Numeric edge-list keys keep their vertex numbers.");
        Check(EdgeSet(d).SetEquals([(1, 2), (3, 4), (3, 7)]), "Edge list drops loops, repeats and reverse duplicates.");
        Check(list.Positions is null && Says(list,"7 вершин, 3 ребра") && Says(list,"петель пропущено: 1") && Says(list,"повторных и обратных связей пропущено: 2") &&
            Says(list,"веса: 1") && !d.Directed && d.Edges.Single(e => Math.Min(e.Source, e.Target) == 1).Weight == .5, $"Edge-list report counts ignored data and keeps the weight: {list.Report}");
        var named = Parse("Алиса Боб\nБоб Ева\nЕва Алиса\n").Document;
        Check(named.Vertices.Select(v => (v.Id, v.Name)).SequenceEqual([(0, "Алиса"), (1, "Боб"), (2, "Ева")]) && named.Edges.Length == 3,
            "Text keys become names with IDs in file order.");
        Check(Parse("01 1\n").Document.Vertices.Select(v => v.Name).SequenceEqual(["01", "1"]), "Distinct keys with equal numbers are renumbered, not merged.");
        Check(Parse("a\n" + new string('x', 200) + " b\n").Document.Vertices[1].Name.Length == 80, "Long names are shortened to the vertex-name limit.");
        Rejects<InvalidDataException>(() => Parse("# only comments\n"), "Empty file is rejected.");
        Rejects<InvalidDataException>(() => Parse(string.Join('\n', Enumerable.Range(0, CustomGraphDocument.MaximumVertices + 1))), "Vertex limit is enforced.");

        // GraphML: own round trip keeps IDs, names, groups, edges and exact float coordinates.
        var source = GraphEditing.Copy(ForceGraphSimulation.Ready(new() { Graph = KnownGraphKind.Petersen }));
        source = GraphEditing.RemoveVertex(source, 3);
        source = GraphEditing.Rename(source, "Граф <с> \"разметкой\" & ко", 0, "Узел & <0>", 200);
        var xml = new StringWriter();
        GraphFileFormats.Write(xml, source, GraphFileFormat.GraphMl);
        var back = Parse(xml.ToString(), GraphFileFormat.GraphMl);
        var original = source.CustomGraph!;
        Check(back.Document.Name == original.Name && back.Document.Vertices.SequenceEqual(original.Vertices) && EdgeSet(back.Document).SetEquals(EdgeSet(original)),
            "GraphML round trip keeps name, IDs, labels, groups and edges.");
        Check(back.Positions is { } exact && exact.SequenceEqual(source.Particles.Select(p => p.Position)) && back.HasDepth,
            "GraphML round trip keeps exact 3D coordinates.");

        // Edge list export of a built-in graph and the large SNAP network.
        foreach (var kind in new[] { KnownGraphKind.Petersen, KnownGraphKind.Facebook })
        {
            var settings = ForceGraphSimulation.Ready(new() { Graph = kind });
            var graph = KnownGraphs.Get(settings);
            var csv = new StringWriter();
            GraphFileFormats.Write(csv, settings, GraphFileFormat.EdgeList);
            var imported = Parse(csv.ToString()).Document;
            Check(imported.Vertices.Length == graph.Count && EdgeSet(imported).SetEquals(graph.Edges.Select(e => (e.A, e.B))),
                $"Edge-list export round trip: {graph.Name} ({graph.Count} / {graph.Edges.Length}).");
        }
        var lonely = GraphEditing.AddVertex(source, new(.5f, .5f, 0));
        var withIsolated = new StringWriter();
        GraphFileFormats.Write(withIsolated, lonely, GraphFileFormat.EdgeList, ' ');
        Check(Parse(withIsolated.ToString()).Document.Vertices.Length == lonely.CustomGraph!.Vertices.Length, "Isolated vertices survive the edge list.");

        // Foreign GraphML: yEd geometry/labels, directed edges, weights; partial coordinates; nested graphs; DTD.
        const string yEd = """
            <?xml version="1.0" encoding="UTF-8"?>
            <graphml xmlns="http://graphml.graphdrawing.org/xmlns" xmlns:y="http://www.yworks.com/xml/graphml">
              <key for="node" id="d6" yfiles.type="nodegraphics"/>
              <key for="edge" id="d10" attr.name="weight" attr.type="double"/>
              <key for="node" id="d3" attr.name="modularity_class" attr.type="int"/>
              <graph edgedefault="directed" id="G">
                <node id="a"><data key="d3">4</data><data key="d6"><y:ShapeNode><y:Geometry height="30" width="30" x="10" y="20"/>
                  <y:NodeLabel>Первый<y:LabelModel><y:SmartNodeLabelModel distance="4"/></y:LabelModel></y:NodeLabel></y:ShapeNode></data></node>
                <node id="b"><data key="d6"><y:ShapeNode><y:Geometry x="110" y="20"/><y:NodeLabel>Второй</y:NodeLabel></y:ShapeNode></data></node>
                <edge source="a" target="b"><data key="d10">2.5</data></edge>
                <edge source="b" target="a" directed="true"/>
              </graph>
            </graphml>
            """;
        var foreign = Parse(yEd, GraphFileFormat.GraphMl);
        Check(foreign.Document.Vertices.SequenceEqual([new GraphVertex(0, "Первый", 4), new GraphVertex(1, "Второй", 0)]) &&
            foreign.Document.Edges.Length == 2 && foreign.Document.Directed && foreign.Positions is [var p0, var p1] && p0 == new Vector3(10, 20, 0) && p1 == new Vector3(110, 20, 0) && !foreign.HasDepth,
            "yEd GraphML: labels, groups and geometry are read; opposite directed edges both stay.");
        Check(foreign.Document.Edges.Single(e => e.Source == 0).Weight == 2.5 && foreign.Document.Edges.Single(e => e.Source == 1).Weight == 1 &&
            Says(foreign,"ориентированный граф") && Says(foreign,"веса: 1"), $"Foreign GraphML report: {foreign.Report}");
        const string partial = """<graphml><key id="x" for="node" attr.name="x"/><key id="y" for="node" attr.name="y"/><graph><node id="1"><data key="x">1</data><data key="y">2</data></node><node id="2"/><edge source="1" target="2"/></graph></graphml>""";
        var half = Parse(partial, GraphFileFormat.GraphMl);
        Check(half.Positions is null && Says(half,"только у 1"), "Partial coordinates fall back to a seeded layout.");
        Rejects<InvalidDataException>(() => Parse("<graphml><graph><node id=\"1\"><graph/></node></graph></graphml>", GraphFileFormat.GraphMl), "Nested GraphML graphs are rejected.");
        Rejects<InvalidDataException>(() => Parse("<html/>", GraphFileFormat.GraphMl), "Non-GraphML XML is rejected.");
        Rejects<XmlException>(() => Parse("<!DOCTYPE graphml [<!ENTITY e \"x\">]><graphml><graph/></graphml>", GraphFileFormat.GraphMl), "DTD is prohibited.");
        Rejects<InvalidDataException>(() => Parse("""<graphml><key id="x" for="node" attr.name="x"/><graph><node id="1"><data key="x">NaN</data></node></graph></graphml>""", GraphFileFormat.GraphMl),
            "Non-finite coordinates are rejected.");

        // Applying an import: forces stay, layout is fitted; 2D files get slight depth in 3D, flat mode keeps z = 0.
        var current = ForceGraphSimulation.Ready(new() { Graph = KnownGraphKind.Cube, Attraction = 5, Seed = 7 });
        var applied = GraphFileFormats.Apply(current, foreign);
        applied.Validate();
        Check(applied.Graph == KnownGraphKind.Custom && applied.Attraction == 5 && applied.Step == 0 && applied.Checkpoint.Length == 0 &&
            applied.Particles.All(p => p.Position.Length() < 3 && p.Z != 0), "Import keeps forces and fits 2D file coordinates with small depth.");
        var flat = GraphFileFormats.Apply(ForceGraphSimulation.Project(current) with { Flat = true }, back);
        flat.Validate();
        Check(flat.Particles.All(p => p.Z == 0), "Flat mode keeps imported coordinates in the plane.");
        var seeded = GraphFileFormats.Apply(current, list);
        Check(seeded.Particles.Length == 7 && seeded.Step > 0, "Small graphs without coordinates get the usual prepared layout.");
        Check(GraphFileFormats.Apply(current, list).Particles.SequenceEqual(seeded.Particles), "Import layout is deterministic for a seed.");

        // Files: atomic write, no temporary leftovers, extension decides the reader.
        string folder = Path.Combine(AppPaths.DataRoot, "GraphFiles", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        string graphMl = Path.Combine(folder, "граф.graphml"), text = Path.Combine(folder, "граф.txt");
        GraphFileFormats.WriteFile(graphMl, source, GraphFileFormat.GraphMl);
        GraphFileFormats.WriteFile(graphMl, source, GraphFileFormat.GraphMl);
        GraphFileFormats.WriteFile(text, source, GraphFileFormat.EdgeList);
        Check(Directory.GetFiles(folder).Length == 2, "Export replaces files without temporary leftovers.");
        Check(GraphFileFormats.ReadFile(graphMl).Document.Vertices.SequenceEqual(original.Vertices) &&
            EdgeSet(GraphFileFormats.ReadFile(text).Document).SetEquals(EdgeSet(original)) && File.ReadAllText(text).Contains(' '), "Files read back by extension.");
        Directory.Delete(folder, true);
        Console.WriteLine("PASS (force-graph-files): edge list and GraphML import/export, limits, foreign GraphML, safe XML, layout placement.");
    }
}
