// Lattice units dx = dt = 1. Each direction occupies one contiguous N^3 plane.
cbuffer Parameters : register(b0) { float Side, Omega, U, Scene; }
StructuredBuffer<float> F : register(t0);
StructuredBuffer<uint> Links : register(t1);
StructuredBuffer<float4> Macro : register(t2);
RWStructuredBuffer<float> Next : register(u0);
RWStructuredBuffer<uint> WallLinks : register(u1);
RWStructuredBuffer<float4> Moments : register(u2);
RWTexture3D<float4> Display : register(u3);

static const int3 C[19] = {
    int3(0,0,0),
    int3(1,0,0), int3(-1,0,0), int3(0,1,0), int3(0,-1,0), int3(0,0,1), int3(0,0,-1),
    int3(1,1,0), int3(-1,-1,0), int3(1,-1,0), int3(-1,1,0),
    int3(1,0,1), int3(-1,0,-1), int3(1,0,-1), int3(-1,0,1),
    int3(0,1,1), int3(0,-1,-1), int3(0,1,-1), int3(0,-1,1)
};

uint Index(int3 p)
{
    int n = (int)Side;
    p += (p < 0) * n - (p >= n) * n;
    return (p.z*n + p.y)*n + p.x;
}

float Equilibrium(int q, float rho, float3 v)
{
    float w = q == 0 ? 1./3. : (q <= 6 ? 1./18. : 1./36.);
    float cu = dot(C[q], v);
    return w*rho*(1 + 3*cu + 4.5*cu*cu - 1.5*dot(v,v));
}

bool Solid(int3 p)
{
    float3 d = (p+.5)/Side - float3(.32,.5,.5);
    if (Scene == 1) return length(d) < .145;
    if (Scene == 2) return length(d.xy) < .095;
    if (Scene == 3) return length(float2(d.x, length(d.yz)-.235)) < .06;
    return false;
}

[numthreads(8,4,4)]
void Initialize(uint3 id : SV_DispatchThreadID)
{
    uint i = Index(id), count = (uint)(Side*Side*Side);
    uint mask = 0;
    [unroll] for (int q = 0; q < 19; q++)
        if (Solid(int3(id)-C[q])) mask |= 1u << q;
    WallLinks[i] = mask;

    float3 v = float3(U,0,0);
    float rho = 1;
    if (Scene == 0)
    {
        float3 angle = ((id+.5)/Side-.5)*6.28318530718;
        float3 s = sin(angle), c = cos(angle);
        v = U*float3(s.x*c.y*c.z, -c.x*s.y*c.z, 0);
        float3 h = cos(2*angle);
        rho += 3*U*U*(h.x+h.y)*(h.z+2)/16;
    }
    else if (mask & 1u) v = 0;
    [unroll] for (int k = 0; k < 19; k++)
        Next[k*count+i] = Equilibrium(k,rho,v);
}

[numthreads(8,4,4)]
void Evolve(uint3 id : SV_DispatchThreadID)
{
    uint i = Index(id), count = (uint)(Side*Side*Side);
    uint mask = Links[i];
    if (mask & 1u)
    {
        [unroll] for (int k = 0; k < 19; k++) Next[k*count+i] = F[k*count+i];
        return;
    }
    // Pull streaming. At a wall reflect the opposite outgoing population at this node.
    float incoming[19];
    float rho = 0;
    float3 j = 0;
    [unroll] for (int q = 0; q < 19; q++)
    {
        uint address = q*count+Index(int3(id)-C[q]);
        if (q > 0 && (mask & (1u << q)))
            address = ((q & 1) ? q+1 : q-1)*count+i;
        float f = F[address];
        incoming[q] = f;
        rho += f;
        j += f*C[q];
    }
    float3 v = j/rho;
    // Only obstacle scenes use a reservoir. Smoothly absorb waves at both x faces.
    float edge = min((float)id.x, Side-1-id.x);
    float sponge = (Scene > 0 && Scene < 4) ? 1-smoothstep(0, .1*Side, edge) : 0;
    [unroll] for (int a = 0; a < 19; a++)
    {
        float collision = incoming[a] + Omega*(Equilibrium(a,rho,v)-incoming[a]);
        Next[a*count+i] = lerp(collision, Equilibrium(a,1,float3(U,0,0)), sponge);
    }
}

[numthreads(8,4,4)]
void Measure(uint3 id : SV_DispatchThreadID)
{
    uint i = Index(id), count = (uint)(Side*Side*Side);
    float rho = 0;
    float3 j = 0;
    [unroll] for (int q = 0; q < 19; q++)
    {
        float f = F[q*count+i];
        rho += f;
        j += f*C[q];
    }
    Moments[i] = float4(j/rho,(rho-1)/3);
}

[numthreads(8,4,4)]
void Publish(uint3 id : SV_DispatchThreadID)
{
    int3 p = id;
    uint i = Index(p);
    float3 dx = Macro[Index(p+C[1])].xyz - Macro[Index(p-C[1])].xyz;
    float3 dy = Macro[Index(p+C[3])].xyz - Macro[Index(p-C[3])].xyz;
    float3 dz = Macro[Index(p+C[5])].xyz - Macro[Index(p-C[5])].xyz;
    float3 curl = .5*float3(dy.z-dz.y, dz.x-dx.z, dx.y-dy.x);
    float4 m = Macro[i];
    Display[id] = (Links[i] & 1u) ? float4(0,0,0,1) :
        float4(length(curl)*Side/(12.5663706*U), length(m.xyz)/U, 2*m.w/(U*U), 0);
}
