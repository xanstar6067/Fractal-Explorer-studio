// Reuse the raster camera, palette and graph buffers without changing the existing styles.
#include "ForceGraphRaster.hlsl"
cbuffer GlowFrame : register(b1)
{
    float4 GlowParams; // exposure, bloom strength, depth fade, curve segments
    float4 PulseParams; // cycle phase, strength, use palette, orbit distance
    float4 PostParams; // blur direction in texels, strip crop y, unused
    float4 Density; // edge gain, node gain
};
StructuredBuffer<float4> Routes : register(t2);
Texture2D<float4> Scene : register(t3);
Texture2D<float4> Bloom : register(t4);
SamplerState LinearClamp : register(s0);

float Hash(float x) { return frac(sin(x*12.9898+78.233)*43758.5453); }
float DepthLight(float depth)
{
    float relative=depth/max(PulseParams.w,.01);
    return lerp(1,rcp(1+max(relative-.25,0)*max(relative-.25,0)),GlowParams.z);
}
float3 GlowColor(float4 data,float depth,float t,float3 world)
{
    if(PulseParams.z>.5) return PaletteColor(data,-CameraForward.xyz,depth,world)*2;
    float3 cyan=float3(.015,.65,1.35), violet=float3(.65,.015,.85);
    // Cyan terminals and violet interiors make a strand readable even without group metadata.
    float center=pow(saturate(4*t*(1-t)),.45);
    return lerp(cyan,violet,center*.9);
}
struct GlowNodeOutput
{
    float4 position:SV_POSITION;
    noperspective float2 uv:TEXCOORD0;
    nointerpolation float4 data:TEXCOORD1;
    nointerpolation float depth:TEXCOORD2;
    nointerpolation float phase:TEXCOORD3;
    nointerpolation float3 world:TEXCOORD4;
};
GlowNodeOutput VSGlowNodes(uint vertex:SV_VertexID,uint instance:SV_InstanceID)
{
    GlowNodeOutput o;
    float4 node=Vertices[instance*2]; o.data=Vertices[instance*2+1]; o.world=node.xyz;
    float3 p=View(node.xyz); o.depth=p.z; o.phase=Hash(instance);
    o.position=Clip(float3(p.xy,max(p.z,Near)));
    float radius=clamp(node.w*CameraPosition.w*Resolution.y/max(p.z,Near)*(.25+.35*sqrt(o.data.x)),1.1,18);
    o.uv=Corner(vertex)*2.5;
    o.position.xy+=o.uv*radius*2/float2(Resolution.x,Resolution.w)*o.position.w;
    if(p.z<=Near) o.position=float4(-2,-2,0,1);
    return o;
}
float4 PSGlowNodes(GlowNodeOutput input):SV_TARGET
{
    float r2=dot(input.uv,input.uv);
    float light=exp(-r2*3.5)*5+exp(-r2*.75)*.22;
    if(input.data.w<0) light+=exp(-pow((sqrt(r2)-1.65)*10,2))*1.2;
    float cycle=frac(PulseParams.x+input.phase);
    light*=1+PulseParams.y*exp(-cycle*cycle*600)*1.5;
    float3 color=GlowColor(input.data,input.depth,0,input.world);
    return float4(color*light*(.65+sqrt(input.data.x)*1.8)*abs(input.data.w)*DepthLight(input.depth)*Density.y,0);
}
float3 Curve(float3 a,float3 c,float3 d,float3 b,float t)
{
    float u=1-t; return u*u*u*a+3*u*u*t*c+3*u*t*t*d+t*t*t*b;
}
struct GlowEdgeOutput
{
    float4 position:SV_POSITION;
    float4 data:TEXCOORD0;
    noperspective float side:TEXCOORD1;
    float t:TEXCOORD2;
    float depth:TEXCOORD3;
    nointerpolation float emphasis:TEXCOORD4;
    nointerpolation float phase:TEXCOORD5;
    float3 world:TEXCOORD6;
    nointerpolation float2 style:TEXCOORD7; // направление связи, ширина линии
};
GlowEdgeOutput VSGlowEdges(uint vertex:SV_VertexID,uint instance:SV_InstanceID)
{
    float4 edge=Edges[instance]; int a=(int)edge.x,b=(int)edge.y;
    int direction; float widthScale; DecodeEdge(edge.w,direction,widthScale);
    float lineWidth=Display.x*widthScale;
    float3 start=Vertices[a*2].xyz,end=Vertices[b*2].xyz;
    float3 c=Routes[instance*2].xyz,d=Routes[instance*2+1].xyz;
    float2 corner=Corner(vertex%6);
    float t0=floor(vertex/6)/GlowParams.w,t1=t0+1/GlowParams.w;
    float3 p=View(Curve(start,c,d,end,t0)),q=View(Curve(start,c,d,end,t1));
    bool hidden=max(p.z,q.z)<=Near;
    // Clip each segment before perspective division, including while flying through the graph.
    if(p.z<Near && q.z>Near) { float f=(Near-p.z)/(q.z-p.z); p=lerp(p,q,f); t0=lerp(t0,t1,f); }
    if(q.z<Near && p.z>Near) { float f=(Near-q.z)/(p.z-q.z); q=lerp(q,p,f); t1=lerp(t1,t0,f); }
    float t=lerp(t0,t1,corner.x*.5+.5);
    float3 projected=lerp(p,q,corner.x*.5+.5); projected.z=max(projected.z,Near);
    float3 tangent=View(Curve(start,c,d,end,min(1,t+.001)))-View(Curve(start,c,d,end,max(0,t-.001)));
    float2 delta=tangent.xy*projected.z-projected.xy*tangent.z;
    float2 perpendicular=float2(-delta.y,delta.x)/max(length(delta),1e-8);
    GlowEdgeOutput o;
    o.position=Clip(projected);
    o.position.xy+=perpendicular*corner.y*(lineWidth+1)/float2(Resolution.x,Resolution.w)*o.position.w;
    if(hidden) o.position=float4(-2,-2,0,1);
    o.style=float2(direction,lineWidth);
    o.data=lerp(Vertices[a*2+1],Vertices[b*2+1],t); o.side=corner.y;
    o.t=t; o.depth=projected.z; o.emphasis=edge.z; o.phase=Hash(a);
    o.world=CameraPosition.xyz+CameraRight.xyz*projected.x+CameraUp.xyz*projected.y+CameraForward.xyz*projected.z;
    return o;
}
float4 PSGlowEdges(GlowEdgeOutput input):SV_TARGET
{
    float coverage=saturate((1-abs(input.side))*(input.style.y+1)*.5);
    float pulsePosition=frac(PulseParams.x+input.phase);
    // Направленная связь: импульс бежит от начала к концу и ярче у конца; для связи в обе стороны бегут два импульса.
    int direction=(int)input.style.x;
    float forward=exp(-pow((input.t-pulsePosition)*32,2)),backward=exp(-pow(((1-input.t)-pulsePosition)*32,2));
    float pulse=direction==2 ? backward : direction==3 ? max(forward,backward) : forward;
    float head=direction==1 ? input.t : direction==2 ? 1-input.t : 0;
    float3 color=GlowColor(input.data,input.depth,input.t,input.world);
    color=lerp(color,float3(.12,1.1,1.7),pulse*.6*saturate(PulseParams.y));
    float energy=(.24+PulseParams.y*pulse*2)*(1+.9*head*head)*ColorInfo.w*input.emphasis*coverage*Density.x;
    return float4(color*energy*DepthLight(input.depth),0);
}
float4 PSGlowDownsample(float4 position:SV_POSITION):SV_TARGET
{
    uint width,height; Scene.GetDimensions(width,height);
    float2 uv=position.xy/float2((width+3)/4,height/4),step=1/float2(width,height);
    float3 c=(Scene.SampleLevel(LinearClamp,uv+float2(step.x,step.y),0).rgb+Scene.SampleLevel(LinearClamp,uv+float2(step.x,-step.y),0).rgb+
        Scene.SampleLevel(LinearClamp,uv+float2(-step.x,step.y),0).rgb+Scene.SampleLevel(LinearClamp,uv-step,0).rgb)*.25;
    c=min(c,60000);
    float peak=max(c.r,max(c.g,c.b));
    return float4(c*max(peak-.3,0)/max(peak,.0001),0);
}
float4 PSGlowBlur(float4 position:SV_POSITION):SV_TARGET
{
    uint width,height; Bloom.GetDimensions(width,height);
    float2 uv=position.xy/float2(width,height),step=PostParams.xy/float2(width,height);
    float3 c=Bloom.SampleLevel(LinearClamp,uv,0).rgb*.227027;
    c+=(Bloom.SampleLevel(LinearClamp,uv+step*1.384615,0).rgb+Bloom.SampleLevel(LinearClamp,uv-step*1.384615,0).rgb)*.316216;
    c+=(Bloom.SampleLevel(LinearClamp,uv+step*3.230769,0).rgb+Bloom.SampleLevel(LinearClamp,uv-step*3.230769,0).rgb)*.070270;
    return float4(min(c,60000),0);
}
float4 PSGlowComposite(float4 position:SV_POSITION):SV_TARGET
{
    uint width,height; Scene.GetDimensions(width,height);
    float2 pixel=position.xy+float2(0,PostParams.z),uv=pixel/float2(width,height);
    float3 c=Scene.SampleLevel(LinearClamp,uv,0).rgb+GlowParams.y*Bloom.SampleLevel(LinearClamp,uv,0).rgb;
    // Preserve HDR detail until this final exposure/tone-map pass; output is ordinary SDR.
    c=min(c,60000)*GlowParams.x;
    // Scale RGB together: compress brightness without bleaching dense cyan/violet regions white.
    c=c/(1+max(c.r,max(c.g,c.b)));
    float2 screen=float2(position.x,pixel.y+Resolution.z)/Resolution.xy;
    float vignette=saturate(1-dot(screen-.5,screen-.5)*.8);
    float3 background=lerp(BackgroundTop.rgb,BackgroundBottom.rgb,saturate(screen.y))*.08;
    return float4(ToSrgb(c*vignette+background),1);
}
