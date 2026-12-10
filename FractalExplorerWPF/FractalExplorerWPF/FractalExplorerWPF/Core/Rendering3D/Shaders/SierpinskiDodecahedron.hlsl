static const float DodecahedronPhi = 1.618033988749895;
static const float DodecahedronInvPhi = 0.618033988749895;

float3 NearestDodecahedronVertex(float3 p)
{
    // In the positive octant the twenty equal-radius vertices reduce to four.
    // Maximizing dot(p, vertex) is equivalent to minimizing the distance.
    float3 scores = DodecahedronInvPhi * p.yzx + DodecahedronPhi * p.zxy;
    float nearAxis = max(scores.x, max(scores.y, scores.z));
    if (p.x + p.y + p.z >= nearAxis) return float3(1, 1, 1);
    if (scores.x == nearAxis) return float3(0, DodecahedronInvPhi, DodecahedronPhi);
    if (scores.y == nearAxis) return float3(DodecahedronPhi, 0, DodecahedronInvPhi);
    return float3(DodecahedronInvPhi, DodecahedronPhi, 0);
}

float SierpinskiDodecahedronMap(float3 p, int generation)
{
    const float enlargement = 2.0 + DodecahedronPhi;
    const float reduction = 1.0 / enlargement;
    float worldScale = 1.0;
    [loop]
    for (int level = 0; level < generation; level++)
    {
        // Copies lie within their vertices' Voronoi cones. Reflections in the cone
        // walls preserve the entire construction, so only the nearest cone is needed.
        p = abs(p);
        float3 v = NearestDodecahedronVertex(p);
        p = (p - v) * enlargement + v;
        worldScale *= reduction;
    }

    // The twelve supporting planes give a signed, conservative distance bound.
    float3 a = abs(p);
    float3 planes = DodecahedronPhi * a + a.yzx;
    float farthest = max(planes.x, max(planes.y, planes.z));
    const float inverseNormalLength = 0.525731112119134;
    return (farthest - (1.0 + DodecahedronPhi)) * inverseNormalLength * worldScale;
}
