using System.Globalization;
using FractalExplorerWPF.Models;

namespace FractalExplorerWPF.Core.Graphs;

public sealed record GraphProcedureDefinition(GraphProcedureKind Kind, string Name, string Description, bool UsesTarget = false);

/// <summary>Состояние вершин и рёбер на одном шаге алгоритма (изолированный снимок).</summary>
public sealed class ProcedureFrame(int step, byte[] vertex, byte[] edge, int[] classes)
{
    public int Step { get; } = step;
    public byte[] Vertex { get; } = vertex;
    public byte[] Edge { get; } = edge;
    /// <summary>Номер класса вершины (компонента, цвет, доля) или −1.</summary>
    public int[] Classes { get; } = classes;
    public ProcedureFrame Clone() => new(Step, [.. Vertex], [.. Edge], [.. Classes]);
}

/// <summary>Окраска и яркость, которые рендер подставляет вместо обычных каналов, пока алгоритм включён.</summary>
public sealed record ProcedureView(float[] Channel, float[] VertexEmphasis, float[] EdgeEmphasis);

/// <summary>
/// Классические алгоритмы, записанные как цепочка шагов. Шаг хранит только изменения состояния, поэтому любой кадр
/// восстанавливается с контрольных точек и по шагам можно идти вперёд и назад. Результат детерминирован и не зависит от укладки.
/// </summary>
public sealed class GraphProcedureRun
{
    public const byte VertexIdle = 0, VertexWaiting = 1, VertexCurrent = 2, VertexDone = 3, VertexResult = 4;
    public const byte EdgeIdle = 0, EdgeLooked = 1, EdgeUsed = 2, EdgeRejected = 3, EdgeSpecial = 4;

    internal enum Note { Start, BfsVisit, BfsFound, BfsMissing, Finish, DfsEnter, DfsBack, Component, Take, Skip, Color, Visit, Conflict, Try, NotApplicable, BridgeEnter, BridgeLeave, Truncated,
        DijkstraSettle, DijkstraFound, Strong, TopoTake, TopoCycle, FlowAugment, FlowCut, FlowNeedTarget }
    internal readonly record struct Info(Note Note, int A, int B, int C, double X = 0, double Y = 0);
    internal readonly record struct Change(int Index, bool IsEdge, byte State, int Class);
    internal const int KeepClass = int.MinValue;

    private readonly object _lock = new();
    private readonly SortedDictionary<int, ProcedureFrame> _checkpoints = [];
    private readonly int _stride;

    public KnownGraph Graph { get; }
    public GraphProcedureKind Kind { get; }
    public int Source { get; }
    public int Target { get; }
    public bool UsesClasses { get; internal set; }
    public int ClassCount { get; internal set; }
    public string FinalText { get; internal set; } = "";
    public bool Truncated { get; internal set; }
    internal Info[] Infos { get; }
    internal int[] ChangeStart { get; }
    internal Change[] Changes { get; }
    public int StepCount => Infos.Length - 1;

    internal GraphProcedureRun(KnownGraph graph, GraphProcedureKind kind, int source, int target, Info[] infos, int[] changeStart, Change[] changes)
    {
        Graph = graph; Kind = kind; Source = source; Target = target; Infos = infos; ChangeStart = changeStart; Changes = changes;
        _stride = Math.Max(256, StepCount / 48);
        var empty = new ProcedureFrame(0, new byte[graph.Count], new byte[graph.Edges.Length], Enumerable.Repeat(-1, graph.Count).ToArray());
        Apply(empty, 0);
        _checkpoints[0] = empty;
    }

    private void Apply(ProcedureFrame frame, int step)
    {
        int end = step + 1 < ChangeStart.Length ? ChangeStart[step + 1] : Changes.Length;
        for (int i = ChangeStart[step]; i < end; i++)
        {
            var c = Changes[i];
            if (c.IsEdge) frame.Edge[c.Index] = c.State;
            else { frame.Vertex[c.Index] = c.State; if (c.Class != KeepClass) frame.Classes[c.Index] = c.Class; }
        }
    }

    /// <summary>Состояние после <paramref name="step"/> шагов (0 — начальное). Возвращает копию.</summary>
    public ProcedureFrame Frame(int step)
    {
        step = Math.Clamp(step, 0, StepCount);
        lock (_lock)
        {
            int baseStep = _checkpoints.Keys.Where(k => k <= step).Max();
            var work = _checkpoints[baseStep].Clone();
            for (int k = baseStep + 1; k <= step; k++)
            {
                Apply(work, k);
                if (k % _stride == 0 && !_checkpoints.ContainsKey(k)) _checkpoints[k] = new ProcedureFrame(k, [.. work.Vertex], [.. work.Edge], [.. work.Classes]);
            }
            return new ProcedureFrame(step, work.Vertex, work.Edge, work.Classes);
        }
    }

    private string L(int vertex) => (Graph.Ids.Length == 0 ? vertex : Graph.Ids[vertex]).ToString(CultureInfo.InvariantCulture);

