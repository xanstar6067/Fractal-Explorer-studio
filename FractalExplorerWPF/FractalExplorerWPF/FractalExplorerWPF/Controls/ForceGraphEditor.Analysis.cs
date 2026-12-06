using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using FractalExplorerWPF.Core.Graphs;
using FractalExplorerWPF.Models;

namespace FractalExplorerWPF.Controls;

internal static class GraphMetricNames
{
    public static string Name(GraphMetric metric) => metric switch {
        GraphMetric.Degree => "Степень",
        GraphMetric.Coreness => "k-оболочка (устойчивое ядро)",
        GraphMetric.Clustering => "Кластеризация (доля замкнутых троек)",
        GraphMetric.PageRank => "PageRank",
        GraphMetric.Closeness => "Близость к остальным",
        GraphMetric.Betweenness => "Посредничество (мосты)",
        GraphMetric.Community => "Сообщество (Louvain)",
        _ => "Компонента связности" };
    public static string Short(GraphMetric metric) => metric switch {
        GraphMetric.Degree => "степень",
        GraphMetric.Coreness => "k-оболочка",
        GraphMetric.Clustering => "кластеризация",
        GraphMetric.PageRank => "PageRank",
        GraphMetric.Closeness => "близость",
        GraphMetric.Betweenness => "посредничество",
        GraphMetric.Community => "сообщество",
        _ => "компонента" };
}

public partial class ForceGraphEditor
{
    private sealed record HistogramBar(double Height, string Tip);
    private static readonly CultureInfo Russian = CultureInfo.GetCultureInfo("ru-RU");
    private KnownGraph? _analysisGraph;
    private (KnownGraph, GraphMetric, GraphMetric?)? _legendKey;
    private int _legendRevision, _analysisRevision;
    private GraphCommunities? _foundCommunities;
    private CancellationTokenSource? _analysisCancellation;

    private void AnalysisExpanderChanged(object sender, RoutedEventArgs e) { if (!_loading) RefreshAnalysis(KnownGraphs.Get(_state), VertexBox.SelectedIndex - 1); }

    /// <summary>Вызывается из Refresh: сбрасывает устаревшие результаты и обновляет лёгкие строки.</summary>
    private void RefreshAnalysis(KnownGraph graph, int selected)
    {
        if (!ReferenceEquals(graph, _analysisGraph))
        {
            _analysisGraph = graph; _foundCommunities = null; _legendKey = null; _analysisCancellation?.Cancel();
            AnalysisInfo.Text = CommunityInfo.Text = ""; DegreeHistogram.ItemsSource = null;
            DegreeHistogram.Visibility = HistogramCaption.Visibility = Visibility.Collapsed;
        }
        ApplyGroupsButton.IsEnabled = _foundCommunities is not null && !_busy;
        if (!AnalysisExpander.IsExpanded) return;
        RefreshLegend(graph);
        if (selected < 0) { SelectedMetrics.Text = "Выберите вершину, чтобы увидеть её показатели."; return; }
        var analysis = GraphAnalysis.Of(graph);
        // Дорогие показатели показываются только после того, как кто-то их уже рассчитал.
        var lines = new List<string> { $"Вершина {graph.VertexLabel(selected)}" };
        foreach (var metric in Enum.GetValues<GraphMetric>())
        {
            if (!analysis.IsReady(metric) && metric is not (GraphMetric.Coreness or GraphMetric.Clustering or GraphMetric.Component)) continue;
            double value = analysis.Values(metric)[selected];
            lines.Add(metric switch {
                GraphMetric.Degree => $"степень {value:0}",
                GraphMetric.Community => $"сообщество {value + 1:0} из {analysis.Communities().Count}",
                GraphMetric.Component => $"компонента {value + 1:0} из {analysis.ComponentSizes().Length}",
                GraphMetric.Coreness => $"k-оболочка {value:0}",
                _ => $"{GraphMetricNames.Short(metric)} {value.ToString("G3", Russian)} · место {analysis.Rank(metric, selected)}" });
        }
        SelectedMetrics.Text = string.Join(" · ", lines.Take(1)) + "\n" + string.Join(" · ", lines.Skip(1));
    }

