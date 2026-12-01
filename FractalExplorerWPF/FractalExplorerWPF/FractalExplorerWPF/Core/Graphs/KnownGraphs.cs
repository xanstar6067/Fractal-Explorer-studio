using FractalExplorerWPF.Models;

namespace FractalExplorerWPF.Core.Graphs;

public readonly record struct GraphEdge(int A, int B);

/// <summary>Undirected simple graphs, with stable zero-based vertex IDs.</summary>
public sealed class KnownGraph
{
    public required string Name { get; init; }
    public required string Description { get; init; }
    public required int[][] Neighbors { get; init; }
    public required GraphEdge[] Edges { get; init; }
    public int Count => Neighbors.Length;
    public int[] Distances(int source)
    {
        var result = Enumerable.Repeat(-1, Count).ToArray();
        if (source < 0 || source >= Count) return result;
        var queue = new Queue<int>(); queue.Enqueue(source); result[source] = 0;
        while (queue.TryDequeue(out int a)) foreach (int b in Neighbors[a])
            if (result[b] < 0) { result[b] = result[a] + 1; queue.Enqueue(b); }
        return result;
    }
    public int[] ShortestPath(int source, int target)
    {
        if (target < 0 || target >= Count) return [];
        int[] distance = Distances(source);
        if (distance[target] < 0) return [];
        var path = new List<int> { target };
        while (target != source) { target = Neighbors[target].First(i => distance[i] == distance[target] - 1); path.Add(target); }
        path.Reverse(); return path.ToArray();
    }
}

public static class KnownGraphs
{
    private static readonly IReadOnlyDictionary<KnownGraphKind, KnownGraph> Graphs =
        Enum.GetValues<KnownGraphKind>().ToDictionary(k => k, Build);
    public static KnownGraph Get(KnownGraphKind kind) => Graphs[kind];
    private static KnownGraph Build(KnownGraphKind kind)
    {
        int n = kind switch { KnownGraphKind.Petersen => 10, KnownGraphKind.Dodecahedron => 20,
            KnownGraphKind.Cube => 8, KnownGraphKind.Tesseract => 16, KnownGraphKind.Cycle => 12,
            KnownGraphKind.Wheel => 13, KnownGraphKind.Complete => 6, KnownGraphKind.Bipartite => 6,
            KnownGraphKind.BinaryTree => 63, _ => 64 };
        var edges = new HashSet<GraphEdge>();
        void Add(int a, int b) { if (a != b) edges.Add(new(Math.Min(a,b), Math.Max(a,b))); }
        switch (kind)
        {
            case KnownGraphKind.Petersen:
            case KnownGraphKind.Dodecahedron:
                int m = n / 2;
                for (int i = 0; i < m; i++) { Add(i, (i+1)%m); Add(i, i+m); Add(i+m, (i+2)%m+m); }
                break;
            case KnownGraphKind.Cube:
            case KnownGraphKind.Tesseract:
                for (int i = 0; i < n; i++) for (int bit = 1; bit < n; bit <<= 1) Add(i, i ^ bit);
                break;
            case KnownGraphKind.Cycle:
                for (int i = 0; i < n; i++) Add(i, (i+1)%n);
                break;
            case KnownGraphKind.Wheel:
                for (int i = 1; i < n; i++) { Add(0,i); Add(i, i == n-1 ? 1 : i+1); }
                break;
            case KnownGraphKind.Complete:
                for (int i = 0; i < n; i++) for (int j = i+1; j < n; j++) Add(i,j);
                break;
            case KnownGraphKind.Bipartite:
                for (int i = 0; i < 3; i++) for (int j = 3; j < 6; j++) Add(i,j);
                break;
            case KnownGraphKind.BinaryTree:
                for (int i = 1; i < n; i++) Add((i-1)/2,i);
                break;
            case KnownGraphKind.Grid:
                for (int y = 0; y < 8; y++) for (int x = 0; x < 8; x++)
                { if (x < 7) Add(y*8+x,y*8+x+1); if (y < 7) Add(y*8+x,(y+1)*8+x); }
                break;
        }
        string name = kind switch { KnownGraphKind.Petersen => "Граф Петерсена", KnownGraphKind.Dodecahedron => "Граф додекаэдра",
            KnownGraphKind.Cube => "Куб Q₃", KnownGraphKind.Tesseract => "Тессеракт Q₄", KnownGraphKind.Cycle => "Цикл C₁₂",
            KnownGraphKind.Wheel => "Колесо W₁₃", KnownGraphKind.Complete => "Полный граф K₆", KnownGraphKind.Bipartite => "Двудольный K₃,₃",
            KnownGraphKind.BinaryTree => "Двоичное дерево · 6 уровней", _ => "Квадратная решётка 8 × 8" };
        string description = kind switch {
            KnownGraphKind.Petersen => "Обобщённый граф Петерсена GP(5,2): внешний пятиугольник, внутренняя звезда и пять спиц.",
            KnownGraphKind.Dodecahedron => "Каркас додекаэдра, GP(10,2). Силовая укладка ищет расположение; симметрия тела не навязывается.",
            KnownGraphKind.Cube or KnownGraphKind.Tesseract => "Двоичные строки соединены, если различаются ровно одним битом. Q₄ укладывается в трёхмерное пространство.",
            KnownGraphKind.Bipartite => "Две доли по три вершины; каждая вершина соединена со всеми вершинами другой доли.",
            KnownGraphKind.Complete => "Каждая пара различных вершин соединена ребром.",
            KnownGraphKind.Wheel => "Цикл из 12 вершин и центральная вершина, связанная со всем циклом.",
            KnownGraphKind.BinaryTree => "Корень 0; у каждой внутренней вершины два потомка. Всего 63 вершины.",
            KnownGraphKind.Grid => "Связи только между горизонтальными и вертикальными соседями, без замыкания границ.",
            _ => "Замкнутая цепочка из 12 вершин; степень каждой вершины равна двум." };
        GraphEdge[] sorted = edges.OrderBy(e=>e.A).ThenBy(e=>e.B).ToArray();
        var neighbors = Enumerable.Range(0,n).Select(_ => new List<int>()).ToArray();
        foreach (var e in sorted) { neighbors[e.A].Add(e.B); neighbors[e.B].Add(e.A); }
        return new() { Name=name, Description=description, Edges=sorted, Neighbors=neighbors.Select(v=>v.Order().ToArray()).ToArray() };
    }
}
