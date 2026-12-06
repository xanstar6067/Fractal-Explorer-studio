using System.Globalization;
using System.IO;
using System.Numerics;
using System.Xml;
using Microsoft.Win32;
using System.Windows;
using System.Windows.Controls;
using FractalExplorerWPF.Core.Graphs;
using FractalExplorerWPF.Infrastructure;
using FractalExplorerWPF.Models;

namespace FractalExplorerWPF.Controls;

public partial class ForceGraphEditor
{
    private const int HistoryLimit=32;
    private readonly List<ForceGraphSettings> _undo=[], _redo=[];
    private int _editingVertex=int.MinValue;
    public bool CanEditTopology => _state.Graph==KnownGraphKind.Custom;

    private void RefreshTopologyEditor()
    {
        bool custom=CanEditTopology;
        CustomGraphPanel.Visibility=custom ? Visibility.Visible : Visibility.Collapsed;
        CopyGraphButton.IsEnabled=!custom;
        UndoGraphButton.IsEnabled=_undo.Count>0;
        RedoGraphButton.IsEnabled=_redo.Count>0;
        int selected=VertexBox.SelectedIndex-1;
        VertexNameBox.IsEnabled=VertexGroupBox.IsEnabled=custom && selected>=0;
        AddVertexButton.IsEnabled=custom && _state.Particles.Length<CustomGraphDocument.MaximumVertices;
        DeleteVertexButton.IsEnabled=custom && selected>=0 && _state.Particles.Length>1;
        if(_editingVertex!=selected)
        {
            _editingVertex=selected;
            var vertex=custom && selected>=0 ? _state.CustomGraph!.Vertices[selected] : default;
            EditVertexLabel.Text=selected>=0 && custom ? $"Вершина {vertex.Id} · название" : "Выберите вершину для редактирования";
            VertexNameBox.Text=custom && selected>=0 ? vertex.Name : "";
            VertexGroupBox.Text=(custom && selected>=0 ? vertex.Group : 0).ToString(CultureInfo.InvariantCulture);
        }
        RefreshEdgeEditor();
    }
    private void RefreshEdgeEditor()
    {
        int source=VertexBox.SelectedIndex-1, target=EdgeTargetBox.SelectedIndex-1;
        bool pair=CanEditTopology && source>=0 && target>=0 && source!=target;
        var graph=KnownGraphs.Get(_state);
        // В ориентированном графе речь о связи source → target; обратная — отдельная.
        int arc=pair ? Array.IndexOf(graph.Arcs.To[source],target) : -1;
        bool exists=arc>=0, reverse=pair && graph.Directed && Array.IndexOf(graph.Arcs.To[target],source)>=0;
        bool directed=CanEditTopology && _state.CustomGraph!.Directed;
        AddEdgeButton.IsEnabled=pair && !exists && _state.CustomGraph!.Edges.Length<CustomGraphDocument.MaximumEdges;
        DeleteEdgeButton.IsEnabled=pair && exists;
        SetWeightButton.IsEnabled=pair && exists;
        EdgeWeightBox.IsEnabled=CanEditTopology;
        DirectedCheck.IsEnabled=CanEditTopology; ReverseEdgesButton.IsEnabled=directed && _state.CustomGraph!.Edges.Length>0;
        string weight=exists ? ", вес "+graph.Arcs.Weight[source][arc].ToString("0.######",CultureInfo.CurrentCulture) : "";
        EdgeEditInfo.Text=!pair ? "Выберите две разные вершины." : exists ? (directed ? $"Есть связь {graph.VertexLabel(source)} → {graph.VertexLabel(target)}{weight}{(reverse ? "; встречная связь тоже есть." : ".")}" : $"Эти вершины соединены{weight}.") :
            reverse ? "Есть только встречная связь; добавьте эту, чтобы получить обе." : "Связи между этими вершинами нет.";
    }
    private void EdgeTargetChanged(object sender,SelectionChangedEventArgs e)
    { if(!_loading) RefreshEdgeEditor(); }

