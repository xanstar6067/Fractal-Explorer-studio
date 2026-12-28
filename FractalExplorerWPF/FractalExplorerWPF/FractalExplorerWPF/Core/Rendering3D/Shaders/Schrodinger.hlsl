StructuredBuffer<float2> wave : register(t0);
StructuredBuffer<float2> phaseHalf : register(t1);
StructuredBuffer<float4> factors : register(t2);
RWStructuredBuffer<float2> result : register(u0);

groupshared float2 rhs[512];

float2 product(float2 a, float2 b)
{
    return a.x * b + a.y * float2(-b.y, b.x);
}

// One group per row. All lanes participate in the barriers, even outside the mesh.
void solve(uint x, uint y, bool first)
{
    uint n, stride;
    phaseHalf.GetDimensions(n, stride);
    n = (uint)round(sqrt((float)n));
    uint src = y * n + x, dst = x * n + y;
    float2 initial = x < n ? wave[src] : 0;
    if (first && x < n) initial = product(initial, phaseHalf[src]);
    float2 value = initial;
    uint offset = 0;
    for (uint d = 1; d < n; d *= 2)
    {
        rhs[x] = value;
        GroupMemoryBarrierWithGroupSync();
        if (x < n)
        {
            float4 f = factors[offset + x];
            if (x >= d) value += product(f.xy, rhs[x - d]);
            if (x + d < n) value += product(f.zw, rhs[x + d]);
        }
        GroupMemoryBarrierWithGroupSync();
        offset += n;
    }
    if (x < n)
    {
        value = product(value, factors[offset + x].xy) - initial;
        result[dst] = first ? value : product(value, phaseHalf[dst]);
    }
}

[numthreads(512, 1, 1)]
void SolveX(uint x : SV_GroupIndex, uint3 group : SV_GroupID) { solve(x, group.x, true); }

[numthreads(512, 1, 1)]
void SolveY(uint x : SV_GroupIndex, uint3 group : SV_GroupID) { solve(x, group.x, false); }
