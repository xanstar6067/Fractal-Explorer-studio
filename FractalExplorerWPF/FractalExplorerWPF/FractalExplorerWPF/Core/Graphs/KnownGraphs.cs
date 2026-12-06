using FractalExplorerWPF.Models;
using System.Collections.Concurrent;
using System.IO;
using System.IO.Compression;
using System.Runtime.CompilerServices;

namespace FractalExplorerWPF.Core.Graphs;

public readonly record struct GraphEdge(int A, int B);

/// <summary>Исходящие дуги: для неориентированного графа каждая связь даёт две дуги. Edge — номер в <see cref="KnownGraph.Edges"/>.</summary>
public sealed class GraphArcs
{
    public required int[][] To { get; init; }
    public required double[][] Weight { get; init; }
    public required int[][] Edge { get; init; }
    public static GraphArcs FromUndirected(KnownGraph graph)
    {
        var index = new Dictionary<long, int>(graph.Edges.Length);
        for (int i = 0; i < graph.Edges.Length; i++) index[(long)graph.Edges[i].A * graph.Count + graph.Edges[i].B] = i;
        return new() {
            To = graph.Neighbors, Weight = graph.Neighbors.Select(n => Enumerable.Repeat(1.0, n.Length).ToArray()).ToArray(),
            Edge = graph.Neighbors.Select((n, u) => n.Select(w => index[(long)Math.Min(u, w) * graph.Count + Math.Max(u, w)]).ToArray()).ToArray() };
    }
}