    private bool EditGraph(Func<ForceGraphSettings,ForceGraphSettings> edit, bool fit=false)
    {
        Stop(); NumericInput.CommitAll(this);
        try
        {
            var before=Capture();
            var after=edit(before); after.Validate();
            if(after==before) return false;
            AddHistory(_undo,before); _redo.Clear();
            LoadCore(after,true);
            SettingsChanged?.Invoke(this,EventArgs.Empty);
            if(fit) FitRequested?.Invoke(this,EventArgs.Empty);
            return true;
        }
        catch(Exception ex) when(ex is ArgumentException or FormatException or InvalidOperationException)
        {
            _loading=true; GraphBox.SelectedIndex=(int)_state.Graph; _loading=false;
            ErrorText.Text=ex.Message;
            return false;
        }
    }
    private static void AddHistory(List<ForceGraphSettings> history,ForceGraphSettings snapshot)
    {
        history.Add(snapshot);
        if(history.Count>HistoryLimit) history.RemoveAt(0);
    }
    private void RestoreEdit(List<ForceGraphSettings> source,List<ForceGraphSettings> destination)
    {
        if(source.Count==0) return;
        Stop(); NumericInput.CommitAll(this);
        var current=Capture(); var previous=source[^1]; source.RemoveAt(source.Count-1); AddHistory(destination,current);
        // Keep current forces and appearance. Restore the edited graph and its exact layout.
        LoadCore(current with { Graph=previous.Graph,CustomGraph=previous.CustomGraph,NodeCount=previous.NodeCount,Flat=previous.Flat,
            Particles=previous.Particles,Checkpoint=previous.Checkpoint,CheckpointStep=previous.CheckpointStep,Step=previous.Step,
            Selected=previous.Selected,PathTarget=previous.PathTarget,Marked=previous.Marked },true);
        SettingsChanged?.Invoke(this,EventArgs.Empty);
    }
    private void NewGraphClicked(object sender,RoutedEventArgs e)=>EditGraph(GraphEditing.New,fit:true);
    private void CopyGraphClicked(object sender,RoutedEventArgs e)=>EditGraph(GraphEditing.Copy);
    private void AddVertexClicked(object sender,RoutedEventArgs e)=>EditGraph(s=>GraphEditing.AddVertex(s),fit:true);
    public void AddVertexAt(Vector3 position)=>EditGraph(s=>GraphEditing.AddVertex(s,position));
    private void DeleteVertexClicked(object sender,RoutedEventArgs e)=>EditGraph(s=>GraphEditing.RemoveVertex(s,s.Selected));
    private bool TryReadEdgeWeight(out double weight)
    {
        weight=1;
        try { NumericInput.CommitAll(this); weight=double.Parse(EdgeWeightBox.Text,NumberStyles.Float,CultureInfo.InvariantCulture); return true; }
        catch(Exception ex) when(ex is ArgumentException or FormatException or OverflowException) { ErrorText.Text=ex.Message; return false; }
    }
    private void AddEdgeClicked(object sender,RoutedEventArgs e)
    {
        int target=EdgeTargetBox.SelectedIndex-1;
        if(TryReadEdgeWeight(out double weight)) EditGraph(s=>GraphEditing.SetEdge(s,s.Selected,target,true,weight));
    }
    private void SetWeightClicked(object sender,RoutedEventArgs e)
    {
        int target=EdgeTargetBox.SelectedIndex-1;
        if(TryReadEdgeWeight(out double weight)) EditGraph(s=>GraphEditing.SetEdge(s,s.Selected,target,true,weight));
    }
    private void DirectedClicked(object sender,RoutedEventArgs e)
    {
        bool directed=DirectedCheck.IsChecked==true;
        if(!EditGraph(s=>GraphEditing.SetDirected(s,directed))) { _loading=true; DirectedCheck.IsChecked=_state.CustomGraph?.Directed==true; _loading=false; }
    }
    private void ReverseEdgesClicked(object sender,RoutedEventArgs e)=>EditGraph(GraphEditing.ReverseEdges);
    private void DeleteEdgeClicked(object sender,RoutedEventArgs e)
    {
        int target=EdgeTargetBox.SelectedIndex-1;
        EditGraph(s=>GraphEditing.SetEdge(s,s.Selected,target,false));
    }
    private void ApplyLabelsClicked(object sender,RoutedEventArgs e)
    {
        // Capture drafts before LoadCore refreshes their fields.
        NumericInput.CommitAll(this);
        string graphName=GraphNameBox.Text,vertexName=VertexNameBox.Text;
        int group=int.Parse(VertexGroupBox.Text,CultureInfo.InvariantCulture);
        EditGraph(s=>GraphEditing.Rename(s,graphName,s.Selected,vertexName,group));
    }
    private void UndoGraphClicked(object sender,RoutedEventArgs e)=>RestoreEdit(_undo,_redo);
    private void RedoGraphClicked(object sender,RoutedEventArgs e)=>RestoreEdit(_redo,_undo);

