using System.Globalization;
using System.Numerics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using FractalExplorerWPF.Core.Graphs;
using FractalExplorerWPF.Models;

namespace FractalExplorerWPF.Controls;

public partial class ForceGraphEditor : UserControl
{
    private ForceGraphSettings _state = new();
    private ForceGraphSettings? _displayed;
    private bool _loading=true, _busy, _waiting;
    private int _revision;
    private readonly DispatcherTimer _timer=new() { Interval=TimeSpan.FromMilliseconds(35) };
    public event EventHandler? SettingsChanged;
    public event EventHandler? FitRequested;
    public event EventHandler? FocusRequested;
    public bool IsPlaying => _timer.IsEnabled;
    public bool IsBusy => _busy;
    public int DraggedVertex { get; set; } = -1;
    private Slider[] Sliders => [AttractionSlider,RepulsionSlider,CenteringSlider,DampingSlider,LengthSlider,VertexRadiusSlider,EdgeRadiusSlider];
    private TextBox[] Boxes => [AttractionBox,RepulsionBox,CenteringBox,DampingBox,LengthBox,VertexRadiusBox,EdgeRadiusBox];

    public ForceGraphEditor()
    {
        InitializeComponent();
        GraphBox.ItemsSource=Enum.GetValues<KnownGraphKind>().Select(k=>KnownGraphs.Get(k).Name).ToArray();
        Load(new());
        string[] names=["Притяжение","Отталкивание","Притяжение к центру","Затухание","Длина связи","Радиус вершины","Радиус ребра"];
        var boxes=Boxes; var sliders=Sliders;
        for(int i=0;i<boxes.Length;i++)
        {
            NumericInput.Real(this,boxes[i],names[i],sliders[i].Minimum,sliders[i].Maximum,clampOverflow:true);
            NumericInput.LinkSlider(boxes[i],sliders[i]);
        }
        NumericInput.Integer(this,SeedBox,"Seed",int.MinValue,int.MaxValue);
        NumericInput.Integer(this,NeighborhoodBox,"Окружение",0,10);
        _timer.Tick+=async (_,_)=> { if(Window.GetWindow(this)?.IsVisible==true && !_busy && !_waiting) await AdvanceAsync(6); };
        Unloaded+=(_,_)=>Stop();
    }
    public ForceGraphSettings Capture()
    {
        NumericInput.Prepare(this);
        var a=Sliders.Select(s=>s.Value).ToArray();
        var s=_state with { Seed=int.Parse(SeedBox.Text,CultureInfo.InvariantCulture),
            Attraction=a[0],Repulsion=a[1],Centering=a[2],Damping=a[3],Length=a[4],VertexRadius=a[5],EdgeRadius=a[6],
            Selected=Math.Max(0,VertexBox.SelectedIndex)-1,PathTarget=Math.Max(0,TargetBox.SelectedIndex)-1,
            Neighborhood=int.Parse(NeighborhoodBox.Text,CultureInfo.InvariantCulture) };
        s.Validate(); return s;
    }
    public void Load(ForceGraphSettings s)
    {
        s.Validate(); _timer.Stop(); _revision++; _waiting=false; _displayed=null;
        _state=s.Particles.Length==0 ? ForceGraphSimulation.Initialize(s) : s.DeepClone();
        _loading=true;
        try
        {
            GraphBox.SelectedIndex=(int)s.Graph;
            SeedBox.Text=s.Seed.ToString(CultureInfo.InvariantCulture); NeighborhoodBox.Text=s.Neighborhood.ToString(CultureInfo.InvariantCulture);
            double[] values=[s.Attraction,s.Repulsion,s.Centering,s.Damping,s.Length,s.VertexRadius,s.EdgeRadius];
            var boxes=Boxes; var sliders=Sliders;
            for(int i=0;i<values.Length;i++) { sliders[i].Value=values[i]; boxes[i].Text=values[i].ToString("R",CultureInfo.InvariantCulture); }
            string[] vertices=Enumerable.Range(0,KnownGraphs.Get(s.Graph).Count).Select(i=>i.ToString(CultureInfo.InvariantCulture)).ToArray();
            VertexBox.ItemsSource=new[]{"—"}.Concat(vertices).ToArray(); TargetBox.ItemsSource=new[]{"—"}.Concat(vertices).ToArray();
            VertexBox.SelectedIndex=s.Selected+1; TargetBox.SelectedIndex=s.PathTarget+1;
            ErrorText.Text="";
        }
        finally { _loading=false; }
        Refresh();
    }
    private void Refresh()
    {
        var graph=KnownGraphs.Get(_state.Graph);
        GraphInfo.Text=$"{graph.Count} вершин · {graph.Edges.Length} рёбер · неориентированный";
        Description.Text=graph.Description;
        PlayButton.Content=IsPlaying ? "⏸ Пауза" : "▶ Продолжить";
        StepButton.IsEnabled=!IsPlaying && !_busy;
        SimulationInfo.Text=$"{(IsPlaying ? "Укладка" : "Пауза")} · шаг {_state.Step} · макс. скорость {ForceGraphSimulation.MaximumSpeed(_state):G3}\nЗакреплено: {_state.Particles.Count(p=>p.Pinned)}";
        DimensionButton.Content=_state.Flat ? "Разрешить движение в пространстве" : "Спроецировать на плоскость";
        DimensionInfo.Text=_state.Flat ? "Плоскость z = 0. Проекция изменяет также контрольную точку." : "Пространственная укладка. Камера свободна.";
        int selected=VertexBox.SelectedIndex-1;
        PinButton.IsEnabled=FocusButton.IsEnabled=selected>=0;
        if(selected>=0)
        {
            var p=_state.Particles[selected];
            VertexInfo.Text=$"Вершина {selected} · степень {graph.Neighbors[selected].Length}\nСоседи: {string.Join(", ",graph.Neighbors[selected])}\n({p.X:G5}; {p.Y:G5}; {p.Z:G5}) · {(p.Pinned ? "закреплена" : "свободна")}";
            PinButton.Content=p.Pinned ? "Освободить" : "Закрепить";
        }
        else VertexInfo.Text="Выберите вершину мышью или по номеру.";
        int target=TargetBox.SelectedIndex-1;
        int[] path=graph.ShortestPath(selected,target);
        PathInfo.Text=selected<0 || target<0 ? "Выберите две вершины для поиска пути." : path.Length==0 ? "Путь отсутствует." : $"Длина: {path.Length-1}\n{string.Join(" → ",path)}";
        RestoreButton.IsEnabled=_state.Checkpoint.Length>0;
    }
    private void Changed(object sender,RoutedEventArgs e)
    {
        if(_loading) return;
        _revision++; _waiting=false;
        try { _state=Capture(); ErrorText.Text=""; Refresh(); SettingsChanged?.Invoke(this,EventArgs.Empty); }
        catch(Exception ex) when(ex is ArgumentException or FormatException or InvalidOperationException) { ErrorText.Text=ex.Message; }
    }
    private void SelectionChanged(object sender,SelectionChangedEventArgs e)=>Changed(sender,e);
    private void GraphChanged(object sender,SelectionChangedEventArgs e)
    {
        if(_loading || GraphBox.SelectedIndex<0) return;
        Stop(); NumericInput.CommitAll(this);
        var s=Capture() with { Graph=(KnownGraphKind)GraphBox.SelectedIndex,Particles=[],Checkpoint=[],Selected=-1,PathTarget=-1,Step=0 };
        Load(s); SettingsChanged?.Invoke(this,EventArgs.Empty); FitRequested?.Invoke(this,EventArgs.Empty);
    }
    private void PlayClicked(object sender,RoutedEventArgs e)
    {
        NumericInput.CommitAll(this);
        if(IsPlaying) Stop(); else { _state=Capture(); _timer.Start(); Refresh(); }
        SettingsChanged?.Invoke(this,EventArgs.Empty);
    }
    private async void StepClicked(object sender,RoutedEventArgs e)
    { NumericInput.CommitAll(this); await AdvanceAsync(1); }
    internal async Task AdvanceAsync(int steps)
    {
        if(_busy) return;
        _busy=true; int revision=_revision;
        try
        {
            var s=Capture(); int dragged=DraggedVertex;
            var input=s;
            if(dragged>=0)
            {
                var particles=(GraphParticle[])s.Particles.Clone();
                particles[dragged]=particles[dragged] with { Pinned=true,VX=0,VY=0,VZ=0 };
                input=s with { Particles=particles };
            }
            var next=await Task.Run(()=>ForceGraphSimulation.Advance(input,steps));
            if(dragged>=0)
            {
                var particles=next.Particles;
                particles[dragged]=particles[dragged] with { Pinned=s.Particles[dragged].Pinned };
            }
            if(revision!=_revision) return;
            _state=next; _waiting=IsPlaying; Refresh(); SettingsChanged?.Invoke(this,EventArgs.Empty);
            if(IsPlaying && next.Step>120 && ForceGraphSimulation.MaximumSpeed(next)<.0005) Stop();
        }
        catch(Exception ex) { ShowError(ex.Message); }
        finally { _busy=false; Refresh(); }
    }
    public void Stop()
    {
        bool playing=IsPlaying; _timer.Stop(); _revision++; _waiting=false;
        if(playing && _displayed is { } d && d.Graph==_state.Graph && d.Flat==_state.Flat)
            _state=_state with { Particles=[..d.Particles],Step=d.Step };
        Refresh();
    }
    public bool IsCurrentFrame(ForceGraphSettings s)
    { try { return Capture()==s; } catch(Exception) { return false; } }
    public void OnFrameDisplayed(ForceGraphSettings s) { _displayed=s.DeepClone(); _waiting=false; }
    public void ShowError(string message) { Stop(); ErrorText.Text=message; }
    private void ResetClicked(object sender,RoutedEventArgs e)
    {
        Stop(); NumericInput.CommitAll(this); Load(ForceGraphSimulation.Initialize(Capture()));
        SettingsChanged?.Invoke(this,EventArgs.Empty); FitRequested?.Invoke(this,EventArgs.Empty);
    }
    private void DimensionClicked(object sender,RoutedEventArgs e)
    {
        Stop(); NumericInput.CommitAll(this); var s=Capture();
        // A small deterministic depth perturbation lets a flat configuration leave its plane.
        if(s.Flat)
        {
            var random=new Random(s.Seed);
            s=s with { Flat=false,Particles=s.Particles.Select(p=>p.Pinned ? p : p with { Z=(float)(random.NextDouble()-.5)*.05f }).ToArray() };
        }
        else s=ForceGraphSimulation.Project(s);
        _state=s; _revision++; Refresh(); SettingsChanged?.Invoke(this,EventArgs.Empty);
    }
    public void SelectVertex(int id,bool target=false)
    { if(target) TargetBox.SelectedIndex=id+1; else VertexBox.SelectedIndex=id+1; }
    public void MoveVertex(int id,Vector3 position)
    {
        if(id<0 || id>=_state.Particles.Length || position.Length()>900 || !float.IsFinite(position.LengthSquared())) return;
        var points=(GraphParticle[])_state.Particles.Clone();
        if(_state.Flat) position.Z=0;
        points[id]=GraphParticle.At(position,default,points[id].Pinned);
        _state=_state with { Particles=points }; _revision++; _waiting=false; Refresh(); SettingsChanged?.Invoke(this,EventArgs.Empty);
    }
    private void PinClicked(object sender,RoutedEventArgs e)
    {
        Stop(); int i=VertexBox.SelectedIndex-1; if(i<0) return;
        var points=(GraphParticle[])_state.Particles.Clone();
        points[i]=points[i] with { Pinned=!points[i].Pinned,VX=0,VY=0,VZ=0 };
        _state=_state with { Particles=points }; _revision++; Refresh(); SettingsChanged?.Invoke(this,EventArgs.Empty);
    }
    private void FocusClicked(object sender,RoutedEventArgs e)=>FocusRequested?.Invoke(this,EventArgs.Empty);
    private void FitClicked(object sender,RoutedEventArgs e)=>FitRequested?.Invoke(this,EventArgs.Empty);
    private void ClearSelectionClicked(object sender,RoutedEventArgs e)
    { _loading=true; VertexBox.SelectedIndex=TargetBox.SelectedIndex=0; _loading=false; Changed(sender,e); }
    private void CheckpointClicked(object sender,RoutedEventArgs e)
    {
        Stop(); NumericInput.CommitAll(this); _state=Capture();
        _state=_state with { Checkpoint=[.._state.Particles],CheckpointStep=_state.Step };
        Refresh(); SettingsChanged?.Invoke(this,EventArgs.Empty);
    }
    private void RestoreClicked(object sender,RoutedEventArgs e)
    {
        Stop(); if(_state.Checkpoint.Length==0) return;
        _state=_state with { Particles=[.._state.Checkpoint],Step=_state.CheckpointStep };
        _revision++; Refresh(); SettingsChanged?.Invoke(this,EventArgs.Empty);
    }
}