    /// <summary>Описание шага; на последнем шаге добавляется итог.</summary>
    public string Describe(int step)
    {
        step = Math.Clamp(step, 0, StepCount);
        var i = Infos[step];
        string text = i.Note switch {
            Note.Start => Kind switch {
                GraphProcedureKind.Bfs or GraphProcedureKind.Dfs or GraphProcedureKind.Bridges => $"Начало. Источник — вершина {L(i.A)}.",
                GraphProcedureKind.Matching => "Начало. Вершины раскрашены по долям; рёбра паросочетания будут выделяться.",
                _ => "Начало." },
            Note.BfsVisit => $"Берём из очереди вершину {L(i.A)} (расстояние {i.C}); новых вершин в очереди: {i.B}.",
            Note.BfsFound => $"Цель {L(i.A)} достигнута: кратчайший путь из {i.B} рёбер выделен.",
            Note.BfsMissing => "Очередь пуста: цель недостижима из источника.",
            Note.Finish => "Все вершины обработаны.",
            Note.DfsEnter => $"Заходим в вершину {L(i.A)} (глубина {i.B}).",
            Note.DfsBack => $"Возвращаемся из вершины {L(i.A)}: все соседи пройдены.",
            Note.Component => $"Компонента {i.A + 1}: {i.B} {Plural(i.B, "вершина", "вершины", "вершин")}.",
            Note.Take => $"Связь {L(i.A)}–{L(i.B)} (вес {Fmt(i.X)}) соединяет разные деревья — берём.",
            Note.Skip => $"Связь {L(i.A)}–{L(i.B)} (вес {Fmt(i.X)}) замкнула бы цикл — пропускаем.",
            Note.DijkstraSettle => $"Закрываем вершину {L(i.A)}: кратчайшее расстояние {Fmt(i.X)}; улучшено соседей: {i.B}.",
            Note.DijkstraFound => $"Цель {L(i.A)} закрыта: кратчайший путь длиной {Fmt(i.X)} из {i.B} дуг выделен.",
            Note.Strong => $"Сильно связная компонента {i.A + 1}: {i.B} {Plural(i.B, "вершина", "вершины", "вершин")}.",
            Note.TopoTake => $"Вершина {L(i.A)} не ждёт никого — ставим на место {i.B + 1} и снимаем её исходящие дуги.",
            Note.TopoCycle => $"Осталось {i.A} {Plural(i.A, "вершина", "вершины", "вершин")}, у каждой есть входящая дуга из оставшихся: в графе есть цикл, порядка нет.",
            Note.FlowAugment => $"Увеличивающий путь из {i.A} дуг, пропускная способность {Fmt(i.X)}; поток теперь {Fmt(i.Y)}.",
            Note.FlowCut => $"Путей больше нет. Максимальный поток {Fmt(i.X)}; минимальный разрез — {i.A} {Plural(i.A, "связь", "связи", "связей")} общей пропускной способностью {Fmt(i.Y)}.",
            Note.FlowNeedTarget => "Для потока нужны две вершины: источник — выбранная, сток — вторая (поле «Исследование»), и они должны различаться.",
            Note.Color => $"Вершина {L(i.A)}: различных цветов у соседей {i.C}, берём цвет {i.B + 1}.",
            Note.Visit => $"Из вершины {L(i.A)} (доля {i.B + 1}) красим новых соседей в противоположную долю: {i.C}.",
            Note.Conflict => $"Связь {L(i.A)}–{L(i.B)} соединяет вершины одной доли: найден нечётный цикл из {i.C} рёбер.",
            Note.Try => i.B > 0 ? $"Из вершины {L(i.A)} найдена чередующаяся цепь из {i.B} рёбер: паросочетание стало больше." : $"Из вершины {L(i.A)} чередующейся цепи нет: вершина остаётся свободной.",
            Note.NotApplicable => "Паросочетание Куна определено для двудольных графов, а в этом графе есть нечётный цикл.",
            Note.BridgeEnter => $"Заходим в вершину {L(i.A)} (номер обхода {i.B}).",
            Note.BridgeLeave => $"Выходим из вершины {L(i.A)}" + (i.B == 1 ? ": связь с родителем — мост" : "") + (i.C == 1 ? (i.B == 1 ? ", вершина — точка сочленения" : ": вершина — точка сочленения") : "") + ".",
            Note.Truncated => "Вычисление прервано: превышен предел работы для такого большого графа.",
            _ => "" };
        return step == StepCount && FinalText.Length > 0 ? text + "\n" + FinalText : text;
    }

    internal static string Fmt(double x) => x.ToString("0.######", CultureInfo.GetCultureInfo("ru-RU"));

    internal static string Plural(int n, string one, string few, string many)
    {
        int tens = n % 100, units = n % 10;
        return tens is >= 11 and <= 14 ? many : units == 1 ? one : units is >= 2 and <= 4 ? few : many;
    }

    /// <summary>Сколько вершин сейчас ждёт, стоит текущей, закончено или входит в результат.</summary>
    public static (int Waiting, int Current, int Done, int Result) Counts(ProcedureFrame frame)
    {
        int w = 0, c = 0, d = 0, r = 0;
        foreach (byte s in frame.Vertex) { if (s == VertexWaiting) w++; else if (s == VertexCurrent) c++; else if (s == VertexDone) d++; else if (s == VertexResult) r++; }
        return (w, c, d, r);
    }
}

public static class GraphProcedures
{
    public static IReadOnlyList<GraphProcedureDefinition> All { get; } = [
        new(GraphProcedureKind.Bfs, "Поиск в ширину (BFS)", "Очередь: вершины берутся по числу дуг от источника; в ориентированном графе идём по направлению дуг. Если выбрана вторая вершина (цель), поиск останавливается на ней и выделяет путь с наименьшим числом дуг.", UsesTarget: true),
        new(GraphProcedureKind.Dfs, "Поиск в глубину (DFS)", "Стек: идём по первой непройденной дуге, пока можем, затем возвращаемся (в ориентированном графе — по направлению). Древесные связи выделены, остальные приглушены."),
        new(GraphProcedureKind.Components, "Компоненты связности", "По одной компоненте за шаг, начиная с источника; цвет — номер компоненты. Направление дуг не учитывается (слабая связность); сильную связность ищет отдельный алгоритм."),
        new(GraphProcedureKind.SpanningTree, "Остовное дерево (Краскал)", "Связи берутся по возрастанию веса; связь, замыкающая цикл, пропускается. Если в графе нет весов, вес связи — сумма степеней её концов. Направление не учитывается."),
        new(GraphProcedureKind.Coloring, "Раскраска (DSATUR)", "Жадная раскраска: каждый раз красится вершина с наибольшим числом различных цветов у соседей (при равенстве — с большей степенью) в наименьший свободный цвет."),
        new(GraphProcedureKind.Bipartite, "Проверка двудольности", "Поиск в ширину с чередованием долей. При конфликте выделяется найденный нечётный цикл."),
        new(GraphProcedureKind.Matching, "Паросочетание (Кун)", "Только для двудольных графов: для каждой вершины левой доли ищется чередующаяся цепь, увеличивающая паросочетание. Выбранные рёбра выделены."),
        new(GraphProcedureKind.Bridges, "Мосты и точки сочленения", "Обход в глубину с номерами входа и low-значениями. Мост — связь, без которой компонента распадается; точка сочленения — такая вершина. Направление не учитывается."),
        new(GraphProcedureKind.Dijkstra, "Кратчайший путь (Дейкстра)", "По весам связей: на каждом шаге закрывается ближайшая открытая вершина и улучшаются расстояния до её соседей по дугам. Без весов совпадает с поиском в ширину. Если выбрана вторая вершина (цель), поиск останавливается на ней.", UsesTarget: true),
        new(GraphProcedureKind.StronglyConnected, "Сильно связные компоненты (Тарьян)", "Компоненты, внутри которых из любой вершины можно дойти до любой по направлению дуг. Компоненты находятся от стоков к истокам; цвет — номер компоненты."),
        new(GraphProcedureKind.Topological, "Топологический порядок (Кан)", "Вершина без необработанных предшественников встаёт на следующее место и снимает свои исходящие дуги; цвет — место в порядке. При цикле останутся вершины, которые нельзя упорядочить."),
        new(GraphProcedureKind.MaxFlow, "Максимальный поток (Эдмондс—Карп)", "Источник — выбранная вершина, сток — вторая. Вес связи — пропускная способность. Каждый шаг находит кратчайший увеличивающий путь; в конце показан минимальный разрез. Поток по связи: яркая — идёт поток, самая яркая — насыщена.", UsesTarget: true)];

    public static GraphProcedureDefinition Definition(GraphProcedureKind kind) => All.First(d => d.Kind == kind);

    private const long Budget = 40_000_000;
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<KnownGraph, Dictionary<(GraphProcedureKind, int, int), GraphProcedureRun>> Cache = new();

