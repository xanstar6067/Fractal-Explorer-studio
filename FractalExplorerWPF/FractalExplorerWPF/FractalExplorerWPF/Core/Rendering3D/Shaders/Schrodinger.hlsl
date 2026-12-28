StructuredBuffer<float2> wave : register(t0);
StructuredBuffer<float2> phaseHalf : register(t1);
StructuredBuffer<float4> factors : register(t2);
RWStructuredBuffer<float2> result : register(u0);

#define LANES 512
#define NODES_PER_LANE 4
groupshared float2 rhs[LANES * NODES_PER_LANE];

float2 product(float2 a, float2 b)
{
    return a.x * b + a.y * float2(-b.y, b.x);
}

// One group per row. All lanes participate in the barriers, even outside the mesh.
void solve(uint lane, uint y, bool first)
{
    uint n, stride;
    phaseHalf.GetDimensions(n, stride);
    n = (uint)round(sqrt((float)n));
    float2 initial[NODES_PER_LANE], value[NODES_PER_LANE];
    [unroll]
    for (uint slot = 0; slot < NODES_PER_LANE; slot++)
    {
        uint x = lane + slot * LANES, src = y * n + x;
        initial[slot] = 0;
        if (x < n)
        {
            initial[slot] = wave[src];
            if (first) initial[slot] = product(initial[slot], phaseHalf[src]);
        }
        value[slot] = initial[slot];
    }

    uint offset = 0;
    for (uint d = 1; d < n; d *= 2)
    {
        [unroll]
        for (uint slot = 0; slot < NODES_PER_LANE; slot++)
        {
            uint x = lane + slot * LANES;
            if (x < n) rhs[x] = value[slot];
        }
        GroupMemoryBarrierWithGroupSync();
        [unroll]
        for (uint slot = 0; slot < NODES_PER_LANE; slot++)
        {
            uint x = lane + slot * LANES;
            if (x < n)
            {
                float4 f = factors[offset + x];
                if (x >= d) value[slot] += product(f.xy, rhs[x - d]);
                if (x + d < n) value[slot] += product(f.zw, rhs[x + d]);
            }
        }
        GroupMemoryBarrierWithGroupSync();
        offset += n;
    }

    [unroll]
    for (uint slot = 0; slot < NODES_PER_LANE; slot++)
    {
        uint x = lane + slot * LANES, dst = x * n + y;
        if (x < n)
        {
            float2 next = product(value[slot], factors[offset + x].xy) - initial[slot];
            result[dst] = first ? next : product(next, phaseHalf[dst]);
        }
    }
}

[numthreads(LANES, 1, 1)]
void SolveX(uint x : SV_GroupIndex, uint3 group : SV_GroupID) { solve(x, group.x, true); }

[numthreads(LANES, 1, 1)]
void SolveY(uint x : SV_GroupIndex, uint3 group : SV_GroupID) { solve(x, group.x, false); }
