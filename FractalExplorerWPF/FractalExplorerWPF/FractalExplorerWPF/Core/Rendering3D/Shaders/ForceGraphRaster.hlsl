// Bounded sphere impostors and screen-space edge quads. No scene traversal per pixel.
cbuffer GraphFrame : register(b0)
{
    float4 Resolution; // full width,height, strip offset, strip height
    float4 CameraPosition;
    float4 CameraRight;
    float4 CameraUp;
    float4 CameraForward;
    float4 Light;
    float4 Surface; // rgb material, w ambient
    float4 BackgroundTop;
    float4 BackgroundBottom;
    float4 PaletteInfo; // count, repeat, discrete, gamma
    float4 ColorInfo; // scale, offset, mode, edge opacity
    float4 Display; // line width in pixels
    float4 Palette[16];
};
StructuredBuffer<float4> Vertices : register(t0);
StructuredBuffer<float4> Edges : register(t1);
static const float Near = .0001;

float3 ToSrgb(float3 c) { return pow(max(c,0),1.0/2.2); }
float3 PaletteColor(float4 data,float3 normal,float depth,float3 world)
{
    int mode=(int)ColorInfo.z;
    if(mode==0) return Surface.rgb;
    if(mode==1) return normal*.5+.5;
    float value=mode==2 ? data.x : mode==4 ? data.z : mode==5 ? data.y : mode==7 ? world.y*.5+.5 : mode==9 ? 1-abs(dot(normal,CameraForward.xyz)) : mode==3 ? depth*.05 : .5;
    value=value*ColorInfo.x+ColorInfo.y;
    if(PaletteInfo.y<.5) value=saturate(value);
    else if(PaletteInfo.y<1.5) value=frac(value);
    else value=1-abs(1-frac(value*.5)*2);
    value=pow(saturate(value),max(PaletteInfo.w,.05));
    float slot=value*max(PaletteInfo.x-1,0);
    int a=min((int)slot,(int)PaletteInfo.x-1),b=min(a+1,(int)PaletteInfo.x-1);
    return lerp(Palette[a].rgb,Palette[b].rgb,PaletteInfo.z>.5 ? 0 : frac(slot));
}
float3 View(float3 world)
{
    float3 d=world-CameraPosition.xyz;
    return float3(dot(d,CameraRight.xyz),dot(d,CameraUp.xyz),dot(d,CameraForward.xyz));
}
float4 Clip(float3 p)
{
    float4 c=float4(p.x*CameraPosition.w*Resolution.y/Resolution.x,p.y*CameraPosition.w,p.z-Near,p.z);
    c.y=(c.y*Resolution.y+(Resolution.w-Resolution.y+2*Resolution.z)*c.w)/Resolution.w;
    return c;
}
float2 Corner(uint id)
{
    const float2 corners[6]={float2(-1,-1),float2(1,-1),float2(-1,1),float2(-1,1),float2(1,-1),float2(1,1)};
    return corners[id];
}
struct NodeOutput
{
    float4 position:SV_POSITION;
    nointerpolation float4 sphere:TEXCOORD0;
    nointerpolation float4 data:TEXCOORD1;
};
NodeOutput VSNodes(uint vertex:SV_VertexID,uint instance:SV_InstanceID)
{
    NodeOutput o;
    o.sphere=Vertices[instance*2]; o.data=Vertices[instance*2+1];
    float3 p=View(o.sphere.xyz); float r=o.sphere.w*(o.data.w<0 ? 1.7 : 1);
    float2 low=-1,high=1;
    if(p.z>r+Near)
    {
        float2 a=(p.xy-r)/(p.z-r),b=(p.xy+r)/(p.z-r),c=(p.xy-r)/(p.z+r),d=(p.xy+r)/(p.z+r);
        low=min(min(a,b),min(c,d))*CameraPosition.w;
        high=max(max(a,b),max(c,d))*CameraPosition.w;
        low.x*=Resolution.y/Resolution.x; high.x*=Resolution.y/Resolution.x;
    }
    float2 ndc=lerp(low,high,Corner(vertex)*.5+.5);
    o.position=float4(ndc.x,(ndc.y*Resolution.y+Resolution.w-Resolution.y+2*Resolution.z)/Resolution.w,0,1);
    if(p.z+r<=Near) o.position=float4(-2,-2,0,1);
    return o;
}
struct NodePixel { float4 color:SV_TARGET; float depth:SV_DEPTH; };
NodePixel PSNodes(NodeOutput input)
{
    float2 pixel=input.position.xy+float2(0,Resolution.z);
    float2 uv=(pixel-.5*Resolution.xy)/(.5*Resolution.y);
    float3 ray=normalize(CameraForward.xyz*CameraPosition.w+CameraRight.xyz*uv.x-CameraUp.xyz*uv.y);
    float3 oc=CameraPosition.xyz-input.sphere.xyz;
    float projection=dot(oc,ray);
    float3 closest=oc-ray*projection;
    float disc=input.sphere.w*input.sphere.w-dot(closest,closest);
    float distance; float3 normal; bool ring=false;
    if(disc>=0)
    {
        distance=-projection-sqrt(disc);
        if(distance<=0) distance=-projection+sqrt(disc);
        if(distance<=0) discard;
        normal=normalize(oc+ray*distance);
    }
    else
    {
        if(input.data.w>=0) discard;
        float plane=dot(input.sphere.xyz-CameraPosition.xyz,CameraForward.xyz)/dot(ray,CameraForward.xyz);
        float3 relative=CameraPosition.xyz+ray*plane-input.sphere.xyz;
        float radius=length(relative)/input.sphere.w;
        if(plane<=0 || radius<1.4 || radius>1.6) discard;
        distance=plane; normal=-CameraForward.xyz; ring=true;
    }
    float3 world=CameraPosition.xyz+ray*distance;
    float depth=dot(world-CameraPosition.xyz,CameraForward.xyz);
    if(depth<Near) discard;
    float diffuse=max(0,dot(normal,Light.xyz));
    float specular=pow(max(0,dot(normal,normalize(Light.xyz-ray))),32)*Light.w;
    float3 albedo=PaletteColor(input.data,normal,depth,world);
    float3 color=ring ? albedo : albedo*(.2+Surface.w*.25+diffuse*.7)+specular*.25;
    NodePixel output; output.color=float4(ToSrgb(color*abs(input.data.w)),1); output.depth=1-Near/depth;
    return output;
}
struct EdgeOutput { float4 position:SV_POSITION; float4 data:TEXCOORD0; float side:TEXCOORD1; nointerpolation float emphasis:TEXCOORD2; nointerpolation float width:TEXCOORD3; };
// Четвёртая компонента ребра: флаги (направление: 1 — A→B, 2 — B→A, 3 — обе стороны; 4 — граф взвешенный) + 0,9 · нормированный вес.
void DecodeEdge(float code,out int direction,out float widthScale)
{
    int flags=(int)floor(code+1e-3);
    direction=flags&3;
    widthScale=(flags&4)!=0 ? lerp(.6,2.8,saturate((code-flags)/.9)) : 1;
}
EdgeOutput VSEdges(uint vertex:SV_VertexID,uint instance:SV_InstanceID)
{
    float4 edge=Edges[instance]; int a=(int)edge.x,b=(int)edge.y;
    int direction; float widthScale; DecodeEdge(edge.w,direction,widthScale);
    float lineWidth=Display.x*widthScale;
    float3 p=View(Vertices[a*2].xyz),q=View(Vertices[b*2].xyz);
    float depthA=p.z,depthB=q.z;
    bool hidden=max(p.z,q.z)<=Near;
    if(p.z<Near && q.z>Near) p=lerp(p,q,(Near-p.z)/(q.z-p.z));
    if(q.z<Near && p.z>Near) q=lerp(q,p,(Near-q.z)/(p.z-q.z));
    p.z=max(p.z,Near); q.z=max(q.z,Near);
    float4 first=Clip(p),last=Clip(q);
    float2 delta=(last.xy/last.w-first.xy/first.w)*float2(Resolution.x,Resolution.w);
    float2 perpendicular=float2(-delta.y,delta.x)/max(length(delta),1e-6);
    EdgeOutput o;
    if(vertex>=6)
    {
        // Наконечник стрелки: треугольник в экранном пространстве перед вершиной-приёмником.
        uint k=vertex-6; bool atB=k<3; int need=atB ? 1 : 2; uint corner3=k%3;
        float4 end=atB ? last : first; float endDepth=atB ? depthB : depthA;
        float2 resolution=float2(Resolution.x,Resolution.w);
        float2 along=delta/max(length(delta),1e-6);
        if(!atB) along=-along;
        float radiusPixels=Vertices[(atB ? b : a)*2].w*.5*Resolution.y*CameraPosition.w/max(endDepth,Near);
        float2 tip=end.xy/end.w-along*(radiusPixels+2)*2/resolution;
        float2 baseCenter=tip-along*(9+2.5*lineWidth)*2/resolution;
        float2 side=float2(-along.y,along.x)*(3.5+1.2*lineWidth)*2/resolution;
        float2 ndc=corner3==0 ? tip : corner3==1 ? baseCenter+side : baseCenter-side;
        o.position=float4(ndc*end.w,end.z,end.w);
        if(hidden || (direction&need)==0 || endDepth<=Near) o.position=float4(-2,-2,0,1);
        o.data=Vertices[(atB ? b : a)*2+1]; o.side=0; o.emphasis=edge.z; o.width=1;
        return o;
    }
    float2 corner=Corner(vertex); float t=corner.x*.5+.5;
    o.position=lerp(first,last,t);
    // Include a half-pixel antialias fringe on each side. A one-pixel line centered
    // on a pixel boundary must cover both adjacent samples instead of disappearing.
    o.position.xy+=perpendicular*corner.y*(lineWidth+1)/float2(Resolution.x,Resolution.w)*o.position.w;
    if(hidden) o.position=float4(-2,-2,0,1);
    o.data=lerp(Vertices[a*2+1],Vertices[b*2+1],t); o.side=corner.y; o.emphasis=edge.z; o.width=lineWidth;
    return o;
}
float4 PSEdges(EdgeOutput input):SV_TARGET
{
    float3 color=PaletteColor(input.data,-CameraForward.xyz,0,0);
    float coverage=saturate((1-abs(input.side))*(input.width+1)*.5);
    return float4(ToSrgb(color*max(input.emphasis,.2)),ColorInfo.w*min(input.emphasis,1)*coverage);
}
float4 PSBackground(float4 position:SV_POSITION):SV_TARGET
{
    return float4(ToSrgb(lerp(BackgroundTop.rgb,BackgroundBottom.rgb,saturate((position.y+Resolution.z)/Resolution.y))),1);
}