    public static int SourceOf(ForceGraphSettings s) => Math.Max(0, s.Selected);

    public static GraphProcedureRun Get(ForceGraphSettings s, KnownGraph graph, CancellationToken token = default)
    {
        if (s.Procedure == GraphProcedureKind.None) throw new InvalidOperationException("Алгоритм не выбран.");
        int source = SourceOf(s), target = Definition(s.Procedure).UsesTarget ? s.PathTarget : -1;
        var runs = Cache.GetOrCreateValue(graph);
        lock (runs)
        {
            if (runs.TryGetValue((s.Procedure, source, target), out var ready)) return ready;
            var run = Run(graph, s.Procedure, source, target, token);
            if (runs.Count >= 8) runs.Clear();
            return runs[(s.Procedure, source, target)] = run;
        }
    }

    public static ProcedureView? View(ForceGraphSettings s, KnownGraph graph, CancellationToken token = default)
    {
        if (s.Procedure == GraphProcedureKind.None) return null;
        var run = Get(s, graph, token);
        var frame = run.Frame(s.ProcedureStep);
        var channel = new float[graph.Count]; var vertexEmphasis = new float[graph.Count];
        for (int i = 0; i < channel.Length; i++)
        {
            byte state = frame.Vertex[i];
            if (run.UsesClasses && frame.Classes[i] >= 0) channel[i] = .05f + .9f * frame.Classes[i] / Math.Max(1, run.ClassCount - 1);
            else channel[i] = state switch { GraphProcedureRun.VertexWaiting => .3f, GraphProcedureRun.VertexCurrent => 1f, GraphProcedureRun.VertexDone => .55f, GraphProcedureRun.VertexResult => .8f, _ => 0f };
            vertexEmphasis[i] = state switch {
                GraphProcedureRun.VertexWaiting => 1.2f, GraphProcedureRun.VertexCurrent => 1.8f, GraphProcedureRun.VertexDone => 1f, GraphProcedureRun.VertexResult => 1.6f,
                _ => run.UsesClasses && frame.Classes[i] >= 0 ? .6f : .16f };
        }
        var edgeEmphasis = new float[graph.Edges.Length];
        for (int i = 0; i < edgeEmphasis.Length; i++)
            edgeEmphasis[i] = frame.Edge[i] switch { GraphProcedureRun.EdgeLooked => .6f, GraphProcedureRun.EdgeUsed => 1.6f, GraphProcedureRun.EdgeRejected => .35f, GraphProcedureRun.EdgeSpecial => 2f, _ => .16f };
        return new(channel, vertexEmphasis, edgeEmphasis);
    }

    // ------------------------------------------------------------------ recording

    private sealed class Recorder
    {
        private readonly List<GraphProcedureRun.Info> _infos = []; private readonly List<int> _starts = [];
        private readonly List<GraphProcedureRun.Change> _changes = [];
        public readonly KnownGraph G; public readonly int Source, Target; private readonly Dictionary<long, int> _edges = [];
        public readonly CancellationToken Token; public long Work; public bool Truncated;
        public bool UsesClasses; public int ClassCount; public string Final = "";
        public Recorder(KnownGraph graph, int source, int target, CancellationToken token)
        {
            G = graph; Source = source; Target = target; Token = token;
            for (int i = 0; i < graph.Edges.Length; i++) _edges[Key(graph.Edges[i].A, graph.Edges[i].B)] = i;
        }
        private long Key(int a, int b) => a < b ? (long)a * G.Count + b : (long)b * G.Count + a;
        public int Edge(int a, int b) => _edges[Key(a, b)];
        public int Steps => _infos.Count - 1;
        public void Begin(GraphProcedureRun.Note note, int a = 0, int b = 0, int c = 0, double x = 0, double y = 0)
        { _infos.Add(new(note, a, b, c, x, y)); _starts.Add(_changes.Count); }
        public void SetB(int b) { var i = _infos[^1]; _infos[^1] = i with { B = b }; }
        public void SetC(int c) { var i = _infos[^1]; _infos[^1] = i with { C = c }; }
        public void V(int vertex, byte state, int cls = GraphProcedureRun.KeepClass) => _changes.Add(new(vertex, false, state, cls));
        public void E(int edge, byte state) => _changes.Add(new(edge, true, state, 0));
        public bool Spend(long units)
        {
            Work += units;
            if ((Work & 0xFFFF) < units) Token.ThrowIfCancellationRequested();
            if (Work > Budget) Truncated = true;
            return Truncated;
        }
        public GraphProcedureRun Build(GraphProcedureKind kind) => new(G, kind, Source, Target, [.. _infos], [.. _starts], [.. _changes])
        { UsesClasses = UsesClasses, ClassCount = ClassCount, FinalText = Final, Truncated = Truncated };
    }

    private static GraphProcedureRun Run(KnownGraph graph, GraphProcedureKind kind, int source, int target, CancellationToken token)
    {
        if (source >= graph.Count) source = 0;
        var r = new Recorder(graph, source, target, token);
        switch (kind)
        {
            case GraphProcedureKind.Bfs: Bfs(r); break;
            case GraphProcedureKind.Dfs: Dfs(r); break;
            case GraphProcedureKind.Components: Components(r); break;
            case GraphProcedureKind.SpanningTree: SpanningTree(r); break;
            case GraphProcedureKind.Coloring: Coloring(r); break;
            case GraphProcedureKind.Bipartite: Bipartite(r); break;
            case GraphProcedureKind.Matching: Matching(r); break;
            case GraphProcedureKind.Bridges: Bridges(r); break;
            case GraphProcedureKind.Dijkstra: Dijkstra(r); break;
            case GraphProcedureKind.StronglyConnected: Strong(r); break;
            case GraphProcedureKind.Topological: Topological(r); break;
            case GraphProcedureKind.MaxFlow: Flow(r); break;
            default: throw new ArgumentOutOfRangeException(nameof(kind));
        }
        return r.Build(kind);
    }

    private static string Count(int n, string one, string few, string many) => $"{n.ToString("N0", CultureInfo.GetCultureInfo("ru-RU"))} {GraphProcedureRun.Plural(n, one, few, many)}";

    /// <summary>Порядок корней при обходе всех компонент: сначала источник, затем остальные по номеру.</summary>
    private static IEnumerable<int> Roots(Recorder r)
    {
        yield return r.Source;
        for (int i = 0; i < r.G.Count; i++) if (i != r.Source) yield return i;
    }

    // ------------------------------------------------------------------ algorithms

