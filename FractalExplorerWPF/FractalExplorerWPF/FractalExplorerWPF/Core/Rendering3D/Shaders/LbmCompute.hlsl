// Same 40-byte layout as LbmSimulation.Site and the D2Q9 checkpoint.
struct Site
{
    float rest, e, w, s, n, se, nw, ne, sw, dye;
};
StructuredBuffer<Site> field : register(t0);
StructuredBuffer<uint> walls : register(t1);
RWStructuredBuffer<Site> nextField : register(u0);
cbuffer Flow : register(b0)
{
    float speed, omega;
    uint width, height;
};

bool solid(uint i)
{
    return (walls[i >> 2] & (255u << (8 * (i & 3)))) != 0;
}

void relaxPair(inout float plus, inout float minus, float weight, float a, float d, float rate)
{
    float b = a + .5 * d * d;
    plus += rate * (weight * (b + d) - plus);
    minus += rate * (weight * (b - d) - minus);
}

void collide(inout Site b, float rho, float u, float v, float rate)
{
    float a = 1 - 1.5 * (u*u + v*v);
    float w = rho / 9;
    b.rest += rate * (4*w*a - b.rest);
    relaxPair(b.e, b.w, w, a, 3*u, rate);
    relaxPair(b.s, b.n, w, a, 3*v, rate);
    relaxPair(b.se, b.nw, w/4, a, 3*(u+v), rate);
    relaxPair(b.ne, b.sw, w/4, a, 3*(u-v), rate);
}

[numthreads(16, 8, 1)]
void Evolve(uint3 id : SV_DispatchThreadID)
{
    uint x = id.x, y = id.y;
    if (x >= width || y >= height) return;
    uint i = y * width + x;
    Site a = field[i], b = (Site)0;
    // A dye value outside [-1,1] marks a failed step until the batch is read back.
    if (solid(i) || a.dye == 2) { nextField[i] = a; return; }
    if (x == 0 || x == width-1)
    {
        collide(b, 1, speed, 0, 1);
        int dy = int((2*y+1)*108 / width) - 54;
        b.dye = x == 0 ? (abs(dy) % 18 < 5 ? sign(dy) : 0) : field[i-1].dye;
        nextField[i] = b;
        return;
    }

    uint n = ((y+height-1)%height)*width+x, s = ((y+1)%height)*width+x;
    b.rest = a.rest;
    b.e  = solid(i-1) ? a.w  : field[i-1].e;
    b.w  = solid(i+1) ? a.e  : field[i+1].w;
    b.s  = solid(n)   ? a.n  : field[n].s;
    b.n  = solid(s)   ? a.s  : field[s].n;
    b.se = solid(n-1) ? a.nw : field[n-1].se;
    b.nw = solid(s+1) ? a.se : field[s+1].nw;
    b.ne = solid(s-1) ? a.sw : field[s-1].ne;
    b.sw = solid(n+1) ? a.ne : field[n+1].sw;

    precise float rho = b.rest + (b.e+b.w) + (b.n+b.s) + (b.se+b.nw) + (b.ne+b.sw);
    precise float u = ((b.e-b.w) + (b.se-b.nw) + (b.ne-b.sw)) / rho;
    precise float v = ((b.s-b.n) + (b.se-b.nw) - (b.ne-b.sw)) / rho;
    if (!(rho > .5 && rho < 1.5 && u*u + v*v < .16))
    {
        a.dye = 2;
        nextField[i] = a;
        return;
    }
    float dampingWidth = (width + 13u) / 27u;
    float t = saturate(1 - min(x, width-1-x) / dampingWidth);
    float strength = .35*t*t;
    rho += strength*(1-rho);
    u += strength*(speed-u);
    v *= 1-strength;
    collide(b, rho, u, v, omega);
    uint ix = u >= 0 ? i-1 : i+1, iy = v >= 0 ? n : s;
    b.dye = a.dye + abs(u)*(field[solid(ix) ? i : ix].dye-a.dye)
                  + abs(v)*(field[solid(iy) ? i : iy].dye-a.dye);
    nextField[i] = b;
}
