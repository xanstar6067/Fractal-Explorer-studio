using System.Numerics;
using FractalExplorerWPF.Models;

namespace FractalExplorerWPF.Core.Graphs;

/// <summary>Atomic editor operations; never mutate the input document or particle arrays.</summary>
public static class GraphEditing
{
    public static ForceGraphSettings New(ForceGraphSettings settings) => settings with {
        Graph=KnownGraphKind.Custom, CustomGraph=new(), Particles=[GraphParticle.At(Vector3.Zero)],
        Selected=0, PathTarget=-1, Marked=[], Step=0, Checkpoint=[], CheckpointStep=0 };

    public static ForceGraphSettings Copy(ForceGraphSettings settings)
    {
        if (settings.Graph == KnownGraphKind.Custom) return settings;
        settings=ForceGraphSimulation.Ready(settings);
        var graph=KnownGraphs.Get(settings);
        return settings with { Graph=KnownGraphKind.Custom, CustomGraph=new() {
            Name="Копия · "+graph.Name, NextId=graph.Count,
            Vertices=Enumerable.Range(0,graph.Count).Select(i=>new GraphVertex(i,$"Вершина {i}",graph.Groups.Length==0 ? 0 : graph.Groups[i])).ToArray(),
            Directed=graph.Directed,
            Edges=graph.Arcs.To.SelectMany((targets,u)=>targets.Select((v,k)=>(U:u,V:v,W:graph.Arcs.Weight[u][k])).Where(a=>graph.Directed || a.U<a.V))
                .Select(a=>new GraphConnection(a.U,a.V,a.W)).ToArray() } };
    }

    public static ForceGraphSettings AddVertex(ForceGraphSettings settings, Vector3? position = null)
    {
        settings=ForceGraphSimulation.Ready(settings);
        var document=Document(settings);
        if (document.Vertices.Length >= CustomGraphDocument.MaximumVertices || document.NextId == int.MaxValue)
            throw new ArgumentException("Достигнут предел числа или номеров вершин.");
        int id=document.NextId;
        Vector3 center=settings.Selected>=0 ? settings.Particles[settings.Selected].Position :
            settings.Particles.Aggregate(Vector3.Zero,(sum,p)=>sum+p.Position)/settings.Particles.Length;
        float angle=id*2.3999632f;
        Vector3 point=position ?? center+new Vector3(MathF.Cos(angle),MathF.Sin(angle),0)*(float)settings.Length;
        if (settings.Flat) point.Z=0;
        if (!float.IsFinite(point.LengthSquared()) || point.Length()>900)
            throw new ArgumentException("Положение вершины выходит за рабочую область. Приблизьте камеру к графу.");
        var result=settings with { CustomGraph=document with { NextId=id+1, Vertices=[..document.Vertices,new(id,$"Вершина {id}")] },
            Particles=[..settings.Particles,GraphParticle.At(point)], Selected=document.Vertices.Length, Checkpoint=[], CheckpointStep=0 };
        result.Validate(); return result;
    }

    public static ForceGraphSettings RemoveVertex(ForceGraphSettings settings, int index)
    {
        var document=Document(settings); CheckIndex(document,index);
        if (document.Vertices.Length == 1) throw new ArgumentException("В графе должна остаться хотя бы одна вершина.");
        int id=document.Vertices[index].Id;
        int Remap(int i) => i==index ? -1 : i>index ? i-1 : i;
        return settings with { CustomGraph=document with {
            Vertices=document.Vertices.Where((_,i)=>i!=index).ToArray(),
            Edges=document.Edges.Where(e=>e.Source!=id && e.Target!=id).ToArray() },
            Particles=settings.Particles.Where((_,i)=>i!=index).ToArray(), Selected=Remap(settings.Selected), PathTarget=Remap(settings.PathTarget),
            Marked=settings.Marked.Where(m=>m!=index).Select(m=>m>index ? m-1 : m).ToArray(),
            Checkpoint=[], CheckpointStep=0 };
    }