    private static void Bfs(Recorder r)
    {
        var g = r.G; int n = g.Count, s = r.Source, target = r.Target;
        var dist = new int[n]; Array.Fill(dist, -1); var parent = new int[n]; var seen = new bool[g.Edges.Length];
        var queue = new Queue<int>(); dist[s] = 0; parent[s] = -1; queue.Enqueue(s);
        r.Begin(GraphProcedureRun.Note.Start, s); r.V(s, GraphProcedureRun.VertexWaiting);
        int prev = -1, reached = 1, depth = 0, found = target == s ? s : -1;
        while (found < 0 && queue.TryDequeue(out int u))
        {
            r.Begin(GraphProcedureRun.Note.BfsVisit, u, 0, dist[u]);
            if (prev >= 0) r.V(prev, GraphProcedureRun.VertexDone);
            r.V(u, GraphProcedureRun.VertexCurrent); prev = u; int added = 0;
            for (int k = 0; k < g.Arcs.To[u].Length; k++)
            {
                int w = g.Arcs.To[u][k], e = g.Arcs.Edge[u][k];
                if (dist[w] < 0)
                {
                    dist[w] = dist[u] + 1; parent[w] = u; queue.Enqueue(w); seen[e] = true; reached++; added++; depth = Math.Max(depth, dist[w]);
                    r.V(w, GraphProcedureRun.VertexWaiting); r.E(e, GraphProcedureRun.EdgeUsed);
                    if (w == target) found = w;
                }
                else if (!seen[e]) { seen[e] = true; r.E(e, GraphProcedureRun.EdgeLooked); }
            }
            r.SetB(added); r.Spend(g.Arcs.To[u].Length + 1);
        }
        if (found >= 0)
        {
            r.Begin(GraphProcedureRun.Note.BfsFound, found, dist[found]);
            if (prev >= 0) r.V(prev, GraphProcedureRun.VertexDone);
            for (int v = found; v >= 0; v = parent[v]) { r.V(v, GraphProcedureRun.VertexResult); if (parent[v] >= 0) r.E(r.Edge(v, parent[v]), GraphProcedureRun.EdgeSpecial); }
            r.Final = $"Кратчайший путь: {dist[found]} {GraphProcedureRun.Plural(dist[found], "ребро", "ребра", "рёбер")}; в очередь попало {reached} из {n} вершин.";
        }
        else
        {
            r.Begin(target >= 0 ? GraphProcedureRun.Note.BfsMissing : GraphProcedureRun.Note.Finish);
            if (prev >= 0) r.V(prev, GraphProcedureRun.VertexDone);
            r.Final = target >= 0 ? $"Достигнуто {reached} из {n} вершин; цель в другой компоненте." : $"Достигнуто {reached} из {n} вершин, глубина {depth}.";
        }
    }

    private static void Dfs(Recorder r)
    {
        var g = r.G; int n = g.Count; var entered = new bool[n]; var seen = new bool[g.Edges.Length]; var next = new int[n];
        var stack = new Stack<int>(); var pending = new List<int>(); int tree = 0, back = 0, depth = 0, entries = 0;
        r.Begin(GraphProcedureRun.Note.Start, r.Source);
        r.Begin(GraphProcedureRun.Note.DfsEnter, r.Source, 0); r.V(r.Source, GraphProcedureRun.VertexCurrent); entered[r.Source] = true; stack.Push(r.Source); entries = 1;
        while (stack.Count > 0 && !r.Spend(1))
        {
            int v = stack.Peek(); bool advanced = false; pending.Clear();
            while (next[v] < g.Arcs.To[v].Length)
            {
                int w = g.Arcs.To[v][next[v]], e = g.Arcs.Edge[v][next[v]]; next[v]++; r.Spend(1);
                if (!entered[w])
                {
                    entered[w] = true; seen[e] = true; tree++; entries++;
                    r.Begin(GraphProcedureRun.Note.DfsEnter, w, stack.Count);
                    foreach (int p in pending) r.E(p, GraphProcedureRun.EdgeRejected);
                    r.E(e, GraphProcedureRun.EdgeUsed); r.V(v, GraphProcedureRun.VertexWaiting); r.V(w, GraphProcedureRun.VertexCurrent);
                    stack.Push(w); depth = Math.Max(depth, stack.Count - 1); advanced = true; break;
                }
                if (!seen[e]) { seen[e] = true; pending.Add(e); back++; }
            }
            if (advanced) continue;
            r.Begin(GraphProcedureRun.Note.DfsBack, v);
            foreach (int p in pending) r.E(p, GraphProcedureRun.EdgeRejected);
            r.V(v, GraphProcedureRun.VertexDone); stack.Pop();
            if (stack.Count > 0) r.V(stack.Peek(), GraphProcedureRun.VertexCurrent);
        }
        if (r.Truncated) r.Begin(GraphProcedureRun.Note.Truncated);
        r.Final = $"Обход достиг {entries} из {n} вершин; древесных рёбер {tree}, остальных рёбер внутри компоненты {back}, наибольшая глубина {depth}.";
    }

    private static void Components(Recorder r)
    {
        var g = r.G; int n = g.Count; var mark = new int[n]; Array.Fill(mark, -1); int count = 0; var queue = new Queue<int>(); var members = new List<int>();
        r.Begin(GraphProcedureRun.Note.Start);
        foreach (int root in Roots(r))
        {
            if (mark[root] >= 0) continue;
            members.Clear(); mark[root] = count; queue.Enqueue(root);
            while (queue.TryDequeue(out int u)) { members.Add(u); foreach (int w in g.Neighbors[u]) if (mark[w] < 0) { mark[w] = count; queue.Enqueue(w); } }
            r.Begin(GraphProcedureRun.Note.Component, count, members.Count);
            foreach (int u in members)
            {
                r.V(u, GraphProcedureRun.VertexDone, count);
                foreach (int w in g.Neighbors[u]) if (u < w) r.E(r.Edge(u, w), GraphProcedureRun.EdgeUsed);
            }
            count++; r.Spend(members.Count + 1);
        }
        r.UsesClasses = true; r.ClassCount = count;
        int isolated = Enumerable.Range(0, n).Count(i => g.Neighbors[i].Length == 0);
        r.Final = $"Найдено {Count(count, "компонента", "компоненты", "компонент")}, из них изолированных вершин: {isolated}.";
    }

