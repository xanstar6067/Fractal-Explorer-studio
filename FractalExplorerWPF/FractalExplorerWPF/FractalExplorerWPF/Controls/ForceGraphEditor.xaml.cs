using System.Globalization;
using System.Diagnostics;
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
    private bool _loading=true, _busy;
    private readonly Stopwatch _clock=new();
    private double _pendingSeconds;
    private double _stepMilliseconds=1;
    private bool _clockDriverActive;
    private long _lastUiRefresh;
    private CancellationTokenSource? _workCancellation;
    private int _revision;
    private readonly DispatcherTimer _timer=new() { Interval=TimeSpan.FromMilliseconds(8) };
    public event EventHandler? SettingsChanged;
    public event EventHandler? FitRequested;
    public event EventHandler? FocusRequested;
    /// <summary>Пользователь выбрал показатель цвета: окно переключает источник цвета на «Показатель вершины».</summary>
    public event EventHandler? ColorMetricChanged;
    public bool IsPlaying => _timer.IsEnabled;
    public bool IsBusy => _busy;
    public int DraggedVertex { get; set; } = -1;
    internal ForceGraphSettings DisplayedOrCurrent => _displayed ?? Capture();
    public bool IsVisualPlaying => _state.RenderStyle==GraphRenderStyle.Glow && _state.AnimateGlow && _state.PulseStrength>0;
    private Slider[] Sliders => [AttractionSlider,RepulsionSlider,CenteringSlider,DampingSlider,LengthSlider,VertexRadiusSlider,EdgeRadiusSlider,ThetaSlider,EdgeOpacitySlider,LineWidthSlider,CurveSlider,BundleSlider,ExposureSlider,BloomSlider,DepthFadeSlider,PulseSpeedSlider,PulseStrengthSlider];
    private TextBox[] Boxes => [AttractionBox,RepulsionBox,CenteringBox,DampingBox,LengthBox,VertexRadiusBox,EdgeRadiusBox,ThetaBox,EdgeOpacityBox,LineWidthBox,CurveBox,BundleBox,ExposureBox,BloomBox,DepthFadeBox,PulseSpeedBox,PulseStrengthBox];

    public ForceGraphEditor()
    {
        InitializeComponent();
        GraphBox.ItemsSource=Enum.GetValues<KnownGraphKind>().Select(KnownGraphs.ChoiceName).ToArray();
        SolverBox.ItemsSource=new[]{"Автоматически (Barnes–Hut от 257 вершин)","Точный перебор пар","Barnes–Hut"};
        RenderStyleBox.ItemsSource=new[]{"Быстрый · сферы и линии","Объёмный · сферы и трубки","Сияющая сеть · волокна и импульсы"};
        RoutingBox.ItemsSource=new[]{"Прямые связи","Плавные дуги","Пучки у узлов","Пространственные пучки"};
        AlgorithmBox.ItemsSource=new[]{"Пружины и отталкивание","ForceAtlas2"};
        LayoutBox.ItemsSource=new[]{"Случайное (seed)","Спектральное","Круговое"};
        ColorMetricBox.ItemsSource=Enum.GetValues<GraphMetric>().Select(GraphMetricNames.Name).ToArray();
        SizeMetricBox.ItemsSource=new[]{"Одинаковый"}.Concat(Enum.GetValues<GraphMetric>().Where(m=>m is not (GraphMetric.Community or GraphMetric.Component)).Select(GraphMetricNames.Name)).ToArray();
        Load(new());
        string[] names=["Притяжение","Отталкивание","Притяжение к центру","Затухание","Длина связи","Радиус вершины","Радиус ребра","Точность Barnes–Hut","Непрозрачность связей","Толщина линии","Изгиб связей","Стягивание в пучки","Яркость сети","Мягкое свечение","Приглушение по глубине","Скорость импульсов","Яркость импульсов"];
        var boxes=Boxes; var sliders=Sliders;
        for(int i=0;i<boxes.Length;i++)
        {
            int field=i;
            NumericInput.Real(this,boxes[i],names[i],sliders[i].Minimum,sliders[i].Maximum,
                active:()=>field>=10 ? RenderStyleBox.SelectedIndex==2 && (field!=10 || RoutingBox.SelectedIndex!=0) && (field!=11 || RoutingBox.SelectedIndex>=2) :
                    field==6 ? RenderStyleBox.SelectedIndex==1 : field>=8 ? RenderStyleBox.SelectedIndex!=1 : field!=7 || SolverBox.SelectedIndex!=1,clampOverflow:true);
            NumericInput.LinkSlider(boxes[i],sliders[i]);
        }
        NumericInput.Real(this,EdgeWeightBox,"Вес связи",CustomGraphDocument.MinimumWeight,CustomGraphDocument.MaximumWeight,active:()=>CanEditTopology);
        NumericInput.Integer(this,SizeBox,"Число вершин",100,10000,active:()=>KnownGraphs.IsScalable((KnownGraphKind)Math.Max(0,GraphBox.SelectedIndex)));
        NumericInput.Integer(this,SeedBox,"Seed",int.MinValue,int.MaxValue);
        NumericInput.Integer(this,NeighborhoodBox,"Окружение",0,10);
        NumericInput.Integer(this,VertexGroupBox,"Группа вершины",0,255,active:()=>_state.Graph==KnownGraphKind.Custom && VertexBox.SelectedIndex>0);
        InitializeGenerators(); InitializeProcedures(); InitializeMarking(); InitializeTabs();
        _timer.Tick+=async (_,_)=>
        {
            double elapsed=_clock.Elapsed.TotalSeconds; _clock.Restart();
            if(Window.GetWindow(this)?.IsVisible!=true) { _pendingSeconds=0; return; }
            await AdvanceElapsedAsync(elapsed);
        };
        Unloaded+=(_,_)=>Stop();
    }
    public ForceGraphSettings Capture()
    {
        NumericInput.Prepare(this);
        var a=Sliders.Select(s=>s.Value).ToArray();
        var s=_state with { Revision=_revision, Solver=(GraphForceSolver)Math.Max(0,SolverBox.SelectedIndex), RenderStyle=(GraphRenderStyle)Math.Max(0,RenderStyleBox.SelectedIndex),
            Algorithm=(GraphLayoutAlgorithm)Math.Max(0,AlgorithmBox.SelectedIndex),InitialLayout=(GraphInitialLayout)Math.Max(0,LayoutBox.SelectedIndex),
            LinLog=LinLogCheck.IsChecked==true,DissuadeHubs=DissuadeCheck.IsChecked==true,
            ColorMetric=(GraphMetric)Math.Max(0,ColorMetricBox.SelectedIndex),SizeMetric=SizeMetricBox.SelectedIndex>0 ? (GraphMetric)(SizeMetricBox.SelectedIndex-1) : null,
            Theta=a[7],EdgeOpacity=a[8],LineWidth=a[9],Seed=int.Parse(SeedBox.Text,CultureInfo.InvariantCulture),
            EdgeRouting=(GraphEdgeRouting)Math.Max(0,RoutingBox.SelectedIndex),CurveStrength=a[10],BundleStrength=a[11],
            GlowExposure=a[12],GlowBloom=a[13],DepthFade=a[14],PulseSpeed=a[15],PulseStrength=a[16],
            GlowUsePalette=GlowPaletteCheck.IsChecked==true,GlowAutoExposure=AutoExposureCheck.IsChecked==true,AnimateGlow=AnimateGlowCheck.IsChecked==true,
            Attraction=a[0],Repulsion=a[1],Centering=a[2],Damping=a[3],Length=a[4],VertexRadius=a[5],EdgeRadius=a[6],
            Selected=Math.Max(0,VertexBox.SelectedIndex)-1,PathTarget=Math.Max(0,TargetBox.SelectedIndex)-1,
            Neighborhood=int.Parse(NeighborhoodBox.Text,CultureInfo.InvariantCulture) };
        s.Validate(); return s;
    }
    public void Load(ForceGraphSettings s) => LoadCore(s, false);
    private void LoadCore(ForceGraphSettings s, bool preserveHistory)
    {
        s.Validate(); _timer.Stop(); _clock.Reset(); _pendingSeconds=0; _stepMilliseconds=1; _revision++; _workCancellation?.Cancel(); _displayed=null;
        _layoutSamples.Clear();
        int oldTarget=EdgeTargetBox.SelectedIndex-1;
        int targetId=preserveHistory && oldTarget>=0 && oldTarget<_state.Particles.Length ?
            _state.CustomGraph?.Vertices[oldTarget].Id ?? oldTarget : -1;
        bool wasCustom=CanEditTopology;
        DraggedVertex=-1;
        if(!preserveHistory) { _undo.Clear(); _redo.Clear(); }
        _state=s.Particles.Length==0 ? ForceGraphSimulation.Initialize(s) : s.DeepClone();
        _loading=true;
        try
        {
            GraphBox.SelectedIndex=(int)s.Graph;
            SizeBox.Text=s.NodeCount.ToString(CultureInfo.InvariantCulture);
            SolverBox.SelectedIndex=(int)s.Solver; RenderStyleBox.SelectedIndex=(int)s.RenderStyle;
            AlgorithmBox.SelectedIndex=(int)s.Algorithm; LayoutBox.SelectedIndex=(int)s.InitialLayout; LinLogCheck.IsChecked=s.LinLog; DissuadeCheck.IsChecked=s.DissuadeHubs;
            ColorMetricBox.SelectedIndex=(int)s.ColorMetric; SizeMetricBox.SelectedIndex=s.SizeMetric is { } size ? (int)size+1 : 0;
            RoutingBox.SelectedIndex=(int)s.EdgeRouting; GlowPaletteCheck.IsChecked=s.GlowUsePalette; AutoExposureCheck.IsChecked=s.GlowAutoExposure; AnimateGlowCheck.IsChecked=s.AnimateGlow;
            SeedBox.Text=s.Seed.ToString(CultureInfo.InvariantCulture); NeighborhoodBox.Text=s.Neighborhood.ToString(CultureInfo.InvariantCulture);
            double[] values=[s.Attraction,s.Repulsion,s.Centering,s.Damping,s.Length,s.VertexRadius,s.EdgeRadius,s.Theta,s.EdgeOpacity,s.LineWidth,s.CurveStrength,s.BundleStrength,s.GlowExposure,s.GlowBloom,s.DepthFade,s.PulseSpeed,s.PulseStrength];
            var boxes=Boxes; var sliders=Sliders;
            for(int i=0;i<values.Length;i++) { sliders[i].Value=values[i]; boxes[i].Text=values[i].ToString("R",CultureInfo.InvariantCulture); }
            var graph=KnownGraphs.Get(_state);
            string[] vertices=new[]{"—"}.Concat(Enumerable.Range(0,graph.Count).Select(graph.VertexLabel)).ToArray();
            VertexBox.ItemsSource=vertices; TargetBox.ItemsSource=vertices; EdgeTargetBox.ItemsSource=vertices;
            int targetIndex=graph.Ids.Length==0 ? targetId<graph.Count ? targetId : -1 : Array.IndexOf(graph.Ids,targetId);
            EdgeTargetBox.SelectedIndex=targetIndex+1;
            VertexBox.SelectedIndex=s.Selected+1; TargetBox.SelectedIndex=s.PathTarget+1;
            GraphNameBox.Text=_state.CustomGraph?.Name ?? ""; DirectedCheck.IsChecked=_state.CustomGraph?.Directed==true;
            if(!preserveHistory || wasCustom!=CanEditTopology) TopologyExpander.IsExpanded=CanEditTopology;
            _editingVertex=int.MinValue;
            ErrorText.Text="";
            GraphFileInfo.Visibility=Visibility.Collapsed;
        }
        finally { _loading=false; }
        Refresh();
    }
    private void Refresh()
    {
        var graph=KnownGraphs.Get(_state);
        int links=graph.Directed ? graph.Arcs.To.Sum(t=>t.Length) : graph.Edges.Length;
        GraphInfo.Text=$"{graph.Count} вершин · {links} {(graph.Directed ? "дуг" : "рёбер")} · {(graph.Directed ? "ориентированный" : "неориентированный")}{(graph.Weighted ? " · взвешенный" : "")}";
        Description.Text=graph.Description;
        SizePanel.Visibility=KnownGraphs.IsScalable(_state.Graph) ? Visibility.Visible : Visibility.Collapsed;
        RefreshTopologyEditor();
        bool fast=_state.RenderStyle!=GraphRenderStyle.Solid;
        bool glow=_state.RenderStyle==GraphRenderStyle.Glow;
        GlowPanel.Visibility=glow ? Visibility.Visible : Visibility.Collapsed;
        CurveSlider.IsEnabled=CurveBox.IsEnabled=glow && _state.EdgeRouting!=GraphEdgeRouting.Straight;
        BundleSlider.IsEnabled=BundleBox.IsEnabled=glow && _state.EdgeRouting>=GraphEdgeRouting.HubBundles;
        RoutingInfo.Text=_state.EdgeRouting switch {
            GraphEdgeRouting.Straight=>"Прямые линии между вершинами.",
            GraphEdgeRouting.Curves=>"Отдельные плавные дуги без объединения в пучки.",
            GraphEdgeRouting.HubBundles=>"Связи выходят из узла в общем направлении и раскрываются веером.",
            _=>"Соседние связи похожего направления и длины стягиваются в общие пучки. Положение пучков не зависит от камеры." };
        EdgeRadiusBox.IsEnabled=EdgeRadiusSlider.IsEnabled=!fast;
        EdgeOpacityBox.IsEnabled=EdgeOpacitySlider.IsEnabled=LineWidthBox.IsEnabled=LineWidthSlider.IsEnabled=fast;
        ThetaBox.IsEnabled=ThetaSlider.IsEnabled=_state.Solver!=GraphForceSolver.Exact;
        bool atlas=_state.Algorithm==GraphLayoutAlgorithm.ForceAtlas2;
        AtlasPanel.Visibility=atlas ? Visibility.Visible : Visibility.Collapsed;
                AlgorithmInfo.Text=atlas ? "ForceAtlas2: отталкивание ∝ (степень+1)·(степень+1) / d, притяжение ∝ d, постоянная гравитация, масса вершины — степень+1. Силы нормированы на размер сети; «Желаемая длина связи» задаёт масштаб." : "Пружины длины L, отталкивание ∝ 1/d², линейное притяжение к центру.";
        LayoutInfo.Text=_state.InitialLayout switch {
            GraphInitialLayout.Spectral=>"Собственные векторы лапласиана: симметричные графы получают симметричную форму. Для крупных сетей — приближённо.",
            GraphInitialLayout.Circular=>"Вершины по окружности в порядке номеров.",
            _=>"Случайные точки по seed; малые графы сначала укладываются подготовительными шагами." };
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
            VertexInfo.Text=$"Вершина {graph.VertexLabel(selected)} · степень {graph.Neighbors[selected].Length}\nСоседи: {string.Join(", ",graph.Neighbors[selected].Take(32).Select(i=>graph.Ids.Length==0 ? i : graph.Ids[i]))+(graph.Neighbors[selected].Length>32 ? "…" : "")}\n({p.X:G5}; {p.Y:G5}; {p.Z:G5}) · {(p.Pinned ? "закреплена" : "свободна")}";
            PinButton.Content=p.Pinned ? "Освободить" : "Закрепить";
        }
        else VertexInfo.Text="Выберите вершину мышью или по номеру.";
        int target=TargetBox.SelectedIndex-1;
        int[] path=graph.ShortestPath(selected,target);
        PathInfo.Text=selected<0 || target<0 ? "Выберите две вершины для поиска пути." : path.Length==0 ? "Путь отсутствует." : $"Длина: {path.Length-1}\n{string.Join(" → ",path.Take(64).Select(i=>graph.Ids.Length==0 ? i : graph.Ids[i]))+(path.Length>64 ? "…" : "")}";
        RestoreButton.IsEnabled=_state.Checkpoint.Length>0;
        RefreshAnalysis(graph,selected); RefreshProcedure(graph); RefreshMarking(graph,selected);
    }
    private void Changed(object sender,RoutedEventArgs e)
    {
        if(_loading) return;
        _revision++; _workCancellation?.Cancel();
        try
        {
            var previous=_state.ColorMetric; _state=Capture(); ErrorText.Text=""; Refresh();
            if(previous!=_state.ColorMetric) ColorMetricChanged?.Invoke(this,EventArgs.Empty);
            SettingsChanged?.Invoke(this,EventArgs.Empty);
        }
        catch(Exception ex) when(ex is ArgumentException or FormatException or InvalidOperationException) { ErrorText.Text=ex.Message; }
    }
    private void SelectionChanged(object sender,SelectionChangedEventArgs e)=>Changed(sender,e);
    private void AlgorithmChanged(object sender,SelectionChangedEventArgs e)
    {
        if(_loading) return;
        Stop(); NumericInput.CommitAll(this);
        try
        {
            // Силы двух моделей несоизмеримы: смена алгоритма ставит рекомендуемые значения, положения остаются.
            var preset=GraphLayouts.Recommended((GraphLayoutAlgorithm)Math.Max(0,AlgorithmBox.SelectedIndex));
            var s=Capture() with { Attraction=preset.Attraction,Repulsion=preset.Repulsion,Centering=preset.Centering,Damping=preset.Damping,Length=preset.Length };
            LoadCore(s,true); SettingsChanged?.Invoke(this,EventArgs.Empty);
        }
        catch(Exception ex) when(ex is ArgumentException or FormatException or InvalidOperationException) { ErrorText.Text=ex.Message; }
    }
    private void LayoutChanged(object sender,SelectionChangedEventArgs e)
    { if(!_loading) ResetClicked(sender,e); }
    private void GlowClicked(object sender,RoutedEventArgs e)
    {
        RenderStyleBox.SelectedIndex=(int)GraphRenderStyle.Glow;
        DisplayExpander.IsExpanded=true;
        Dispatcher.BeginInvoke(()=>RenderStyleBox.BringIntoView(),DispatcherPriority.Loaded);
    }
    internal bool AdvanceVisualTime(double elapsed)
    {
        if(!IsVisualPlaying || !double.IsFinite(elapsed) || elapsed<=0) return false;
        _state=_state with { GlowTime=(_state.GlowTime+Math.Min(elapsed,.1))%1e12 };
        return true; // Render phase only: no force steps, revision changes or GPU geometry uploads.
    }
    public void StopAll()
    {
        Stop(); StopProcedure();
        _loading=true;
        try { AnimateGlowCheck.IsChecked=false; }
        finally { _loading=false; }
        _state=_state with { AnimateGlow=false,GlowTime=_displayed?.GlowTime ?? _state.GlowTime };
        _revision++;
    }
    private void GraphChanged(object sender,SelectionChangedEventArgs e)
    { if(!_loading) RebuildGraph(); }
    private void RebuildGraph()
    {
        if(_loading || GraphBox.SelectedIndex<0) return;
        int kind=GraphBox.SelectedIndex;
        EditGraph(s=>(KnownGraphKind)kind==KnownGraphKind.Custom ? GraphEditing.New(s) : ForceGraphSimulation.Initialize(s with {
            Graph=(KnownGraphKind)kind,CustomGraph=null,NodeCount=KnownGraphs.IsScalable((KnownGraphKind)kind) ? int.Parse(SizeBox.Text,CultureInfo.InvariantCulture) : s.NodeCount,
            Particles=[],Checkpoint=[],Selected=-1,PathTarget=-1,Marked=[],Step=0,CheckpointStep=0 }),fit:true);
    }
    private void SizeClicked(object sender,RoutedEventArgs e)=>RebuildGraph();
    internal async Task AdvanceElapsedAsync(double elapsed)
    {
        if(!IsPlaying) return;
        _pendingSeconds=Math.Min(.25,_pendingSeconds+Math.Max(0,elapsed));
        if(_busy || _clockDriverActive) return;
        _clockDriverActive=true;
        try
        {
            // Timer ticks accumulate time while this driver awaits the worker. Continue
            // directly when there is pending work, without another timer-sized gap.
            while(IsPlaying)
            {
                int budget=Math.Clamp((int)(12/Math.Max(.1,_stepMilliseconds)),1,12);
                int steps=Math.Min(budget,(int)Math.Floor(_pendingSeconds*ForceGraphSimulation.StepsPerSecond+1e-9));
                if(steps<=0) break;
                _pendingSeconds=Math.Max(0,_pendingSeconds-steps/(double)ForceGraphSimulation.StepsPerSecond);
                await AdvanceAsync(steps);
            }
        }
        finally { _clockDriverActive=false; }
    }
    private void PlayClicked(object sender,RoutedEventArgs e)
    {
        NumericInput.CommitAll(this);
        if(IsPlaying) Stop(); else { _state=Capture(); _pendingSeconds=0; _clock.Restart(); _timer.Start(); Refresh(); }
        SettingsChanged?.Invoke(this,EventArgs.Empty);
    }
    private async void StepClicked(object sender,RoutedEventArgs e)
    { NumericInput.CommitAll(this); await AdvanceAsync(1); }
    internal async Task AdvanceAsync(int steps)
    {
        if(_busy) return;
        _busy=true; int revision=_revision;
        using var cancellation=new CancellationTokenSource(); _workCancellation=cancellation;
        try
        {
            var s=Capture(); int dragged=DraggedVertex;
            var input=s;
            // Перетаскивая вершину группы, держим всю группу: она неподвижна для сил, как одна вершина.
            int[] held=dragged<0 ? [] : Array.BinarySearch(s.Marked,dragged)>=0 ? s.Marked : [dragged];
            if(held.Length>0)
            {
                var particles=(GraphParticle[])s.Particles.Clone();
                foreach(int i in held) particles[i]=particles[i] with { Pinned=true,VX=0,VY=0,VZ=0 };
                input=s with { Particles=particles };
            }
            var watch=Stopwatch.StartNew();
            var next=await Task.Run(()=>ForceGraphSimulation.Advance(input,steps,cancellation.Token));
            _stepMilliseconds=watch.Elapsed.TotalMilliseconds/Math.Max(1,steps);
            foreach(int i in held) next.Particles[i]=next.Particles[i] with { Pinned=s.Particles[i].Pinned };
            if(revision!=_revision) return;
            _state=next with { GlowTime=_state.GlowTime };
            if (IsPlaying) PublishLayout(s, _state);
            if(!IsPlaying || Environment.TickCount64-_lastUiRefresh>=120) { Refresh(); _lastUiRefresh=Environment.TickCount64; }
            SettingsChanged?.Invoke(this,EventArgs.Empty);
            if(IsPlaying && next.Step>120 && ForceGraphSimulation.MaximumSpeed(next)<.0005) Stop();
        }
        catch(OperationCanceledException) { }
        catch(Exception ex) { ShowError(ex.Message); }
        finally { _workCancellation=null; _busy=false; if(!IsPlaying) Refresh(); }
    }
    public void Stop()
    {
        bool playing=IsPlaying; _timer.Stop(); _clock.Reset(); _pendingSeconds=0; _revision++; _workCancellation?.Cancel();
        _layoutSamples.Clear();
        if(playing && _displayed is { } d && d.Graph==_state.Graph && d.Flat==_state.Flat &&
            d.Particles.Length==_state.Particles.Length)
            _state=_state with { Particles=[..d.Particles],Step=d.Step };
        Refresh();
    }
    public bool IsCurrentFrame(ForceGraphSettings s)
    => s.Revision==_revision;
    public void OnFrameDisplayed(ForceGraphSettings s) { _displayed=s; }
    public void ShowError(string message) { StopAll(); ErrorText.Text=message; }
    private void ResetClicked(object sender,RoutedEventArgs e)
    {
        Stop(); NumericInput.CommitAll(this); LoadCore(ForceGraphSimulation.Initialize(Capture()),true);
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
        _state=_state with { Particles=points }; _revision++; _workCancellation?.Cancel(); Refresh(); SettingsChanged?.Invoke(this,EventArgs.Empty);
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