    /// <summary>
    /// Добавляет, меняет вес или удаляет связь. В ориентированном графе это связь именно source → target (обратная — отдельная),
    /// в неориентированном порядок вершин не важен. Повторный вызов с другим весом заменяет вес.
    /// </summary>
    public static ForceGraphSettings SetEdge(ForceGraphSettings settings, int source, int target, bool present, double weight=1)
    {
        var document=Document(settings); CheckIndex(document,source); CheckIndex(document,target);
        if (source==target) throw new ArgumentException("Выберите две разные вершины: петли не поддерживаются.");
        if (present && (!double.IsFinite(weight) || weight<CustomGraphDocument.MinimumWeight || weight>CustomGraphDocument.MaximumWeight))
            throw new ArgumentException($"Вес связи: допустимо от {CustomGraphDocument.MinimumWeight:G} до {CustomGraphDocument.MaximumWeight:G}.");
        int a=document.Vertices[source].Id,b=document.Vertices[target].Id;
        var edge=document.Directed ? new GraphConnection(a,b,weight) : new GraphConnection(Math.Min(a,b),Math.Max(a,b),weight);
        bool Match(GraphConnection e) => document.Directed ? e.Source==a && e.Target==b :
            Math.Min(e.Source,e.Target)==edge.Source && Math.Max(e.Source,e.Target)==edge.Target;
        int index=Array.FindIndex(document.Edges,Match);
        if (index<0 && !present) return settings;
        if (index>=0 && present)
        {
            if (document.Edges[index].Weight==weight) return settings;
            var changed=(GraphConnection[])document.Edges.Clone(); changed[index]=document.Edges[index] with { Weight=weight };
            return settings with { CustomGraph=document with { Edges=changed }, Checkpoint=[], CheckpointStep=0 };
        }
        if (present && document.Edges.Length >= CustomGraphDocument.MaximumEdges) throw new ArgumentException("Достигнут предел числа рёбер.");
        return settings with { CustomGraph=document with { Edges=present ? [..document.Edges,edge] : document.Edges.Where(e=>!Match(e)).ToArray() },
            Checkpoint=[], CheckpointStep=0 };
    }

    /// <summary>
    /// Переключает ориентированность. Неориентированный → ориентированный: каждая связь идёт от меньшего номера к большему.
    /// Обратно: встречные связи сливаются в одну (берётся меньший вес).
    /// </summary>
    public static ForceGraphSettings SetDirected(ForceGraphSettings settings, bool directed)
    {
        var document=Document(settings);
        if (document.Directed==directed) return settings;
        GraphConnection[] edges;
        if (directed) edges=document.Edges.Select(e=>new GraphConnection(Math.Min(e.Source,e.Target),Math.Max(e.Source,e.Target),e.Weight)).ToArray();
        else edges=document.Edges.Select(e=>new GraphConnection(Math.Min(e.Source,e.Target),Math.Max(e.Source,e.Target),e.Weight))
            .GroupBy(e=>(e.Source,e.Target)).Select(g=>new GraphConnection(g.Key.Source,g.Key.Target,g.Min(e=>e.Weight))).ToArray();
        return settings with { CustomGraph=document with { Directed=directed, Edges=edges }, Checkpoint=[], CheckpointStep=0 };
    }

    /// <summary>Меняет направление всех связей ориентированного графа на противоположное.</summary>
    public static ForceGraphSettings ReverseEdges(ForceGraphSettings settings)
    {
        var document=Document(settings);
        if (!document.Directed) throw new ArgumentException("Граф неориентированный: у связей нет направления.");
        return settings with { CustomGraph=document with { Edges=document.Edges.Select(e=>e with { Source=e.Target,Target=e.Source }).ToArray() }, Checkpoint=[], CheckpointStep=0 };
    }

    public static ForceGraphSettings Rename(ForceGraphSettings settings, string graphName, int vertex, string vertexName, int group)
    {
        var document=Document(settings);
        graphName=graphName.Trim(); CustomGraphDocument.ValidateName(graphName,120,"Название графа");
        var vertices=document.Vertices;
        if (vertex>=0)
        {
            CheckIndex(document,vertex); vertexName=vertexName.Trim();
            CustomGraphDocument.ValidateName(vertexName,80,"Название вершины");
            if (group is < 0 or > 255) throw new ArgumentException("Группа вершины: от 0 до 255.");
            if (vertices[vertex].Name!=vertexName || vertices[vertex].Group!=group)
            { vertices=[..vertices]; vertices[vertex]=vertices[vertex] with { Name=vertexName,Group=group }; }
        }
        return document.Name==graphName && ReferenceEquals(vertices,document.Vertices) ? settings :
            settings with { CustomGraph=document with { Name=graphName,Vertices=vertices } };
    }
    /// <summary>
    /// Записывает метки (по одной на вершину) в группы 0–255; метки от 255 и выше сливаются в группу 255.
    /// Пример предварительно становится своим графом с теми же положениями, структура и укладка не меняются.
    /// </summary>
    public static ForceGraphSettings ApplyGroups(ForceGraphSettings settings, int[] labels)
    {
        settings=Copy(settings);
        var document=Document(settings);
        if (labels.Length!=document.Vertices.Length) throw new ArgumentException("Метки не соответствуют текущему графу.");
        var vertices=document.Vertices.Select((v,i)=>v with { Group=Math.Clamp(labels[i],0,255) }).ToArray();
        return vertices.SequenceEqual(document.Vertices) ? settings : settings with { CustomGraph=document with { Vertices=vertices } };
    }

    private static CustomGraphDocument Document(ForceGraphSettings settings)
    {
        settings.Validate();
        return settings.Graph==KnownGraphKind.Custom && settings.CustomGraph is { } document ? document :
            throw new ArgumentException("Сначала создайте свой граф или копию примера.");
    }
    private static void CheckIndex(CustomGraphDocument document, int index)
    {
        if (index<0 || index>=document.Vertices.Length) throw new ArgumentException("Выберите существующую вершину.");
    }
}