    private static void SpanningTree(Recorder r)
    {
        var g = r.G; int n = g.Count; var parent = Enumerable.Range(0, n).ToArray();
        int Find(int x) { while (parent[x] != x) { parent[x] = parent[parent[x]]; x = parent[x]; } return x; }
        // Без весов в графе вес связи — сумма степеней её концов; со весами — вес связи (у встречных дуг меньший).
        double Weight(int index) => g.Weighted ? g.Weight(index) : g.Neighbors[g.Edges[index].A].Length + g.Neighbors[g.Edges[index].B].Length;
        // Число компонент: лес закончен, когда взято n − компонент рёбер.
        var probe = Enumerable.Range(0, n).ToArray(); int pc = n;
        int ProbeFind(int x) { while (probe[x] != x) { probe[x] = probe[probe[x]]; x = probe[x]; } return x; }
        foreach (var e in g.Edges) { int a = ProbeFind(e.A), b = ProbeFind(e.B); if (a != b) { probe[a] = b; pc--; } }
        int goal = n - pc;
        var order = Enumerable.Range(0, g.Edges.Length).OrderBy(Weight).ThenBy(i => i).ToArray();
        r.Begin(GraphProcedureRun.Note.Start);
        int taken = 0, skipped = 0; double total = 0;
        foreach (int index in order)
        {
            if (taken == goal) break;
            var e = g.Edges[index]; double w = Weight(index); int a = Find(e.A), b = Find(e.B); r.Spend(1);
            if (a != b)
            {
                parent[a] = b; taken++; total += w;
                r.Begin(GraphProcedureRun.Note.Take, e.A, e.B, 0, w); r.E(index, GraphProcedureRun.EdgeUsed);
                r.V(e.A, GraphProcedureRun.VertexDone); r.V(e.B, GraphProcedureRun.VertexDone);
            }
            else { skipped++; r.Begin(GraphProcedureRun.Note.Skip, e.A, e.B, 0, w); r.E(index, GraphProcedureRun.EdgeRejected); }
        }
        r.Final = $"Взято {Count(taken, "ребро", "ребра", "рёбер")} из {g.Edges.Length}, суммарный вес {GraphProcedureRun.Fmt(total)}" + (pc > 1 ? $"; граф несвязен, получился лес из {pc} деревьев." : "; остов собран.") +
            (skipped > 0 ? $" Пропущено при проверке: {skipped}." : "");
    }

    private static void Coloring(Recorder r)
    {
        var g = r.G; int n = g.Count; var color = new int[n]; Array.Fill(color, -1);
        var around = new HashSet<int>[n]; for (int i = 0; i < n; i++) around[i] = [];
        // Ключ (−насыщение, −степень, номер): первым идёт вершина с наибольшим насыщением.
        var queue = new SortedSet<(int, int, int)>(Enumerable.Range(0, n).Select(i => (0, -g.Neighbors[i].Length, i)));
        r.Begin(GraphProcedureRun.Note.Start); int prev = -1, colors = 0;
        while (queue.Count > 0)
        {
            var (_, _, v) = queue.Min; queue.Remove(queue.Min); int saturation = around[v].Count;
            int c = 0; while (around[v].Contains(c)) c++;
            color[v] = c; colors = Math.Max(colors, c + 1);
            r.Begin(GraphProcedureRun.Note.Color, v, c, saturation);
            if (prev >= 0) r.V(prev, GraphProcedureRun.VertexDone);
            r.V(v, GraphProcedureRun.VertexCurrent, c); prev = v;
            foreach (int w in g.Neighbors[v])
                if (color[w] < 0 && around[w].Add(c))
                { queue.Remove((-(around[w].Count - 1), -g.Neighbors[w].Length, w)); queue.Add((-around[w].Count, -g.Neighbors[w].Length, w)); }
            r.Spend(g.Neighbors[v].Length + 1);
        }
        r.Begin(GraphProcedureRun.Note.Finish); if (prev >= 0) r.V(prev, GraphProcedureRun.VertexDone);
        r.UsesClasses = true; r.ClassCount = colors;
        int delta = n == 0 ? 0 : g.Neighbors.Max(x => x.Length);
        r.Final = $"Использовано цветов: {colors}. Для любого графа достаточно Δ + 1 = {delta + 1}.";
    }

    /// <summary>Чередование долей по ширине; возвращает конфликтующую связь или null и заполняет доли, родителей и глубины.</summary>
    private static (int A, int B)? TwoColor(KnownGraph g, int[] side, int[] parent, int[] depth, IEnumerable<int> roots, Action<int, int>? visit)
    {
        Array.Fill(side, -1); var queue = new Queue<int>();
        foreach (int root in roots)
        {
            if (side[root] >= 0) continue;
            side[root] = 0; parent[root] = -1; depth[root] = 0; queue.Enqueue(root);
            while (queue.TryDequeue(out int u))
            {
                int added = 0;
                foreach (int w in g.Neighbors[u])
                {
                    if (side[w] < 0) { side[w] = 1 - side[u]; parent[w] = u; depth[w] = depth[u] + 1; queue.Enqueue(w); added++; }
                    else if (side[w] == side[u]) { visit?.Invoke(u, added); return (u, w); }
                }
                visit?.Invoke(u, added);
            }
        }
        return null;
    }

    private static void Bipartite(Recorder r)
    {
        var g = r.G; int n = g.Count; var side = new int[n]; var parent = new int[n]; var depth = new int[n]; var seen = new bool[g.Edges.Length];
        r.Begin(GraphProcedureRun.Note.Start); int prev = -1; r.UsesClasses = true; r.ClassCount = 2;
        var queue = new Queue<int>(); Array.Fill(side, -1); (int, int)? conflict = null;
        foreach (int root in Roots(r))
        {
            if (side[root] >= 0) continue;
            side[root] = 0; parent[root] = -1; depth[root] = 0; queue.Enqueue(root); r.Spend(1);
            while (queue.TryDequeue(out int u) && conflict is null)
            {
                int added = 0; var fresh = new List<int>(); var looked = new List<int>(); (int, int)? bad = null;
                foreach (int w in g.Neighbors[u])
                {
                    int e = r.Edge(u, w);
                    if (side[w] < 0) { side[w] = 1 - side[u]; parent[w] = u; depth[w] = depth[u] + 1; queue.Enqueue(w); added++; fresh.Add(w); seen[e] = true; }
                    else if (side[w] == side[u]) { bad = (u, w); break; }
                    else if (!seen[e]) { seen[e] = true; looked.Add(e); }
                }
                r.Begin(GraphProcedureRun.Note.Visit, u, side[u], added);
                if (prev >= 0) r.V(prev, GraphProcedureRun.VertexDone);
                r.V(u, GraphProcedureRun.VertexCurrent, side[u]); prev = u;
                foreach (int w in fresh) { r.V(w, GraphProcedureRun.VertexWaiting, side[w]); r.E(r.Edge(u, w), GraphProcedureRun.EdgeUsed); }
                foreach (int e in looked) r.E(e, GraphProcedureRun.EdgeLooked);
                r.Spend(g.Neighbors[u].Length + 1);
                if (bad is { } pair) conflict = pair;
            }
            if (conflict is not null) break;
        }
        if (conflict is { } c)
        {
            // Нечётный цикл: пути от обеих вершин к общему предку плюс сама связь.
            int a = c.Item1, b = c.Item2; var cycle = new List<int>(); var left = new List<int>(); var right = new List<int>();
            int x = a, y = b;
            while (depth[x] > depth[y]) { left.Add(x); x = parent[x]; }
            while (depth[y] > depth[x]) { right.Add(y); y = parent[y]; }
            while (x != y) { left.Add(x); right.Add(y); x = parent[x]; y = parent[y]; }
            cycle.AddRange(left); cycle.Add(x); right.Reverse(); cycle.AddRange(right);
            r.Begin(GraphProcedureRun.Note.Conflict, a, b, cycle.Count);
            if (prev >= 0) r.V(prev, GraphProcedureRun.VertexDone);
            foreach (int v in cycle) r.V(v, GraphProcedureRun.VertexResult);
            for (int i = 0; i < cycle.Count; i++) r.E(r.Edge(cycle[i], cycle[(i + 1) % cycle.Count]), GraphProcedureRun.EdgeSpecial);
            r.Final = $"Граф не двудольный: нечётный цикл из {cycle.Count} рёбер.";
        }
        else
        {
            r.Begin(GraphProcedureRun.Note.Finish); if (prev >= 0) r.V(prev, GraphProcedureRun.VertexDone);
            int first = side.Count(v => v == 0);
            r.Final = $"Граф двудольный: доли из {first} и {n - first} вершин.";
        }
    }

