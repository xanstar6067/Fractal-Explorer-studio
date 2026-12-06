using System.Globalization;
using System.IO;
using System.Numerics;
using System.Text;
using System.Xml;
using FractalExplorerWPF.Core.Graphs;
using FractalExplorerWPF.Models;

namespace FractalExplorerWPF.Infrastructure;

public enum GraphFileFormat { EdgeList, GraphMl }

/// <summary>Imported topology plus optional file coordinates (all vertices or none) and what was ignored.</summary>
public sealed record GraphImport(CustomGraphDocument Document, Vector3[]? Positions, bool HasDepth, string Report);

/// <summary>
/// Reads and writes simple graphs, undirected or directed, with optional positive edge weights: an edge list (TXT/CSV/TSV) and GraphML.
/// Loops and repeated links are dropped and counted in the report; invalid weights become 1.
/// </summary>
public static class GraphFileFormats
{
    public const long MaximumFileBytes = 64L << 20;
    public const string OpenFilter = "Графы (*.graphml;*.txt;*.csv;*.tsv;*.edges)|*.graphml;*.txt;*.csv;*.tsv;*.edges|GraphML (*.graphml)|*.graphml|Список рёбер (*.txt;*.csv;*.tsv;*.edges)|*.txt;*.csv;*.tsv;*.edges|Все файлы (*.*)|*.*";
    public const string SaveFilter = "GraphML · названия, группы и координаты (*.graphml)|*.graphml|Список рёбер CSV (*.csv)|*.csv|Список рёбер TXT (*.txt)|*.txt";

    public static GraphFileFormat Detect(string path) =>
        Path.GetExtension(path).Equals(".graphml", StringComparison.OrdinalIgnoreCase) || Path.GetExtension(path).Equals(".xml", StringComparison.OrdinalIgnoreCase)
            ? GraphFileFormat.GraphMl : GraphFileFormat.EdgeList;

    public static GraphImport ReadFile(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists) throw new FileNotFoundException("Файл графа не найден.", path);
        if (info.Length > MaximumFileBytes) throw new InvalidDataException($"Файл больше {MaximumFileBytes >> 20} МБ.");
        using var reader = new StreamReader(path, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return Read(reader, Detect(path), Path.GetFileNameWithoutExtension(path));
    }

    public static GraphImport Read(TextReader reader, GraphFileFormat format, string graphName) =>
        format == GraphFileFormat.GraphMl ? ReadGraphMl(reader, graphName) : ReadEdgeList(reader, graphName);

    // ---------------------------------------------------------------- import

    private sealed class Builder(string fileName)
    {
        private readonly Dictionary<string, int> _index = new(StringComparer.Ordinal);
        public readonly List<string> Keys = [];
        public readonly List<string?> Labels = [];
        public readonly List<int> Groups = [];
        public readonly List<Vector3?> Positions = [];
        public readonly List<(int A, int B, double Weight, bool Directed)> Edges = [];
        public string? GraphName;
        public int Loops, Repeats, Weighted, BadWeights, ClampedGroups, LongLabels;
        public bool SawDepth, DirectedFile;