    private async void RefreshLegend(KnownGraph graph)
    {
        var key = (graph, _state.ColorMetric, _state.SizeMetric);
        if (_legendKey == key) return;
        _legendKey = key; int revision = ++_legendRevision;
        var color = _state.ColorMetric; var size = _state.SizeMetric;
        if (color == GraphMetric.Degree && size is null) { MetricLegend.Text = ""; return; }
        MetricLegend.Text = "Считаю показатели…";
        try
        {
            string text = await Task.Run(() => Describe(graph, color, size));
            if (revision == _legendRevision) MetricLegend.Text = text;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { if (revision == _legendRevision) MetricLegend.Text = ex.Message; }
    }

    private static string Describe(KnownGraph graph, GraphMetric color, GraphMetric? size)
    {
        var analysis = GraphAnalysis.Of(graph);
        string Range(GraphMetric metric)
        {
            var values = analysis.Values(metric);
            return metric switch {
                GraphMetric.Community => $"{analysis.Communities().Count:N0} сообществ, цвет — по убыванию размера",
                GraphMetric.Component => $"{analysis.ComponentSizes().Length:N0} компонент, цвет — по убыванию размера",
                _ => $"от {values.Min().ToString("G3", Russian)} до {values.Max().ToString("G3", Russian)}{(analysis.IsApproximate && metric is GraphMetric.Closeness or GraphMetric.Betweenness ? " (≈)" : "")}" };
        }
        var lines = new List<string>();
        if (color != GraphMetric.Degree) lines.Add($"Цвет: {GraphMetricNames.Short(color)} {Range(color)}; начало палитры — наименьшее значение.");
        if (size is { } s) lines.Add($"Размер: {GraphMetricNames.Short(s)} {Range(s)}; радиус от {GraphAnalysis.MinimumScale:0.0}× до {GraphAnalysis.MaximumScale:0.0}×.");
        return string.Join("\n", lines);
    }

    private async void AnalyzeClicked(object sender, RoutedEventArgs e)
    {
        var graph = KnownGraphs.Get(_state);
        var cancellation = ResetAnalysisCancellation(); int revision = ++_analysisRevision;
        AnalyzeButton.IsEnabled = false; AnalysisInfo.Text = "Считаю статистику…"; ErrorText.Text = "";
        try
        {
            var summary = await Task.Run(() => GraphAnalysis.Of(graph).Summary(cancellation.Token));
            if (revision != _analysisRevision || !ReferenceEquals(graph, _analysisGraph)) return;
            ShowSummary(summary);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { ErrorText.Text = ex.Message; }
        finally { if (revision == _analysisRevision) AnalyzeButton.IsEnabled = true; }
    }

    private void ShowSummary(GraphSummary s)
    {
        string approx = s.PathsApproximate ? " (по выборке)" : "";
        AnalysisInfo.Text =
            $"Вершин {s.Vertices:N0} · рёбер {s.Edges:N0} · плотность {s.Density.ToString("G3", Russian)}\n" +
            $"Степень: средняя {s.AverageDegree.ToString("0.##", Russian)}, от {s.MinDegree:N0} до {s.MaxDegree:N0}, изолированных {s.Isolated:N0}\n" +
            $"Компонент {s.Components:N0} · самая большая {s.LargestComponent:N0}\n" +
            $"Диаметр {(s.PathsApproximate ? "≥ " : "")}{s.Diameter} · средний путь {s.AveragePath.ToString("0.00", Russian)}{approx}\n" +
            $"Треугольников {s.Triangles:N0} · кластеризация: средняя {s.AverageClustering.ToString("0.000", Russian)}, транзитивность {s.Transitivity.ToString("0.000", Russian)}\n" +
            $"Наибольшая k-оболочка: {s.Degeneracy}";
        // Гистограмма степеней: до 32 столбцов, при большом разбросе — геометрические интервалы; высота — логарифм числа вершин.
        int max = s.DegreeHistogram.Length - 1; var bins = new List<(int From, int To)>();
        if (max < 32) for (int d = 0; d <= max; d++) bins.Add((d, d));
        else
        {
            bins.Add((0, 0)); double edge = 1, ratio = Math.Pow(max, 1.0 / 31);
            for (int i = 0; i < 31; i++)
            {
                int from = (int)Math.Ceiling(edge), to = i == 30 ? max : Math.Max(from, (int)Math.Floor(edge * ratio * (1 - 1e-9)));
                if (from <= max) bins.Add((from, Math.Min(to, max)));
                edge *= ratio;
            }
        }
        var counts = bins.Select(b => Enumerable.Range(b.From, b.To - b.From + 1).Sum(d => s.DegreeHistogram[d])).ToArray();
        double top = Math.Max(1, Math.Log(1 + counts.Max()));
        DegreeHistogram.ItemsSource = bins.Select((b, i) => new HistogramBar(Math.Max(counts[i] > 0 ? 2 : 0, 50 * Math.Log(1 + counts[i]) / top),
            $"Степень {(b.From == b.To ? b.From.ToString() : $"{b.From}–{b.To}")}: {counts[i]:N0} вершин")).ToArray();
        DegreeHistogram.Visibility = HistogramCaption.Visibility = Visibility.Visible;
        HistogramCaption.Text = $"Распределение степеней (0 … {max:N0}); высота столбца — логарифм числа вершин.";
    }

    private async void CommunitiesClicked(object sender, RoutedEventArgs e)
    {
        var graph = KnownGraphs.Get(_state);
        var cancellation = ResetAnalysisCancellation(); int revision = ++_analysisRevision;
        CommunityButton.IsEnabled = false; CommunityInfo.Text = "Ищу сообщества…"; ErrorText.Text = "";
        try
        {
            var found = await Task.Run(() => GraphAnalysis.Of(graph).Communities(cancellation.Token));
            if (revision != _analysisRevision || !ReferenceEquals(graph, _analysisGraph)) return;
            _foundCommunities = found; ApplyGroupsButton.IsEnabled = !_busy;
            int largest = found.Sizes.Length == 0 ? 0 : found.Sizes[0];
            CommunityInfo.Text = $"Сообществ {found.Count:N0}, из них размером от 2 вершин — {found.NonTrivial:N0}. Крупнейшее — {largest:N0}.\n" +
                $"Модульность Q = {found.Modularity.ToString("0.000", Russian)}" +
                (found.Modularity >= .3 ? " — выраженная структура." : found.Modularity >= .1 ? " — слабая структура." : " — сообществ практически нет.");
            if (_state.ColorMetric != GraphMetric.Community) ColorMetricBox.SelectedIndex = (int)GraphMetric.Community; // вызывает Changed
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { ErrorText.Text = ex.Message; }
        finally { if (revision == _analysisRevision) CommunityButton.IsEnabled = true; }
    }

    private void ApplyGroupsClicked(object sender, RoutedEventArgs e)
    {
        if (_foundCommunities is not { } found) return;
        // EditGraph: пример становится своим графом, действие попадает в историю «Отменить». Расчёт сообществ не повторяется.
        var labels = found.Labels;
        EditGraph(s => GraphEditing.ApplyGroups(s, labels), fit: false);
        if (CanEditTopology) ErrorText.Text = "";
    }

    private CancellationTokenSource ResetAnalysisCancellation()
    {
        _analysisCancellation?.Cancel();
        return _analysisCancellation = new CancellationTokenSource();
    }
}