    private static void Matching(Recorder r)
    {
        var g = r.G; int n = g.Count; var side = new int[n]; var parent = new int[n]; var depth = new int[n];
        var conflict = TwoColor(g, side, parent, depth, Roots(r), null);
        r.Begin(GraphProcedureRun.Note.Start); r.UsesClasses = true; r.ClassCount = 2;
        if (conflict is not null)
        {
            r.Begin(GraphProcedureRun.Note.NotApplicable);
            r.Final = "Паросочетание не построено: граф не двудольный.";
            return;
        }
        for (int i = 0; i < n; i++) if (g.Neighbors[i].Length > 0) r.V(i, GraphProcedureRun.VertexIdle, side[i]);
        var mate = new int[n]; Array.Fill(mate, -1); var stamp = new int[n]; var via = new int[n]; var next = new int[n]; int round = 0, size = 0, prev = -1;
        var path = new Stack<int>();
        foreach (int u in Enumerable.Range(0, n).Where(i => side[i] == 0 && g.Neighbors[i].Length > 0))
        {
            if (r.Truncated) break;
            round++; path.Clear(); path.Push(u); next[u] = 0; int length = 0; var changes = new List<(int Edge, byte State)>(); var matched = new List<int>();
            while (path.Count > 0 && length == 0 && !r.Spend(1))
            {
                int x = path.Peek();
                if (next[x] < g.Neighbors[x].Length)
                {
                    int y = g.Neighbors[x][next[x]++];
                    if (stamp[y] == round) continue;
                    stamp[y] = round; via[y] = x;
                    if (mate[y] < 0)
                    {
                        int cur = y;
                        while (true)
                        {
                            int left = via[cur], old = mate[left];
                            if (old >= 0) changes.Add((r.Edge(left, old), GraphProcedureRun.EdgeIdle));
                            mate[left] = cur; mate[cur] = left; changes.Add((r.Edge(left, cur), GraphProcedureRun.EdgeUsed)); matched.Add(left); matched.Add(cur); length += 2;
                            if (old < 0) break;
                            cur = old;
                        }
                        length--; size++;
                    }
                    else { path.Push(mate[y]); next[mate[y]] = 0; }
                }
                else path.Pop();
            }
            r.Begin(GraphProcedureRun.Note.Try, u, length);
            if (prev >= 0) r.V(prev, mate[prev] >= 0 ? GraphProcedureRun.VertexResult : GraphProcedureRun.VertexDone);
            foreach (var (edge, state) in changes) r.E(edge, state);
            foreach (int v in matched) r.V(v, GraphProcedureRun.VertexResult);
            r.V(u, GraphProcedureRun.VertexCurrent); prev = u;
        }
        if (r.Truncated) r.Begin(GraphProcedureRun.Note.Truncated);
        else r.Begin(GraphProcedureRun.Note.Finish);
        if (prev >= 0) r.V(prev, mate[prev] >= 0 ? GraphProcedureRun.VertexResult : GraphProcedureRun.VertexDone);
        r.Final = $"Паросочетание из {size} {GraphProcedureRun.Plural(size, "ребра", "рёбер", "рёбер")}" + (2 * size == n ? ": совершенное." : $": не покрыто вершин — {n - 2 * size}.") +
            (r.Truncated ? " Результат неполный." : "");
    }

    private static void Bridges(Recorder r)
    {
        var g = r.G; int n = g.Count; var disc = new int[n]; var low = new int[n]; var parent = new int[n]; var next = new int[n]; var articulation = new bool[n];
        var seen = new bool[g.Edges.Length]; int clock = 0, bridges = 0, points = 0, components = 0; var stack = new Stack<int>(); var pending = new List<int>();
        r.Begin(GraphProcedureRun.Note.Start);
        foreach (int root in Roots(r))
        {
            if (disc[root] != 0) continue;
            components++; int rootChildren = 0; disc[root] = low[root] = ++clock; parent[root] = -1; stack.Push(root);
            r.Begin(GraphProcedureRun.Note.BridgeEnter, root, disc[root]); r.V(root, GraphProcedureRun.VertexCurrent);
            while (stack.Count > 0 && !r.Spend(1))
            {
                int v = stack.Peek(); bool advanced = false; pending.Clear();
                while (next[v] < g.Neighbors[v].Length)
                {
                    int w = g.Neighbors[v][next[v]++]; int e = r.Edge(v, w); r.Spend(1);
                    if (disc[w] == 0)
                    {
                        parent[w] = v; disc[w] = low[w] = ++clock; seen[e] = true; if (v == root) rootChildren++;
                        r.Begin(GraphProcedureRun.Note.BridgeEnter, w, disc[w]);
                        foreach (int p in pending) r.E(p, GraphProcedureRun.EdgeRejected);
                        r.E(e, GraphProcedureRun.EdgeUsed); r.V(v, GraphProcedureRun.VertexWaiting); r.V(w, GraphProcedureRun.VertexCurrent);
                        stack.Push(w); advanced = true; break;
                    }
                    if (w == parent[v]) continue;
                    low[v] = Math.Min(low[v], disc[w]);
                    if (!seen[e]) { seen[e] = true; pending.Add(e); }
                }
                if (advanced) continue;
                stack.Pop(); int p0 = parent[v]; bool isBridge = false;
                if (p0 >= 0)
                {
                    low[p0] = Math.Min(low[p0], low[v]);
                    if (low[v] > disc[p0]) { isBridge = true; bridges++; }
                    if (p0 != root && low[v] >= disc[p0]) articulation[p0] = true;
                }
                else if (rootChildren >= 2) articulation[v] = true;
                if (articulation[v]) points++;
                r.Begin(GraphProcedureRun.Note.BridgeLeave, v, isBridge ? 1 : 0, articulation[v] ? 1 : 0);
                foreach (int p in pending) r.E(p, GraphProcedureRun.EdgeRejected);
                if (isBridge) r.E(r.Edge(p0, v), GraphProcedureRun.EdgeSpecial);
                r.V(v, articulation[v] ? GraphProcedureRun.VertexResult : GraphProcedureRun.VertexDone);
                if (stack.Count > 0) r.V(stack.Peek(), GraphProcedureRun.VertexCurrent);
            }
            if (r.Truncated) break;
        }
        if (r.Truncated) r.Begin(GraphProcedureRun.Note.Truncated);
        r.Final = $"Мостов: {bridges}, точек сочленения: {points}, компонент связности: {components}.";
    }