    private void ImportGraphClicked(object sender,RoutedEventArgs e) => _ = ImportGraphAsync();
    private async Task ImportGraphAsync()
    {
        var dialog=new OpenFileDialog { Title="Импорт графа", Filter=GraphFileFormats.OpenFilter, CheckFileExists=true };
        if(dialog.ShowDialog(Window.GetWindow(this))!=true) return;
        Stop(); ErrorText.Text="";
        SetFileBusy(true,"Чтение файла…");
        string? report=null;
        try
        {
            string path=dialog.FileName;
            var import=await Task.Run(()=>GraphFileFormats.ReadFile(path));
            if(EditGraph(s=>GraphFileFormats.Apply(s,import),fit:true)) report=import.Report;
        }
        catch(Exception ex) when(ex is IOException or InvalidDataException or XmlException or UnauthorizedAccessException or ArgumentException)
        { ErrorText.Text="Импорт не выполнен: "+ex.Message; }
        finally { SetFileBusy(false,report); }
    }
    private void ExportGraphClicked(object sender,RoutedEventArgs e) => _ = ExportGraphAsync();
    private async Task ExportGraphAsync()
    {
        ForceGraphSettings settings;
        try { NumericInput.CommitAll(this); settings=DisplayedOrCurrent; }
        catch(Exception ex) when(ex is ArgumentException or FormatException) { ErrorText.Text=ex.Message; return; }
        string name=KnownGraphs.Get(settings).Name;
        name=string.Concat(name.Select(c=>Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Trim();
        var dialog=new SaveFileDialog { Title="Экспорт графа", Filter=GraphFileFormats.SaveFilter, FileName=name.Length==0 ? "graph" : name,
            DefaultExt=".graphml", AddExtension=true, OverwritePrompt=true };
        if(dialog.ShowDialog(Window.GetWindow(this))!=true) return;
        ErrorText.Text="";
        SetFileBusy(true,"Запись файла…");
        string? report=null;
        try
        {
            string path=dialog.FileName;
            var format=GraphFileFormats.FormatForSaveFilter(dialog.FilterIndex);
            await Task.Run(()=>GraphFileFormats.WriteFile(path,settings,format));
            var graph=KnownGraphs.Get(settings);
            report=$"Сохранено: {Path.GetFileName(path)} · {GraphFileFormats.Count(graph.Count,"вершина","вершины","вершин")}, {GraphFileFormats.Count(graph.Edges.Length,"ребро","ребра","рёбер")}" +
                (format==GraphFileFormat.GraphMl ? ", названия, группы и координаты показанной укладки." : ", только связи.");
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or ArgumentException)
        { ErrorText.Text="Экспорт не выполнен: "+ex.Message; }
        finally { SetFileBusy(false,report); }
    }
    private void SetFileBusy(bool busy,string? info)
    {
        ImportGraphButton.IsEnabled=ExportGraphButton.IsEnabled=!busy;
        GraphFileInfo.Text=info ?? "";
        GraphFileInfo.Visibility=string.IsNullOrEmpty(info) ? Visibility.Collapsed : Visibility.Visible;
    }
}