/// <summary>Undirected simple graphs, with stable zero-based vertex IDs.</summary>
public sealed class KnownGraph
{
    public required string Name { get; init; }
    public required string Description { get; init; }
    public required int[][] Neighbors { get; init; }
    public required GraphEdge[] Edges { get; init; }
    public int[] Groups { get; init; } = [];
    public string[] Labels { get; init; } = [];
    public int[] Ids { get; init; } = [];
    /// <summary>Ориентированный ли граф. <see cref="Neighbors"/> и <see cref="Edges"/> при этом остаются неориентированным остовом (для укладки и анализа).</summary>
    public bool Directed { get; init; }
    /// <summary>Есть ли веса, отличные от 1.</summary>
    public bool Weighted { get; init; }
    /// <summary>По одному значению на связь из <see cref="Edges"/>: 0 — без направления, 1 — A→B, 2 — B→A, 3 — обе стороны. Пусто — ни одной стрелки.</summary>
    public byte[] EdgeDirection { get; init; } = [];
    /// <summary>Вес связи (при двух встречных дугах — меньший). Пусто — все веса 1.</summary>
    public double[] EdgeWeight { get; init; } = [];
    public double WeightMinimum { get; init; } = 1;
    public double WeightMaximum { get; init; } = 1;
    private GraphArcs? _arcs;
    public GraphArcs Arcs { get => _arcs ??= GraphArcs.FromUndirected(this); init => _arcs = value; }
    public byte Direction(int edge) => EdgeDirection.Length == 0 ? (byte)0 : EdgeDirection[edge];
    public double Weight(int edge) => EdgeWeight.Length == 0 ? 1 : EdgeWeight[edge];
    public int Count => Neighbors.Length;
    public string VertexLabel(int index) => Labels.Length == 0 ? index.ToString(System.Globalization.CultureInfo.InvariantCulture) : $"{Ids[index]} · {Labels[index]}";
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
    private static readonly ConcurrentDictionary<(KnownGraphKind,int),KnownGraph> Graphs = new();
    private static readonly ConditionalWeakTable<CustomGraphDocument,KnownGraph> CustomGraphs = new();
    public static bool IsScalable(KnownGraphKind kind) => kind is >= KnownGraphKind.LargeGrid and <= KnownGraphKind.Communities;
    public static string ChoiceName(KnownGraphKind kind) => kind switch {
        KnownGraphKind.Custom=>"Свой граф",
        KnownGraphKind.Facebook=>"SNAP Facebook · 4 039 вершин",KnownGraphKind.LargeGrid=>"Большая решётка",
        KnownGraphKind.SmallWorld=>"Малый мир",KnownGraphKind.PreferentialAttachment=>"Барабаши–Альберт · m = 3",
        KnownGraphKind.Communities=>"Модульная сеть · четыре сообщества",_=>Get(kind).Name };
    public static KnownGraph Get(ForceGraphSettings s) => s.Graph == KnownGraphKind.Custom
        ? CustomGraphs.GetValue(s.CustomGraph ?? throw new ArgumentException("Отсутствует структура своего графа."), BuildCustom)
        : Get(s.Graph,s.NodeCount);
    public static KnownGraph Get(KnownGraphKind kind,int nodeCount=1000) =>
        kind == KnownGraphKind.Custom ? throw new ArgumentException("Для своего графа требуется документ.") :
        Graphs.GetOrAdd((kind,IsScalable(kind) ? Math.Clamp(nodeCount,100,10000) : 0),key=>key.Item1==KnownGraphKind.Facebook ? LoadFacebook() : IsScalable(key.Item1) ? BuildNetwork(key.Item1,key.Item2) : Build(key.Item1));
    private static KnownGraph BuildCustom(CustomGraphDocument document)
    {
        document.Validate();
        var indices = document.Vertices.Select((v,i)=>(v.Id,i)).ToDictionary(v=>v.Id,v=>v.i);
        int count = document.Vertices.Length;
        // Встречные дуги a→b и b→a сливаются в одну связь остова с направлением «обе стороны».
        var pairs = document.Edges.Select(e=>(From:indices[e.Source],To:indices[e.Target],e.Weight))
            .Select(e=>(A:Math.Min(e.From,e.To),B:Math.Max(e.From,e.To),Forward:e.From<e.To,e.Weight)).ToArray();
        var edges = pairs.Select(p=>new GraphEdge(p.A,p.B)).Distinct().OrderBy(e=>e.A).ThenBy(e=>e.B).ToArray();
        var edgeIndex = new Dictionary<long,int>(edges.Length);
        for (int i=0;i<edges.Length;i++) edgeIndex[(long)edges[i].A*count+edges[i].B]=i;
        var direction = new byte[edges.Length]; var weight = Enumerable.Repeat(double.PositiveInfinity,edges.Length).ToArray();
        var out_ = Enumerable.Range(0,count).Select(_=>new List<(int To,double Weight,int Edge)>()).ToArray();
        foreach (var p in pairs)
        {
            int e=edgeIndex[(long)p.A*count+p.B]; weight[e]=Math.Min(weight[e],p.Weight);
            if (document.Directed)
            {
                direction[e]|=(byte)(p.Forward ? 1 : 2);
                int from=p.Forward ? p.A : p.B, to=p.Forward ? p.B : p.A; out_[from].Add((to,p.Weight,e));
            }
            else { out_[p.A].Add((p.B,p.Weight,e)); out_[p.B].Add((p.A,p.Weight,e)); }
        }
        var neighbors = Enumerable.Range(0,count).Select(_=>new List<int>()).ToArray();
        foreach (var edge in edges) { neighbors[edge.A].Add(edge.B); neighbors[edge.B].Add(edge.A); }
        bool weighted = weight.Length>0 && weight.Any(w=>w!=1);
        var arcs = new GraphArcs {
            To=out_.Select(l=>l.OrderBy(x=>x.To).Select(x=>x.To).ToArray()).ToArray(),
            Weight=out_.Select(l=>l.OrderBy(x=>x.To).Select(x=>x.Weight).ToArray()).ToArray(),
            Edge=out_.Select(l=>l.OrderBy(x=>x.To).Select(x=>x.Edge).ToArray()).ToArray() };
        string kind=(document.Directed ? "ориентированный" : "неориентированный")+(weighted ? " взвешенный" : "");
        return new() { Name=document.Name, Description=$"Собственный {kind} граф. Вершины, связи, направления, веса и названия редактируются в панели; допускаются отдельные компоненты и изолированные вершины. Укладка и показатели анализа не учитывают направления.",
            Edges=edges, Neighbors=neighbors.Select(n=>n.Order().ToArray()).ToArray(), Arcs=arcs, Directed=document.Directed, Weighted=weighted,
            EdgeDirection=document.Directed ? direction : [], EdgeWeight=weighted ? weight : [],
            WeightMinimum=weighted ? weight.Min() : 1, WeightMaximum=weighted ? weight.Max() : 1,
            Ids=document.Vertices.Select(v=>v.Id).ToArray(), Labels=document.Vertices.Select(v=>v.Name).ToArray(), Groups=document.Vertices.Select(v=>v.Group).ToArray() };
    }
    private static KnownGraph LoadFacebook()
    {
        using var resource=typeof(KnownGraphs).Assembly.GetManifestResourceStream("FractalExplorerWPF.Assets.Graphs.facebook_combined.txt.gz")
            ?? throw new InvalidOperationException("В сборке отсутствует набор SNAP Facebook.");
        using var zip=new GZipStream(resource,CompressionMode.Decompress);
        using var reader=new StreamReader(zip);
        var edges=new List<GraphEdge>(); var neighbors=Enumerable.Range(0,4039).Select(_=>new List<int>()).ToArray();
        while(reader.ReadLine() is { } line)
        {
            var parts=line.Split(' ',StringSplitOptions.RemoveEmptyEntries);
            int a=int.Parse(parts[0],System.Globalization.CultureInfo.InvariantCulture),b=int.Parse(parts[1],System.Globalization.CultureInfo.InvariantCulture);
            edges.Add(new(a,b)); neighbors[a].Add(b); neighbors[b].Add(a);
        }
        if(edges.Count!=88234) throw new InvalidOperationException("Повреждён набор SNAP Facebook.");
        return new() { Name="SNAP Facebook · 4 039 вершин",Description="Реальная анонимизированная сеть SNAP: 4 039 вершин, 88 234 связи. McAuley и Leskovec, NIPS 2012. Только номера и связи, без профилей.",
            Edges=edges.ToArray(),Neighbors=neighbors.Select(v=>v.Order().ToArray()).ToArray() };
    }
    private static KnownGraph BuildNetwork(KnownGraphKind kind,int n)
    {
        var edges=new HashSet<GraphEdge>(); var random=new Random(1729);
        var groups=Enumerable.Range(0,n).Select(i=>kind==KnownGraphKind.Communities ? i%4 : 0).ToArray();
        void Add(int a,int b) { if(a!=b) edges.Add(new(Math.Min(a,b),Math.Max(a,b))); }
        if(kind==KnownGraphKind.LargeGrid)
        {
            int width=(int)Math.Ceiling(Math.Sqrt(n));
            for(int i=0;i<n;i++) { if(i%width<width-1 && i+1<n) Add(i,i+1); if(i+width<n) Add(i,i+width); }
        }
        else if(kind==KnownGraphKind.SmallWorld)
        {
            for(int i=0;i<n;i++) for(int offset=1;offset<=3;offset++)
            {
                int target=(i+offset)%n;
                // Keep the nearest-neighbor ring as a connected backbone; rewire longer links.
                if(offset>1 && random.NextDouble()<.1)
                    do { target=random.Next(n); } while(target==i || edges.Contains(new(Math.Min(i,target),Math.Max(i,target))));
                Add(i,target);
            }
        }
        else if(kind==KnownGraphKind.PreferentialAttachment)
        {
            var stubs=new List<int>();
            for(int i=0;i<4;i++) for(int j=i+1;j<4;j++) { Add(i,j); stubs.Add(i); stubs.Add(j); }
            for(int i=4;i<n;i++)
            {
                var targets=new HashSet<int>();
                while(targets.Count<3) targets.Add(stubs[random.Next(stubs.Count)]);
                foreach(int j in targets.Order()) { Add(i,j); stubs.Add(i); stubs.Add(j); }
            }
        }
        else
        {
            for(int group=0;group<4;group++)
            {
                int[] members=Enumerable.Range(0,n).Where(i=>groups[i]==group).ToArray();
                for(int i=0;i<members.Length;i++) Add(members[i],members[(i+1)%members.Length]);
                double log=Math.Log(1-Math.Min(.5,10.0/members.Length));
                for(int i=0;i<members.Length;i++)
                    for(int j=i+1;j<members.Length;j++)
                    {
                        j+=(int)(Math.Log(1-random.NextDouble())/log);
                        if(j<members.Length) Add(members[i],members[j]);
                    }
            }
            for(int i=0;i<4;i++) Add(i,(i+1)%4);
            for(int i=0;i<n/12;i++) Add(random.Next(n),random.Next(n));
        }
        string title=kind switch { KnownGraphKind.LargeGrid=>"Большая решётка",KnownGraphKind.SmallWorld=>"Малый мир · кольцо и дальние связи",KnownGraphKind.PreferentialAttachment=>"Барабаши–Альберт · m = 3",_=>"Модульная сеть · четыре сообщества" };
        string description=kind switch { KnownGraphKind.LargeGrid=>"Открытая квадратная решётка; последняя строка может быть неполной.",KnownGraphKind.SmallWorld=>"Кольцо со степенью около 6: 10% дальних связей перенаправлены. Ближайшие соседи сохраняют связность.",KnownGraphKind.PreferentialAttachment=>"Начальный K₄; каждая новая вершина выбирает три разные вершины пропорционально их степени.",_=>"Четыре кольца со случайными внутренними связями и редкими мостами. Цвет по группе показывает заданную структуру, а не результат поиска сообществ." };
        var sorted=edges.OrderBy(e=>e.A).ThenBy(e=>e.B).ToArray();
        var neighbors=Enumerable.Range(0,n).Select(_=>new List<int>()).ToArray();
        foreach(var e in sorted) { neighbors[e.A].Add(e.B); neighbors[e.B].Add(e.A); }
        return new() { Name=$"{title} · {n:N0}",Description=description,Edges=sorted,Neighbors=neighbors.Select(v=>v.Order().ToArray()).ToArray(),Groups=groups };
    }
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
