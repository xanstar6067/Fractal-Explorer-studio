using System.Globalization;
using System.Numerics;
using System.Windows;
using System.Windows.Input;
using FractalExplorerWPF.Core.Graphs;
using FractalExplorerWPF.Models;

namespace FractalExplorerWPF.Controls;

/// <summary>Группа отмеченных вершин: выбор, перенос и групповые правки (см. <see cref="GraphMarking"/>).</summary>
public partial class ForceGraphEditor
{
    public int[] MarkedVertices => _state.Marked;
    private void InitializeMarking()
        => NumericInput.Integer(this,MarkGroupBox,"Группа цвета",0,255,active:()=>CanEditTopology);

    private void RefreshMarking(KnownGraph graph,int selected)
    {
        int count=_state.Marked.Length; bool any=count>0,custom=CanEditTopology;
        MarkInfo.Text=any ? $"Отмечено: {count} из {graph.Count}. Рёбер внутри группы: {graph.Edges.Count(e=>Array.BinarySearch(_state.Marked,e.A)>=0 && Array.BinarySearch(_state.Marked,e.B)>=0)}." : "Группа пуста. Выберите вершины рамкой Shift или Ctrl + ЛКМ.";
        MarkClearButton.IsEnabled=any; MarkGrowButton.IsEnabled=MarkBorderButton.IsEnabled=MarkPinButton.IsEnabled=any;
        MarkAllButton.IsEnabled=count<graph.Count;
        MarkToggleButton.IsEnabled=MarkComponentButton.IsEnabled=selected>=0;
        MarkGroupButton.IsEnabled=custom && any; MarkGroupBox.IsEnabled=custom;
        MarkDeleteButton.IsEnabled=custom && any && count<graph.Count;
        MarkKeepButton.IsEnabled=custom && any && count<graph.Count;
        MarkPinButton.Content=any && _state.Marked.All(i=>_state.Particles[i].Pinned) ? "Освободить" : "Закрепить";
    }
    /// <summary>Меняет только состав группы: без остановки укладки и без шага отмены.</summary>
    private void ApplyMarks(Func<ForceGraphSettings,ForceGraphSettings> change)
    {
        var next=change(_state); if(next.Marked.AsSpan().SequenceEqual(_state.Marked)) return;
        _state=_state with { Marked=next.Marked }; Refresh(); SettingsChanged?.Invoke(this,EventArgs.Empty);
    }
    /// <summary>Заменяет группу (add=false) или дополняет её (add=true) вершинами из рамки выбора.</summary>
    public void MarkVertices(IEnumerable<int> indices,bool add)
        => ApplyMarks(s=>GraphMarking.Set(s,add ? s.Marked.Concat(indices) : indices));
    public void ToggleMarked(int index)=>ApplyMarks(s=>GraphMarking.Toggle(s,index));
    public void ClearMarked()=>ApplyMarks(GraphMarking.Clear);
    /// <summary>Сдвигает всю группу; пока идёт укладка, отмеченные закрепляются так же, как перетаскиваемая вершина.</summary>
    public bool MoveMarked(Vector3 delta)
    {
        if(GraphMarking.Translate(_state,delta) is not { } moved) return false;
        _state=moved; _revision++; _workCancellation?.Cancel(); Refresh(); SettingsChanged?.Invoke(this,EventArgs.Empty);
        return true;
    }
    private void MarkAllClicked(object sender,RoutedEventArgs e)=>ApplyMarks(GraphMarking.All);
    private void MarkClearClicked(object sender,RoutedEventArgs e)=>ClearMarked();
    private void MarkInvertClicked(object sender,RoutedEventArgs e)=>ApplyMarks(GraphMarking.Invert);
    private void MarkToggleClicked(object sender,RoutedEventArgs e)=>ToggleMarked(VertexBox.SelectedIndex-1);
    private void MarkGrowClicked(object sender,RoutedEventArgs e)=>ApplyMarks(GraphMarking.Grow);
    private void MarkBorderClicked(object sender,RoutedEventArgs e)=>ApplyMarks(GraphMarking.Border);
    private void MarkComponentClicked(object sender,RoutedEventArgs e)
    {
        int source=VertexBox.SelectedIndex-1; if(source<0) return;
        // Компонента связности: достижимость по связям любого направления.
        var distance=KnownGraphs.Get(_state).Distances(source);
        MarkVertices(Enumerable.Range(0,distance.Length).Where(i=>distance[i]>=0),add:Keyboard.Modifiers==ModifierKeys.Control);
    }
    private void MarkPinClicked(object sender,RoutedEventArgs e)
    {
        Stop(); if(_state.Marked.Length==0) return;
        bool pin=!_state.Marked.All(i=>_state.Particles[i].Pinned);
        _state=GraphMarking.Pin(_state,pin); _revision++; Refresh(); SettingsChanged?.Invoke(this,EventArgs.Empty);
    }
    private void MarkGroupClicked(object sender,RoutedEventArgs e)
    {
        NumericInput.CommitAll(this); int group=int.Parse(MarkGroupBox.Text,CultureInfo.InvariantCulture);
        EditGraph(s=>GraphMarking.SetGroup(s,group));
    }
    private void MarkDeleteClicked(object sender,RoutedEventArgs e)=>EditGraph(GraphMarking.Delete,fit:true);
    private void MarkKeepClicked(object sender,RoutedEventArgs e)=>EditGraph(GraphMarking.KeepOnly,fit:true);
}