    private static void Dijkstra(Recorder r)
    {
        var g = r.G; int n = g.Count, s = r.Source, target = r.Target; var arcs = g.Arcs;
        var dist = Enumerable.Repeat(double.PositiveInfinity, n).ToArray(); var parent = new int[n]; var parentEdge = new int[n];
        Array.Fill(parent, -1); Array.Fill(parentEdge, -1);
        var settled = new bool[n]; var seen = new bool[g.Edges.Length]; var queue = new PriorityQueue<int, (double, int)>();
        dist[s] = 0; queue.Enqueue(s, (0, s));
        r.Begin(GraphProcedureRun.Note.Start, s); r.V(s, GraphProcedureRun.VertexWaiting);
        int prev = -1, reached = 1, found = -1;
        while (queue.TryDequeue(out int u, out var key))
        {
            if (settled[u] || key.Item1 > dist[u]) continue;
            settled[u] = true; int improved = 0;
            r.Begin(GraphProcedureRun.Note.DijkstraSettle, u, 0, 0, dist[u]);
            if (prev >= 0) r.V(prev, GraphProcedureRun.VertexDone);
            r.V(u, GraphProcedureRun.VertexCurrent); prev = u;
            if (u == target) { found = u; break; }
            for (int k = 0; k < arcs.To[u].Length; k++)
            {
                int w = arcs.To[u][k], e = arcs.Edge[u][k]; double candidate = dist[u] + arcs.Weight[u][k];
                if (settled[w]) { if (!seen[e]) { seen[e] = true; r.E(e, GraphProcedureRun.EdgeLooked); } continue; }
                if (candidate < dist[w])
                {
                    if (parentEdge[w] >= 0 && parentEdge[w] != e) r.E(parentEdge[w], GraphProcedureRun.EdgeLooked);
                    if (double.IsPositiveInfinity(dist[w])) reached++;
                    dist[w] = candidate; parent[w] = u; parentEdge[w] = e; seen[e] = true; improved++;
                    queue.Enqueue(w, (candidate, w)); r.V(w, GraphProcedureRun.VertexWaiting); r.E(e, GraphProcedureRun.EdgeUsed);
                }
                else if (!seen[e]) { seen[e] = true; r.E(e, GraphProcedureRun.EdgeLooked); }
            }
            r.SetB(improved); r.Spend(arcs.To[u].Length + 1);
            if (r.Truncated) break;
        }
        if (found >= 0)
        {
            int length = 0; for (int v = found; parent[v] >= 0; v = parent[v]) length++;
            r.Begin(GraphProcedureRun.Note.DijkstraFound, found, length, 0, dist[found]);
            if (prev >= 0 && prev != found) r.V(prev, GraphProcedureRun.VertexDone);
            for (int v = found; v >= 0; v = parent[v]) { r.V(v, GraphProcedureRun.VertexResult); if (parentEdge[v] >= 0) r.E(parentEdge[v], GraphProcedureRun.EdgeSpecial); }
            r.Final = $"Длина кратчайшего пути {GraphProcedureRun.Fmt(dist[found])}, дуг в нём {length}; вершин получили расстояние: {reached} из {n}.";
        }
        else
        {
            r.Begin(r.Truncated ? GraphProcedureRun.Note.Truncated : target >= 0 ? GraphProcedureRun.Note.BfsMissing : GraphProcedureRun.Note.Finish);
            if (prev >= 0) r.V(prev, GraphProcedureRun.VertexDone);
            double farthest = dist.Where(double.IsFinite).DefaultIfEmpty(0).Max();
            r.Final = target >= 0 ? $"Цель недостижима по направлению дуг; достигнуто {reached} из {n} вершин." : $"Расстояния получили {reached} из {n} вершин, наибольшее {GraphProcedureRun.Fmt(farthest)}.";
        }
    }

    private static void Strong(Recorder r)
    {
        var g = r.G; int n = g.Count; var arcs = g.Arcs; var index = new int[n]; var low = new int[n]; var next = new int[n]; var component = new int[n];
        Array.Fill(index, -1); Array.Fill(component, -1); var onStack = new bool[n]; var stack = new Stack<int>(); var call = new Stack<int>();
        int counter = 0, components = 0, nontrivial = 0, largest = 0; var members = new List<int>();
        r.Begin(GraphProcedureRun.Note.Start);
        foreach (int root in Roots(r))
        {
            if (index[root] >= 0) continue;
            index[root] = low[root] = counter++; stack.Push(root); onStack[root] = true; call.Push(root);
            while (call.Count > 0 && !r.Spend(1))
            {
                int v = call.Peek();
                if (next[v] < arcs.To[v].Length)
                {
                    int w = arcs.To[v][next[v]++];
                    if (index[w] < 0) { index[w] = low[w] = counter++; stack.Push(w); onStack[w] = true; call.Push(w); }
                    else if (onStack[w]) low[v] = Math.Min(low[v], index[w]);
                    continue;
                }
                call.Pop();
                if (low[v] == index[v])
                {
                    members.Clear();
                    while (true) { int m = stack.Pop(); onStack[m] = false; component[m] = components; members.Add(m); if (m == v) break; }
                    r.Begin(GraphProcedureRun.Note.Strong, components, members.Count);
                    foreach (int m in members)
                    {
                        r.V(m, GraphProcedureRun.VertexDone, components);
                        for (int k = 0; k < arcs.To[m].Length; k++) if (component[arcs.To[m][k]] == components) r.E(arcs.Edge[m][k], GraphProcedureRun.EdgeUsed);
                    }
                    if (members.Count > 1) nontrivial++;
                    largest = Math.Max(largest, members.Count); components++;
                }
                if (call.Count > 0) low[call.Peek()] = Math.Min(low[call.Peek()], low[v]);
            }
            if (r.Truncated) break;
        }
        if (r.Truncated) r.Begin(GraphProcedureRun.Note.Truncated);
        r.UsesClasses = true; r.ClassCount = components;
        r.Final = $"Найдено {Count(components, "сильно связная компонента", "сильно связные компоненты", "сильно связных компонент")}; из них больше одной вершины: {nontrivial}, наибольшая из {largest}." +
            (components == n ? " Все компоненты одиночные: циклов нет." : "");
    }