        public int Vertex(string key)
        {
            key = key.Trim();
            if (key.Length == 0) throw new InvalidDataException("Пустой идентификатор вершины.");
            if (_index.TryGetValue(key, out int i)) return i;
            if (Keys.Count >= CustomGraphDocument.MaximumVertices)
                throw new InvalidDataException($"В файле больше {CustomGraphDocument.MaximumVertices:N0} вершин — это предел своего графа.");
            _index[key] = i = Keys.Count;
            Keys.Add(key); Labels.Add(null); Groups.Add(0); Positions.Add(null);
            return i;
        }
        /// <summary>Запоминает связь; возвращает её номер или −1 для петли. Повторы и направление разбираются в <see cref="Build"/>.</summary>
        public int Edge(int a, int b, bool directed = false)
        {
            if (a == b) { Loops++; return -1; }
            if (Edges.Count >= 4 * CustomGraphDocument.MaximumEdges)
                throw new InvalidDataException($"В файле больше {4 * CustomGraphDocument.MaximumEdges:N0} строк связей — предел своего графа {CustomGraphDocument.MaximumEdges:N0} рёбер.");
            Edges.Add((a, b, 1, directed));
            return Edges.Count - 1;
        }
        public void SetWeight(int edge, string text)
        {
            text = text.Trim();
            if (edge < 0 || text.Length == 0) return;
            if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double weight) && double.IsFinite(weight) &&
                weight >= CustomGraphDocument.MinimumWeight && weight <= CustomGraphDocument.MaximumWeight)
            { Edges[edge] = Edges[edge] with { Weight = weight }; if (weight != 1) Weighted++; }
            else BadWeights++;
        }
        public void Group(int vertex, string text)
        {
            text = text.Trim();
            if (text.Length == 0) return;
            if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) || !double.IsFinite(value))
                throw new InvalidDataException($"Группа вершины «{Keys[vertex]}» должна быть числом.");
            int group = (int)Math.Round(value);
            if (group is < 0 or > 255 || group != value) ClampedGroups++;
            Groups[vertex] = Math.Clamp(group, 0, 255);
        }

        public GraphImport Build()
        {
            if (Keys.Count == 0) throw new InvalidDataException("В файле нет ни одной вершины или связи.");
            // Non-negative integer keys keep their numbers; otherwise vertices are renumbered in file order and the key becomes the name.
            bool numeric = Keys.All(k => int.TryParse(k, NumberStyles.None, CultureInfo.InvariantCulture, out int id) && id < int.MaxValue - 1) &&
                Keys.Select(k => int.Parse(k, CultureInfo.InvariantCulture)).Distinct().Count() == Keys.Count; // "01" and "1" are different keys
            var ids = numeric ? Keys.Select(k => int.Parse(k, CultureInfo.InvariantCulture)).ToArray() : Enumerable.Range(0, Keys.Count).ToArray();
            var vertices = new GraphVertex[Keys.Count];
            for (int i = 0; i < vertices.Length; i++)
            {
                string? label = Labels[i] ?? (numeric ? null : Keys[i]);
                vertices[i] = new(ids[i], label is null ? $"Вершина {ids[i]}" : CleanName(label, 80, $"Вершина {ids[i]}", ref LongLabels), Groups[i]);
            }
            int ignored = 0;
            // Граф ориентированный, если так сказано в файле или хотя бы одна связь ориентирована; обычные связи тогда идут в обе стороны.
            bool directed = DirectedFile || Edges.Any(e => e.Directed);
            var seen = new Dictionary<(int, int), int>(); var connections = new List<GraphConnection>();
            foreach (var e in Edges)
            {
                bool one = DirectedFile || e.Directed;
                foreach (var (from, to) in directed && !one ? new[] { (e.A, e.B), (e.B, e.A) } : new[] { (e.A, e.B) })
                {
                    var key = directed ? (from, to) : (Math.Min(from, to), Math.Max(from, to));
                    if (seen.TryGetValue(key, out int existing))
                    {
                        Repeats++;
                        if (e.Weight < connections[existing].Weight) connections[existing] = connections[existing] with { Weight = e.Weight };
                        continue;
                    }
                    if (connections.Count >= CustomGraphDocument.MaximumEdges)
                        throw new InvalidDataException($"В файле больше {CustomGraphDocument.MaximumEdges:N0} рёбер — это предел своего графа.");
                    seen[key] = connections.Count;
                    connections.Add(directed ? new(ids[from], ids[to], e.Weight) : new(ids[key.Item1], ids[key.Item2], e.Weight));
                }
            }
            var document = new CustomGraphDocument {
                Name = CleanName(GraphName ?? fileName, 120, "Импортированный граф", ref ignored),
                NextId = ids.Max() + 1, Vertices = vertices, Directed = directed, Edges = [.. connections] };
            document.Validate();

            int located = Positions.Count(p => p.HasValue);
            Vector3[]? positions = located == Keys.Count ? Positions.Select(p => p!.Value).ToArray() : null;
            var report = new StringBuilder($"Импортировано: {Count(vertices.Length, "вершина", "вершины", "вершин")}, {Count(document.Edges.Length, "ребро", "ребра", "рёбер")}");
            report.Append(positions is null ? "" : SawDepth ? ", координаты x/y/z из файла" : ", координаты x/y из файла");
            if (directed) report.Append(", ориентированный граф");
            if (Weighted > 0) report.Append($", веса: {Weighted:N0}");
            report.Append('.');
            var notes = new List<string>();
            if (located > 0 && positions is null) notes.Add($"координаты есть только у {Count(located, "вершины", "вершин", "вершин")} — расположение построено заново");
            if (Loops > 0) notes.Add($"петель пропущено: {Loops:N0}");
            if (Repeats > 0) notes.Add($"повторных и обратных связей пропущено: {Repeats:N0}");
            if (BadWeights > 0) notes.Add($"недопустимых весов заменено единицей: {BadWeights:N0} (допустимо от {CustomGraphDocument.MinimumWeight:G} до {CustomGraphDocument.MaximumWeight:G})");
            if (ClampedGroups > 0) notes.Add($"групп округлено или ограничено 0–255: {ClampedGroups:N0}");
            if (LongLabels > 0) notes.Add($"названий сокращено или очищено: {LongLabels:N0}");
            if (notes.Count > 0) report.Append(' ').Append(char.ToUpper(notes[0][0])).Append(notes[0][1..]).Append(string.Concat(notes.Skip(1).Select(n => "; " + n))).Append('.');
            return new(document, positions, SawDepth, report.ToString());
        }
    }

    /// <summary>"1 ребро", "3 ребра", "5 рёбер".</summary>
    public static string Count(int n, string one, string few, string many)
    {
        int tens = n % 100, units = n % 10;
        string word = tens is >= 11 and <= 14 ? many : units == 1 ? one : units is >= 2 and <= 4 ? few : many;
        return $"{n.ToString("N0", CultureInfo.GetCultureInfo("ru-RU"))} {word}";
    }

    private static string CleanName(string text, int maximum, string fallback, ref int changed)
    {
        var clean = new string(text.Select(c => char.IsControl(c) ? ' ' : c).ToArray()).Trim();
        if (clean.Length > maximum) clean = clean[..maximum].TrimEnd();
        if (clean != text) changed++;
        return clean.Length == 0 ? fallback : clean;
    }

    private static GraphImport ReadEdgeList(TextReader reader, string fileName)
    {
        var builder = new Builder(fileName);
        int lineNumber = 0, weightColumn = 2, typeColumn = -1;
        bool header = false;
        while (reader.ReadLine() is { } raw)
        {
            lineNumber++;
            string line = raw.Trim();
            // Строка «# directed» делает все связи ориентированными (так пишет экспорт).
            if (line.Length > 0 && line[0] == '#' && line[1..].Trim().Equals("directed", StringComparison.OrdinalIgnoreCase)) builder.DirectedFile = true;
            if (line.Length == 0 || line[0] is '#' or '%' || line.StartsWith("//", StringComparison.Ordinal)) continue;
            string[] parts = Split(line);
            if (parts.Length == 0) continue;
            // A first line like "source,target" or "Source;Target;Weight" is a header, not two vertices.
            if (!header && builder.Keys.Count == 0 && parts.Length >= 2 && IsHeader(parts[0]) && IsHeader(parts[1]))
            {
                header = true;
                for (int i = 2; i < parts.Length; i++)
                {
                    string name = parts[i].Trim().ToLowerInvariant();
                    if (name is "weight" or "value" or "w" or "cost" or "length") weightColumn = i;
                    else if (name == "type") typeColumn = i;
                }
                continue;
            }
            header = true;
            int a = builder.Vertex(parts[0]);
            if (parts.Length == 1) continue; // isolated vertex
            int b = builder.Vertex(parts[1]);
            // Gephi: колонка Type = Directed/Undirected у каждой связи.
            bool directed = typeColumn >= 0 && typeColumn < parts.Length && parts[typeColumn].Trim().Equals("directed", StringComparison.OrdinalIgnoreCase);
            int edge = builder.Edge(a, b, directed);
            if (weightColumn < parts.Length && parts[weightColumn].Length > 0) builder.SetWeight(edge, parts[weightColumn]);
        }
        return builder.Build();

        static bool IsHeader(string token) => token.Trim().ToLowerInvariant() is "source" or "target" or "from" or "to" or "node1" or "node2" or "u" or "v" or "id1" or "id2";
    }

    private static string[] Split(string line)
    {
        char separator = line.Contains('\t') ? '\t' : line.Contains(',') ? ',' : line.Contains(';') ? ';' : ' ';
        var parts = separator == ' '
            ? line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            : line.Split(separator).Select(p => p.Trim()).ToArray();
        for (int i = 0; i < parts.Length; i++)
            if (parts[i].Length >= 2 && parts[i][0] == '"' && parts[i][^1] == '"') parts[i] = parts[i][1..^1].Replace("\"\"", "\"");
        return parts;
    }

    private static GraphImport ReadGraphMl(TextReader text, string fileName)
    {
        var builder = new Builder(fileName);
        var keys = new Dictionary<string, string>(StringComparer.Ordinal); // key id → role
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreComments = true, IgnoreWhitespace = true };
        using var xml = XmlReader.Create(text, settings);
        bool sawGraph = false, defaultDirected = false;
        int vertex = -1, lastEdge = -1; bool inEdge = false; int depth = 0;
        var coordinates = new float?[3];
        bool advanced = false;
        while (advanced || xml.Read())
        {
            advanced = false;
            if (xml.NodeType == XmlNodeType.EndElement)
            {
                if (xml.LocalName == "node" && vertex >= 0) { FinishNode(); vertex = -1; }
                else if (xml.LocalName == "edge") inEdge = false;
                else if (xml.LocalName == "graph") depth--;
                continue;
            }
            if (xml.NodeType != XmlNodeType.Element) continue;
            switch (xml.LocalName)
            {
                case "key":
                    if (xml.GetAttribute("id") is { } id && Role(xml.GetAttribute("attr.name"), xml.GetAttribute("for")) is { } role) keys[id] = role;
                    break;
                case "graph":
                    if (++depth > 1) throw new InvalidDataException("Вложенные графы GraphML не поддерживаются.");
                    sawGraph = true;
                    defaultDirected = string.Equals(xml.GetAttribute("edgedefault"), "directed", StringComparison.OrdinalIgnoreCase);
                    break;
                case "node":
                    if (depth == 0) break;
                    vertex = builder.Vertex(xml.GetAttribute("id") ?? throw new InvalidDataException("У вершины GraphML нет атрибута id."));
                    Array.Clear(coordinates);
                    if (xml.IsEmptyElement) { FinishNode(); vertex = -1; }
                    break;
                case "edge":
                    if (depth == 0) break;
                    int a = builder.Vertex(xml.GetAttribute("source") ?? throw new InvalidDataException("У ребра GraphML нет source."));
                    int b = builder.Vertex(xml.GetAttribute("target") ?? throw new InvalidDataException("У ребра GraphML нет target."));
                    string? directed = xml.GetAttribute("directed");
                    lastEdge = builder.Edge(a, b, directed is null ? defaultDirected : directed.Equals("true", StringComparison.OrdinalIgnoreCase));
                    inEdge = !xml.IsEmptyElement;
                    break;
                case "data":
                    // Unknown data (yEd graphics and so on) is not consumed: its child elements are read by this loop.
                    if (xml.GetAttribute("key") is not { } key || !keys.TryGetValue(key, out var dataRole)) break;
                    string value = xml.ReadElementContentAsString();
                    advanced = true;
                    if (inEdge) { if (dataRole == "weight") builder.SetWeight(lastEdge, value); break; }
                    if (vertex < 0) { if (dataRole == "label" && depth == 1) builder.GraphName = value; break; }
                    switch (dataRole)
                    {
                        case "label": builder.Labels[vertex] = value; break;
                        case "group": builder.Group(vertex, value); break;
                        case "x" or "y" or "z":
                            if (!double.TryParse(value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double c) || !double.IsFinite(c) || Math.Abs(c) > 1e30)
                                throw new InvalidDataException($"Координата {dataRole} вершины «{builder.Keys[vertex]}» не является конечным числом.");
                            coordinates[dataRole[0] - 'x'] = (float)c;
                            break;
                    }
                    break;
                case "Geometry" when vertex >= 0 && coordinates[0] is null:
                    // yEd: y:ShapeNode/y:Geometry x, y.
                    if (double.TryParse(xml.GetAttribute("x"), NumberStyles.Float, CultureInfo.InvariantCulture, out double gx) &&
                        double.TryParse(xml.GetAttribute("y"), NumberStyles.Float, CultureInfo.InvariantCulture, out double gy) &&
                        double.IsFinite(gx) && double.IsFinite(gy) && Math.Abs(gx) < 1e30 && Math.Abs(gy) < 1e30)
                    { coordinates[0] = (float)gx; coordinates[1] = (float)gy; }
                    break;
                case "NodeLabel" when vertex >= 0 && builder.Labels[vertex] is null:
                    // yEd: label text is mixed with nested label-model elements.
                    using (var label = xml.ReadSubtree())
                    {
                        var textOnly = new StringBuilder();
                        label.Read();
                        while (label.Read()) if (label.Depth == 1 && label.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) textOnly.Append(label.Value);
                        if (textOnly.ToString().Trim() is { Length: > 0 } labelText) builder.Labels[vertex] = labelText;
                    }
                    break;
            }
        }
        if (!sawGraph) throw new InvalidDataException("Это не GraphML: не найден элемент <graph>.");
        return builder.Build();

        void FinishNode()
        {
            if (coordinates[0] is { } x && coordinates[1] is { } y)
            {
                builder.Positions[vertex] = new Vector3(x, y, coordinates[2] ?? 0);
                if (coordinates[2] is { } z && z != 0) builder.SawDepth = true;
            }
        }
        static string? Role(string? name, string? scope)
        {
            string n = (name ?? "").Trim().ToLowerInvariant();
            if (scope is "edge") return n is "weight" or "value" ? "weight" : null;
            return n switch {
                "label" or "name" or "title" => "label",
                "group" or "community" or "modularity_class" or "cluster" or "class" => "group",
                "x" or "y" or "z" => n,
                _ => null };
        }
    }

    // ---------------------------------------------------------------- export

    public static GraphFileFormat FormatForSaveFilter(int filterIndex) => filterIndex == 1 ? GraphFileFormat.GraphMl : GraphFileFormat.EdgeList;

    public static void WriteFile(string path, ForceGraphSettings settings, GraphFileFormat format)
    {
        // Write next to the target and replace it only after the whole file is ready.
        string temporary = path + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
        try
        {
            using (var writer = new StreamWriter(temporary, false, new UTF8Encoding(false)))
                Write(writer, settings, format, separator: Path.GetExtension(path).Equals(".txt", StringComparison.OrdinalIgnoreCase) ? ' ' : ',');
            File.Move(temporary, path, overwrite: true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    public static void Write(TextWriter writer, ForceGraphSettings settings, GraphFileFormat format, char separator = ',')
    {
        var graph = KnownGraphs.Get(settings);
        int[] ids = graph.Ids.Length == graph.Count ? graph.Ids : Enumerable.Range(0, graph.Count).ToArray();
        if (format == GraphFileFormat.EdgeList) WriteEdgeList(writer, graph, ids, separator);
        else WriteGraphMl(writer, graph, ids, settings);
    }

    private static void WriteEdgeList(TextWriter writer, KnownGraph graph, int[] ids, char separator)
    {
        writer.WriteLine($"# {graph.Name.Replace('\n', ' ')}");
        writer.WriteLine(graph.Directed ? "# directed" : "# undirected");
        int links = graph.Arcs.To.Sum(t => t.Length); if (!graph.Directed) links /= 2;
        writer.WriteLine($"# {(graph.Directed ? "Ориентированный" : "Неориентированный")} граф{(graph.Weighted ? " с весами" : "")}: {graph.Count} вершин, {links} связей. Одиночный номер в строке — изолированная вершина.");
        writer.WriteLine(separator == ',' ? (graph.Weighted ? "source,target,weight" : "source,target") : (graph.Weighted ? "# source target weight" : "# source target"));
        for (int u = 0; u < graph.Count; u++)
            for (int k = 0; k < graph.Arcs.To[u].Length; k++)
            {
                int w = graph.Arcs.To[u][k]; if (!graph.Directed && u > w) continue;
                writer.WriteLine($"{ids[u]}{separator}{ids[w]}" + (graph.Weighted ? separator + graph.Arcs.Weight[u][k].ToString("R", CultureInfo.InvariantCulture) : ""));
            }
        for (int i = 0; i < graph.Count; i++)
            if (graph.Neighbors[i].Length == 0) writer.WriteLine(ids[i].ToString(CultureInfo.InvariantCulture));
    }

    private static void WriteGraphMl(TextWriter writer, KnownGraph graph, int[] ids, ForceGraphSettings settings)
    {
        using var xml = XmlWriter.Create(writer, new XmlWriterSettings { Indent = true, Encoding = new UTF8Encoding(false) });
        xml.WriteStartDocument();
        xml.WriteStartElement("graphml", "http://graphml.graphdrawing.org/xmlns");
        Key("label", "graph", "string"); Key("label", "node", "string"); Key("group", "node", "int");
        Key("x", "node", "double"); Key("y", "node", "double"); Key("z", "node", "double");
        if (graph.Weighted) Key("weight", "edge", "double");
        xml.WriteStartElement("graph");
        xml.WriteAttributeString("id", "G"); xml.WriteAttributeString("edgedefault", graph.Directed ? "directed" : "undirected");
        Data("graph_label", graph.Name);
        var particles = settings.Particles.Length == graph.Count ? settings.Particles : null;
        for (int i = 0; i < graph.Count; i++)
        {
            xml.WriteStartElement("node"); xml.WriteAttributeString("id", ids[i].ToString(CultureInfo.InvariantCulture));
            Data("node_label", graph.Labels.Length == graph.Count ? graph.Labels[i] : $"Вершина {ids[i]}");
            Data("node_group", (graph.Groups.Length == graph.Count ? graph.Groups[i] : 0).ToString(CultureInfo.InvariantCulture));
            if (particles is not null)
            {
                Data("node_x", particles[i].X.ToString("R", CultureInfo.InvariantCulture));
                Data("node_y", particles[i].Y.ToString("R", CultureInfo.InvariantCulture));
                Data("node_z", particles[i].Z.ToString("R", CultureInfo.InvariantCulture));
            }
            xml.WriteEndElement();
        }
        for (int u = 0; u < graph.Count; u++)
            for (int k = 0; k < graph.Arcs.To[u].Length; k++)
            {
                int w = graph.Arcs.To[u][k]; if (!graph.Directed && u > w) continue;
                xml.WriteStartElement("edge");
                xml.WriteAttributeString("source", ids[u].ToString(CultureInfo.InvariantCulture));
                xml.WriteAttributeString("target", ids[w].ToString(CultureInfo.InvariantCulture));
                if (graph.Weighted) Data("edge_weight", graph.Arcs.Weight[u][k].ToString("R", CultureInfo.InvariantCulture));
                xml.WriteEndElement();
            }
        xml.WriteEndElement(); xml.WriteEndElement(); xml.WriteEndDocument();
        xml.Flush();

        void Key(string name, string scope, string type)
        {
            xml.WriteStartElement("key");
            xml.WriteAttributeString("id", $"{scope}_{name}"); xml.WriteAttributeString("for", scope);
            xml.WriteAttributeString("attr.name", name); xml.WriteAttributeString("attr.type", type);
            xml.WriteEndElement();
        }
        void Data(string key, string value)
        {
            xml.WriteStartElement("data"); xml.WriteAttributeString("key", key); xml.WriteString(value); xml.WriteEndElement();
        }
    }

    // ---------------------------------------------------------------- apply

    /// <summary>Replaces the graph in <paramref name="settings"/>; forces and appearance stay, the layout and checkpoint are new.</summary>
    public static ForceGraphSettings Apply(ForceGraphSettings settings, GraphImport import)
    {
        var next = settings with { Graph = KnownGraphKind.Custom, CustomGraph = import.Document, Particles = [], Selected = -1, PathTarget = -1, Marked = [],
            Step = 0, Checkpoint = [], CheckpointStep = 0 };
        if (import.Positions is not { } points) return ForceGraphSimulation.Ready(next);

        // Fit file coordinates (pixels in Gephi/yEd) into the same working size as a seeded start.
        int count = points.Length;
        var center = points.Aggregate(Vector3.Zero, (sum, p) => sum + p) / count;
        float radius = points.Max(p => Vector3.Distance(p, center));
        float target = 1.5f * (count <= 64 ? 1 : MathF.Pow(count / 64f, 1f / 3));
        float scale = radius > 1e-12f ? target / radius : 1;
        var random = new Random(settings.Seed);
        var particles = new GraphParticle[count];
        for (int i = 0; i < count; i++)
        {
            var p = (points[i] - center) * scale;
            if (settings.Flat) p.Z = 0;
            // Flat file coordinates in 3D: a small deterministic depth lets the layout leave the plane.
            else if (!import.HasDepth) p.Z = (float)(random.NextDouble() * 2 - 1) * .02f * target;
            particles[i] = GraphParticle.At(p);
        }
        // Coincident file points would sit on top of each other; the solver separates them deterministically.
        var result = next with { Particles = particles };
        result.Validate();
        return result;
    }
}
