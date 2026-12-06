namespace FractalExplorerWPF.Core.Graphs;

/// <summary>Как направление и вес связи попадают в данные кадра. Четвёртая компонента ребра: флаги (направление | взвешенный &lt;&lt; 2) + 0,9 · нормированный вес.</summary>
public static class GraphEdgeStyle
{
    public const float MinimumScale = .6f, MaximumScale = 2.8f;

    public static bool HasArrows(KnownGraph graph) => graph.EdgeDirection.Length > 0 && graph.EdgeDirection.Any(d => d != 0);

    private static double Normalized(KnownGraph graph, int edge)
    {
        double span = graph.WeightMaximum - graph.WeightMinimum;
        return span <= 0 ? .5 : Math.Clamp((graph.Weight(edge) - graph.WeightMinimum) / span, 0, 1);
    }

    /// <summary>Множитель толщины связи по весу: 1, если граф невзвешенный.</summary>
    public static float WidthScale(KnownGraph graph, int edge) =>
        graph.Weighted ? (float)(MinimumScale + (MaximumScale - MinimumScale) * Normalized(graph, edge)) : 1;

    public static float Pack(KnownGraph graph, int edge)
    {
        int flags = graph.Direction(edge) | (graph.Weighted ? 4 : 0);
        return (float)(flags + (graph.Weighted ? .9 * Normalized(graph, edge) : 0));
    }
}