    private static void Topological(Recorder r)
    {
        var g = r.G; int n = g.Count; var arcs = g.Arcs; var indegree = new int[n];
        for (int u = 0; u < n; u++) foreach (int w in arcs.To[u]) indegree[w]++;
        var ready = new PriorityQueue<int, int>(); var taken = new bool[n];
        r.Begin(GraphProcedureRun.Note.Start); r.UsesClasses = true; r.ClassCount = Math.Max(1, n);
        for (int i = 0; i < n; i++) if (indegree[i] == 0) { ready.Enqueue(i, i); r.V(i, GraphProcedureRun.VertexWaiting); }
        int position = 0, prev = -1;
        while (ready.TryDequeue(out int v, out _))
        {
            taken[v] = true;
            r.Begin(GraphProcedureRun.Note.TopoTake, v, position);
            if (prev >= 0) r.V(prev, GraphProcedureRun.VertexDone);
            r.V(v, GraphProcedureRun.VertexCurrent, position); prev = v; position++;
            for (int k = 0; k < arcs.To[v].Length; k++)
            {
                int w = arcs.To[v][k]; r.E(arcs.Edge[v][k], GraphProcedureRun.EdgeUsed);
                if (--indegree[w] == 0) { ready.Enqueue(w, w); r.V(w, GraphProcedureRun.VertexWaiting); }
            }
            r.Spend(arcs.To[v].Length + 1);
        }
        if (position < n)
        {
            r.Begin(GraphProcedureRun.Note.TopoCycle, n - position);
            if (prev >= 0) r.V(prev, GraphProcedureRun.VertexDone);
            for (int i = 0; i < n; i++) if (!taken[i]) r.V(i, GraphProcedureRun.VertexResult);
            r.Final = $"Упорядочено {position} из {n} вершин; остальные лежат на циклах или после них." + (g.Directed ? "" : " Граф неориентированный: каждая связь — цикл из двух дуг.");
        }
        else
        {
            r.Begin(GraphProcedureRun.Note.Finish); if (prev >= 0) r.V(prev, GraphProcedureRun.VertexDone);
            r.Final = $"Порядок построен для всех {n} вершин: все дуги идут от меньшего места к большему.";
        }
    }

    private static void Flow(Recorder r)
    {
        var g = r.G; int n = g.Count, source = r.Source, sink = r.Target; var arcs = g.Arcs;
        r.Begin(GraphProcedureRun.Note.Start);
        if (sink < 0 || sink == source || sink >= n)
        {
            r.Begin(GraphProcedureRun.Note.FlowNeedTarget);
            r.Final = "Поток не посчитан: не выбран сток."; return;
        }
        // Остаточная сеть: прямая дуга 2i и обратная 2i+1.
        var head = new List<int>(); var capacity = new List<double>(); var edgeOf = new List<int>(); var outgoing = Enumerable.Range(0, n).Select(_ => new List<int>()).ToArray();
        var edgeArcs = Enumerable.Range(0, g.Edges.Length).Select(_ => new List<int>()).ToArray();
        for (int u = 0; u < n; u++)
            for (int k = 0; k < arcs.To[u].Length; k++)
            {
                int w = arcs.To[u][k], id = head.Count;
                head.Add(w); capacity.Add(arcs.Weight[u][k]); edgeOf.Add(arcs.Edge[u][k]); outgoing[u].Add(id); edgeArcs[arcs.Edge[u][k]].Add(id);
                head.Add(u); capacity.Add(0); edgeOf.Add(arcs.Edge[u][k]); outgoing[w].Add(id + 1);
            }
        var original = capacity.ToArray(); var residual = capacity.ToArray(); const double epsilon = 1e-9;
        r.V(source, GraphProcedureRun.VertexResult); r.V(sink, GraphProcedureRun.VertexResult);
        var parentArc = new int[n]; var reached = new bool[n]; double total = 0; int augmentations = 0;
        bool Search()
        {
            Array.Clear(reached); Array.Fill(parentArc, -1); var queue = new Queue<int>(); queue.Enqueue(source); reached[source] = true;
            while (queue.TryDequeue(out int u))
            {
                foreach (int a in outgoing[u])
                {
                    r.Spend(1);
                    if (residual[a] > epsilon && !reached[head[a]]) { reached[head[a]] = true; parentArc[head[a]] = a; if (head[a] == sink) return true; queue.Enqueue(head[a]); }
                }
                if (r.Truncated) return false;
            }
            return reached[sink];
        }
        byte EdgeState(int edge)
        {
            bool flowing = false, saturated = false;
            foreach (int a in edgeArcs[edge])
            {
                double carried = original[a] - residual[a]; // отрицательное — встречный поток по обратной дуге
                if (carried > epsilon) { flowing = true; if (residual[a] <= epsilon) saturated = true; }
            }
            return saturated ? GraphProcedureRun.EdgeSpecial : flowing ? GraphProcedureRun.EdgeUsed : GraphProcedureRun.EdgeIdle;
        }
        while (!r.Truncated && Search())
        {
            double bottleneck = double.PositiveInfinity; int length = 0; var path = new List<int>();
            for (int v = sink; v != source; v = head[parentArc[v] ^ 1]) { bottleneck = Math.Min(bottleneck, residual[parentArc[v]]); path.Add(parentArc[v]); length++; }
            foreach (int a in path) { residual[a] -= bottleneck; residual[a ^ 1] += bottleneck; }
            total += bottleneck; augmentations++;
            r.Begin(GraphProcedureRun.Note.FlowAugment, length, 0, 0, bottleneck, total);
            foreach (int a in path)
            {
                r.E(edgeOf[a], EdgeState(edgeOf[a]));
                int from = head[a ^ 1], to = head[a];
                if (from != source && from != sink) r.V(from, GraphProcedureRun.VertexDone);
                if (to != source && to != sink) r.V(to, GraphProcedureRun.VertexDone);
            }
        }
        if (r.Truncated) { r.Begin(GraphProcedureRun.Note.Truncated); r.Final = $"Поток {GraphProcedureRun.Fmt(total)} — результат неполный."; return; }
        // Последний поиск не дошёл до стока: достигнутые вершины образуют сторону источника минимального разреза.
        var cut = new HashSet<int>(); double cutCapacity = 0;
        for (int a = 0; a < head.Count; a += 2) if (reached[head[a ^ 1]] && !reached[head[a]] && original[a] > 0) { cut.Add(edgeOf[a]); cutCapacity += original[a]; }
        r.Begin(GraphProcedureRun.Note.FlowCut, cut.Count, 0, 0, total, cutCapacity);
        for (int v = 0; v < n; v++) r.V(v, v == source || v == sink ? GraphProcedureRun.VertexResult : GraphProcedureRun.VertexDone, reached[v] ? 0 : 1);
        foreach (int e in cut) r.E(e, GraphProcedureRun.EdgeSpecial);
        r.UsesClasses = true; r.ClassCount = 2;
        r.Final = $"Максимальный поток {GraphProcedureRun.Fmt(total)} найден за {augmentations} {GraphProcedureRun.Plural(augmentations, "путь", "пути", "путей")}; разрез той же пропускной способности — {cut.Count} {GraphProcedureRun.Plural(cut.Count, "связь", "связи", "связей")}.";
    }
}
