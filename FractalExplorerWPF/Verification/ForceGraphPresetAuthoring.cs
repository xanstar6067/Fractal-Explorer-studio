using System.IO;
using System.IO.Compression;
using System.Numerics;
using System.Text.Json;
using FractalExplorerWPF.Core.Graphs;
using FractalExplorerWPF.Core.Rendering3D;
using FractalExplorerWPF.Infrastructure;
using FractalExplorerWPF.Models;
using Color=System.Windows.Media.Color;

internal static partial class Program
{
    // Explicit authoring command only. The application loads the resulting embedded snapshots,
    // never runs these long layouts while opening a window or the save manager.
    private static async Task AuthorGraphPresetsAsync(string destination,string output)
    {
        Directory.CreateDirectory(destination); Directory.CreateDirectory(output);
        AppPaths.OverrideDataRoot(Path.Combine(output,"Data",Guid.NewGuid().ToString("N")));
        using var renderer=new Fractal3DRenderer();
        foreach(var slug in new[]{"clouds","fans","facebook"})
        {
            Console.WriteLine($"Preparing showcase {slug}…");
            var state=await Task.Run(()=>BuildGraphShowcase(slug)); state.ForceGraph.Validate();
            var options=JsonOptionsFactory.Create(); options.WriteIndented=false;
            using(var file=File.Create(Path.Combine(destination,slug+".json.gz")))
            using(var zip=new GZipStream(file,CompressionLevel.SmallestSize)) JsonSerializer.Serialize(zip,state,options);
            var image=await renderer.RenderAsync(state,1280,900,null,CancellationToken.None);
            WriteLSystemPng(Path.Combine(output,slug+".png"),image);
            Console.WriteLine($"Prepared {state.SaveName}: {state.ForceGraph.Particles.Length} nodes, step {state.ForceGraph.Step}, max speed {ForceGraphSimulation.MaximumSpeed(state.ForceGraph):G3}.");
        }
    }
    private static Fractal3DState BuildGraphShowcase(string slug)
    {
        var state=Fractal3DCatalog.CreateDefaultState(Fractal3DKind.ForceGraph);
        state.FieldOfView=42; state.BackgroundTop=state.BackgroundBottom=Color.FromRgb(1,2,7);
        state.CameraYaw=0; state.CameraPitch=10; state.CameraRoll=0;
        state.ColorScale=1; state.ColorOffset=0; state.ColorRepeat=Fractal3DColorRepeat.Clamp;
        if(slug=="clouds")
        {
            state.SaveName="Облака · четыре созвездия";
            state.ForceGraph=ForceGraphSimulation.Advance(ForceGraphSimulation.Initialize(new() {
                Graph=KnownGraphKind.Communities,NodeCount=2400,Seed=42,Attraction=1,Repulsion=.05,Centering=.018,Damping=5,Length=.5,
                RenderStyle=GraphRenderStyle.Glow,EdgeRouting=GraphEdgeRouting.Straight,VertexRadius=.018,LineWidth=.5,
                EdgeOpacity=.09,GlowExposure=1.1,GlowBloom=.22,GlowUsePalette=true,DepthFade=.45,PulseStrength=.35,AnimateGlow=false }),1800);
            state.ColoringMode=Fractal3DColoringMode.CrossTrap;
            state.Palette=new() { Name="Четыре созвездия",Colors=[Color.FromRgb(65,205,255),Color.FromRgb(255,142,85),Color.FromRgb(205,105,255),Color.FromRgb(120,235,172)] };
        }
        else if(slug=="fans")
        {
            state.SaveName="Волокна · неоновые веера"; state.CameraPitch=5;
            state.ForceGraph=BuildGraphFans();
        }
        else
        {
            state.SaveName="Facebook · социальная туманность"; state.CameraYaw=25; state.CameraPitch=12;
            state.ForceGraph=ForceGraphSimulation.Advance(ForceGraphSimulation.Initialize(new() {
                Graph=KnownGraphKind.Facebook,Seed=17,Attraction=.85,Repulsion=.08,Centering=.018,Damping=5,Length=.4,
                RenderStyle=GraphRenderStyle.Glow,EdgeRouting=GraphEdgeRouting.Straight,VertexRadius=.013,LineWidth=.5,
                EdgeOpacity=.045,GlowExposure=1.15,GlowBloom=.18,GlowUsePalette=true,DepthFade=.6,PulseStrength=.3,AnimateGlow=false }),1800);
            state.ColoringMode=Fractal3DColoringMode.OrbitTrap;
            state.ColorScale=3; state.Palette=new() { Name="Социальная туманность",Colors=[Color.FromRgb(36,180,255),Color.FromRgb(170,105,255),Color.FromRgb(255,130,165),Color.FromRgb(255,222,160)] };
        }
        state.ForceGraph=state.ForceGraph with { Checkpoint=[..state.ForceGraph.Particles],CheckpointStep=state.ForceGraph.Step };
        FitGraphShowcase(state);
        return state;
    }
    private static ForceGraphSettings BuildGraphFans()
    {
        const int hubs=6,leaves=280;
        Vector3[] anchors=[new(-6,-1.7f,0),new(-3.8f,-3.3f,.6f),new(-.8f,-4.5f,-.2f),new(2,-1.5f,.3f),new(4.5f,-4,-.5f),new(7,-1.5f,0)];
        var random=new Random(73); var particles=new List<GraphParticle>(); var vertices=new List<GraphVertex>();
        var edges=new HashSet<(int A,int B)>();
        void Edge(int a,int b) { if(a!=b) edges.Add((Math.Min(a,b),Math.Max(a,b))); }
        float Normal() => (float)(Math.Sqrt(-2*Math.Log(Math.Max(1e-8,random.NextDouble())))*Math.Cos(2*Math.PI*random.NextDouble()));
        for(int i=0;i<hubs;i++) { particles.Add(GraphParticle.At(anchors[i],pinned:true)); vertices.Add(new(i,$"Узел {i+1}",i)); }
        for(int i=0;i<hubs;i++)
        {
            for(int j=0;j<leaves;j++)
            {
                int id=particles.Count;
                float x=(i-2.5f)*2.1f+Normal()*1.25f,y=2.2f+Normal()*1.1f,z=Normal()*.75f;
                particles.Add(GraphParticle.At(new(x,y,z))); vertices.Add(new(id,$"Волокно {i+1} · {j+1}",i)); Edge(i,id);
                if(j%7==0) Edge((i+2)%hubs,id);
            }
            Edge(i,(i+1)%hubs); Edge(i,(i+3)%hubs);
        }
        return new() { Graph=KnownGraphKind.Custom,CustomGraph=new() { Name="Нейронные веера",NextId=vertices.Count,Vertices=[..vertices],
                Edges=edges.OrderBy(e=>e.A).ThenBy(e=>e.B).Select(e=>new GraphConnection(e.A,e.B)).ToArray() },
            Particles=[..particles],RenderStyle=GraphRenderStyle.Glow,EdgeRouting=GraphEdgeRouting.HubBundles,
            CurveStrength=.8,BundleStrength=.9,VertexRadius=.014,EdgeOpacity=.32,LineWidth=.6,
            GlowExposure=1.35,GlowBloom=.5,DepthFade=.4,PulseStrength=.65,PulseSpeed=.18,AnimateGlow=false,GlowTime=1.7 };
    }
    private static void FitGraphShowcase(Fractal3DState state)
    {
        Vector3 lo=new(float.MaxValue),hi=new(float.MinValue);
        foreach(var p in state.ForceGraph.Particles) { lo=Vector3.Min(lo,p.Position); hi=Vector3.Max(hi,p.Position); }
        Vector3 center=(lo+hi)*.5f;
        state.TargetX=center.X; state.TargetY=center.Y; state.TargetZ=center.Z;
        var pose=Fractal3DCamera.Pose(state); double scale=1/Math.Tan(state.FieldOfView*Math.PI/360)/.86,distance=.3;
        foreach(var p in state.ForceGraph.Particles)
        {
            Vector3 d=p.Position-center;
            double z=Vector3.Dot(d,pose.Forward);
            distance=Math.Max(distance,Math.Max((Math.Abs(Vector3.Dot(d,pose.Right))+.1)*scale/(4d/3),(Math.Abs(Vector3.Dot(d,pose.Up))+.1)*scale)-z);
            distance=Math.Max(distance,.2-z);
        }
        state.CameraDistance=distance;
    }
}
