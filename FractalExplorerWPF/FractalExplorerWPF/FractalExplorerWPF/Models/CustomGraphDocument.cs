namespace FractalExplorerWPF.Models;

public readonly record struct GraphVertex(int Id, string Name, int Group = 0);
/// <summary>Связь Source → Target (в неориентированном графе направление не значимо). Вес — положительное конечное число, по умолчанию 1.</summary>
public readonly record struct GraphConnection
{
    /// <summary>Конструктор для JSON: в старых файлах веса нет, и тогда он равен 1.</summary>
    [System.Text.Json.Serialization.JsonConstructor]
    public GraphConnection(int source, int target, double weight = 1) { Source = source; Target = target; Weight = weight; }
    public int Source { get; init; }
    public int Target { get; init; }
    public double Weight { get; init; }
    public void Deconstruct(out int source, out int target, out double weight) { source = Source; target = Target; weight = Weight; }
}

/// <summary>Simple graph without loops, undirected or directed (then a→b and b→a may coexist). IDs survive deletion; all arrays are immutable snapshots.</summary>
public sealed record CustomGraphDocument
{
    public const int MaximumVertices = 10000;
    public const int MaximumEdges = 200000;
    public const double MinimumWeight = 1e-6, MaximumWeight = 1e6;
    public bool Directed { get; init; }
    public string Name { get; init; } = "Мой граф";
    public int NextId { get; init; } = 1;
    public GraphVertex[] Vertices { get; init; } = [new(0, "Вершина 0")];
    public GraphConnection[] Edges { get; init; } = [];

    public CustomGraphDocument DeepClone() => this with { Vertices = [.. Vertices], Edges = [.. Edges] };
    public void Validate()
    {
        ValidateName(Name, 120, "Название графа");
        if (Vertices is null || Vertices.Length is < 1 or > MaximumVertices || Edges is null || Edges.Length > MaximumEdges)
            throw new ArgumentException($"Граф должен содержать 1–{MaximumVertices} вершин и не более {MaximumEdges} рёбер.");
        var ids = new HashSet<int>();
        foreach (var vertex in Vertices)
        {
            if (vertex.Id < 0 || vertex.Id >= NextId || !ids.Add(vertex.Id) || vertex.Group is < 0 or > 255)
                throw new ArgumentException("Некорректный номер, группа или повтор вершины.");
            ValidateName(vertex.Name, 80, "Название вершины");
        }
        var edges = new HashSet<(int, int)>();
        foreach (var edge in Edges)
        {
            if (!double.IsFinite(edge.Weight) || edge.Weight < MinimumWeight || edge.Weight > MaximumWeight)
                throw new ArgumentException($"Вес связи: допустимо от {MinimumWeight:G} до {MaximumWeight:G}.");
            var key = Directed ? (edge.Source, edge.Target) : (Math.Min(edge.Source, edge.Target), Math.Max(edge.Source, edge.Target));
            if (edge.Source == edge.Target || !ids.Contains(edge.Source) || !ids.Contains(edge.Target) || !edges.Add(key))
                throw new ArgumentException("Ребро содержит отсутствующую вершину, петлю или повтор связи.");
        }
    }
    internal static void ValidateName(string? name, int maximum, string field)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > maximum || name.Any(char.IsControl))
            throw new ArgumentException($"{field}: введите от 1 до {maximum} символов в одной строке.");
    }
}
