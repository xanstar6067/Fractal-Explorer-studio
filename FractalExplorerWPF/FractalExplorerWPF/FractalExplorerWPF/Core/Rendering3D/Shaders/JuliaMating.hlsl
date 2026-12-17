#define HAS_SURFACE_TRACE

cbuffer MatingPath : register(b1)
{
    float4 CriticalValues[24]; // x, y = R(0), 1/R(∞) in the two charts
};

float2 MatingMul(float2 u, float2 v)
{
    return float2(u.x*v.x - u.y*v.y, u.x*v.y + u.y*v.x);
}

float4 MatingSample(float3 p)
{
    // Homogeneous coordinates avoid division at both poles and at poles of R.
    float2 one = float2(1,0);
    float2 u = p.y <= 0 ? p.zx : (1+p.y)*one;
    float2 v = p.y <= 0 ? (1-p.y)*one : float2(p.z,-p.x);
    float approach = 1;
    int count = (int)ShapeA.y;
    [loop] for (int i = count - 1; i >= 0; --i)
    {
        float4 xy = CriticalValues[i];
        float2 a = MatingMul(one-xy.xy, MatingMul(u,u));
        float2 b = MatingMul(one-xy.zw, MatingMul(v,v));
        u = a + MatingMul(xy.xy,b);
        v = b + MatingMul(xy.zw,a);
        float uu = dot(u,u), vv = dot(v,v);
        float inv = rsqrt(max(max(uu,vv),1e-30));
        u *= inv;
        v *= inv;
        // A smooth orbit trap, weighted towards the first close pass.
        approach = min(approach, sqrt(min(uu,vv))*inv + .055*(count-1-i));
    }

    bool sideB = dot(u,u) > dot(v,v);
    float2 z = sideB ? v : u;
    float2 w = sideB ? u : v;
    z = MatingMul(z, float2(w.x,-w.y)) * (ShapeA.z / max(dot(w,w),1e-20));
    float2 c = sideB ? ShapeB.zw : ShapeB.xy;
    float radius2 = dot(z,z);
    int iter = 0;
    [loop] while (iter < (int)March.w && radius2 < 256)
    {
        z = MatingMul(z,z) + c;
        radius2 = dot(z,z);
        iter++;
    }

    float inside = .025 + .30 * saturate(approach * 1.65);
    float escape = iter - log2(max(1, .5*log2(max(radius2,1))));
    float outside = .5 - .16 * saturate((escape+3)/6);
    float t = radius2 >= 256 ? outside : inside;
    return float4(sideB ? 1-t : t, (sideB ? .98 : .02)/3, min(iter, March.w-1), 0);
}

bool TraceParametric(float3 origin, float3 ray, float limit, out float distance,
                     out int steps, out float4 trap, out float3 hitNormal)
{
    steps = 1;
    trap = 0;
    hitNormal = 0;
    float along = -dot(origin,ray);
    float3 foot = origin + along*ray;
    float d = 1 - dot(foot,foot);
    float halfWidth = sqrt(max(d,0));
    distance = along - halfWidth;
    if (distance <= 0) distance = along + halfWidth;
    if (d < 0 || distance <= 0 || distance > limit) return false;
    float3 p = normalize(origin + distance*ray);
    hitNormal = dot(p,ray) > 0 ? -p : p;
    if (Probe.x < .5) trap = MatingSample(p);
    return true;
}
