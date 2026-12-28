using System.Runtime.InteropServices;
using FractalExplorerWPF.Models;

namespace FractalExplorerWPF.Core.Rendering;

internal sealed class LbmInstabilityException() : InvalidOperationException(
    "Поток потерял устойчивость. Уменьшите скорость, повысьте вязкость или освободите проход.");

/// <summary>D2Q9 with single relaxation time, pull streaming and half-way bounce-back.</summary>
public sealed class LbmSimulation
{
    public int Width { get; }
    public int Height => Width / 2;
    public int Count => Width * Height;
    public int Buffer => (Width + 13) / 27;
    private readonly byte[] _walls;
    private Site[] _field, _next;
    public long Step { get; private set; }
    public LbmScene Scene { get; }
    public bool Solid(int i) => _walls[i] != 0;

    [StructLayout(LayoutKind.Sequential)]
    internal struct Site
    {
        public float Rest, E, W, S, N, SE, NW, NE, SW, Dye;

        public readonly (float Density, float X, float Y, float Dye) Read()
        {
            float rho = Rest + (E + W) + (N + S) + (SE + NW) + (NE + SW);
            return (rho, ((E - W) + (SE - NW) + (NE - SW)) / rho,
                ((S - N) + (SE - NW) - (NE - SW)) / rho, Dye);
        }

        public void Collide(float rho, float u, float v, float omega)
        {
            float a = 1 - 1.5f * (u * u + v * v);
            float w = rho / 9;
            Rest += omega * (4 * w * a - Rest);
            Relax(ref E, ref W, w, a, 3 * u, omega);
            Relax(ref S, ref N, w, a, 3 * v, omega);
            Relax(ref SE, ref NW, w / 4, a, 3 * (u + v), omega);
            Relax(ref NE, ref SW, w / 4, a, 3 * (u - v), omega);
        }

        private static void Relax(ref float plus, ref float minus, float weight, float a, float dot, float omega)
        {
            float b = a + .5f * dot * dot;
            plus += omega * (weight * (b + dot) - plus);
            minus += omega * (weight * (b - dot) - minus);
        }
    }

    private LbmSimulation(LbmScene scene, int width)
    {
        if (width is < LbmState.MinWidth or > LbmState.MaxWidth || width % 2 != 0)
            throw new ArgumentOutOfRangeException(nameof(width));
        Scene = scene;
        Width = width;
        // The shader reads four wall bytes per uint, including the last partial word.
        _walls = new byte[(Count + 3) & ~3];
        _field = new Site[Count];
        _next = new Site[Count];
    }

    // Source stripes use the original 216 × 108 lattice, also in LbmCompute.hlsl.
    private int SourceRow(int y) => (2 * y + 1) * (LbmState.DefaultWidth / 2) / Width - LbmState.DefaultWidth / 4;

    public LbmSimulation(LbmScene scene, float speed, int width = LbmState.DefaultWidth) : this(scene, width)
    {
        for (int i = 0; i < Count; i++)
        {
            // Sample the geometry at the new cell centres, so finer grids refine curved walls.
            double x = (i % Width + .5) * LbmState.DefaultWidth / Width - .5;
            double y = (i / Width + .5) * LbmState.DefaultWidth / Width - 54.5;
            bool wall = scene switch
            {
                LbmScene.Cylinder => Disk(x - 48, y, 9),
                LbmScene.Pair => Disk(x - 45, y + 14, 8) || Disk(x - 62, y - 14, 8),
                LbmScene.Screen => Disk(x - 48, (y + 63) % 18 - 9, 5) || Disk(x - 80, (y + 72) % 18 - 9, 5),
                LbmScene.Plate => Math.Abs(y) < 13.5 && Math.Abs(x - 50 - Math.Truncate(y / 3)) < 1.5,
                _ => false
            };
            _walls[i] = wall ? (byte)1 : (byte)0;
            // Small transverse perturbation breaks the symmetry of the cylinder wake.
            float kick = !wall && scene != LbmScene.Empty && x is > 56 and < 90 && Math.Abs(y) < 10 ? .008f : 0;
            _field[i].Collide(1, wall ? 0 : speed, kick, 1);
            if (!wall && x < 35.5) _field[i].Dye = Source(SourceRow(i / Width));
        }
    }

    private static bool Disk(double x, double y, int r) => x * x + y * y <= r * r;
    private static float Source(int y) => Math.Abs(y) % 18 < 5 ? Math.Sign(y) : 0;

    public LbmState Capture(float speed, float viscosity, LbmView view) => new()
    {
        Scene = Scene, Step = Step, Speed = speed, Viscosity = viscosity, View = view,
        GridWidth = Width, Walls = _walls[..Count], Field = MemoryMarshal.AsBytes(_field.AsSpan()).ToArray()
    };

    public LbmSimulation(LbmState state) : this(state.Scene, state.GridWidth)
    {
        if (state.Walls?.Length != Count || state.Field?.Length != Count * 40 ||
            state.Speed is not (>= .01f and <= .1f) || state.Viscosity is not (>= .01f and <= .1f) ||
            !Enum.IsDefined(state.View) || !Enum.IsDefined(state.Scene) || state.Step < 0)
            throw new ArgumentException("Некорректное состояние LBM.");
        Step = state.Step;
        state.Walls.CopyTo(_walls, 0);
        state.Field.CopyTo(MemoryMarshal.AsBytes(_field.AsSpan()));
        for (int i = 0; i < Count; i++)
        {
            var (rho, u, v, dye) = _field[i].Read();
            if (_walls[i] > 1 || (Solid(i) && InBuffer(i % Width)) || !Stable(rho, u, v) || !(Math.Abs(dye) <= 1.001f))
                throw new ArgumentException("Повреждено поле LBM.");
        }
    }

    internal Site[] Sites => _field;
    internal byte[] Walls => _walls;
    internal void CommitGpuBatch(ReadOnlySpan<byte> bytes, int steps)
    {
        bytes.CopyTo(MemoryMarshal.AsBytes(_next.AsSpan()));
        foreach (ref readonly var site in _next.AsSpan())
        {
            var (rho, u, v, dye) = site.Read();
            if (!Stable(rho, u, v) || !(Math.Abs(dye) <= 1.001f))
                throw new LbmInstabilityException();
        }
        (_field, _next) = (_next, _field);
        Step += steps;
    }

    private bool InBuffer(int x) => x < Buffer || x >= Width - Buffer;
    private static bool Stable(float rho, float u, float v) =>
        rho is > .5f and < 1.5f && u * u + v * v < .16f;

    public (float Density, float X, float Y, float Dye) Read(int i) => _field[i].Read();

    public LbmSimulation Resize(int width, CancellationToken token = default)
    {
        if (width == Width) return this;
        var target = new LbmSimulation(Scene, width) { Step = Step };
        double scale = (double)Width / width;
        for (int y = 0; y < target.Height; y++)
        {
            token.ThrowIfCancellationRequested();
            double sy = (y + .5) * scale - .5;
            int y0 = (int)Math.Floor(sy);
            int top = (y0 + Height) % Height * Width, bottom = (y0 + 1) % Height * Width;
            float fy = (float)(sy - y0);
            for (int x = 0; x < width; x++)
            {
                int i = y * width + x;
                double sx = Math.Clamp((x + .5) * scale - .5, 0, Width - 1);
                int nearest = (int)(sy + .5) * Width + (int)(sx + .5);
                if (Solid(nearest) && !target.InBuffer(x))
                {
                    target._walls[i] = 1;
                    target._field[i] = _field[nearest];
                    continue;
                }

                // Interpolate all nine populations and dye, excluding solid neighbours.
                int left = (int)sx, right = Math.Min(left + 1, Width - 1);
                float fx = (float)(sx - left);
                Span<float> values = MemoryMarshal.Cast<Site, float>(target._field.AsSpan(i, 1));
                float weight = Add(values, top + left, (1-fx)*(1-fy))
                             + Add(values, top + right, fx*(1-fy))
                             + Add(values, bottom + left, (1-fx)*fy)
                             + Add(values, bottom + right, fx*fy);
                if (weight == 0) target._field[i].Collide(1, 0, 0, 1);
                else for (int k = 0; k < values.Length; k++) values[k] /= weight;
            }
        }
        return target;

        float Add(Span<float> values, int index, float weight)
        {
            if (weight == 0 || Solid(index)) return 0;
            var input = MemoryMarshal.Cast<Site, float>(_field.AsSpan(index, 1));
            for (int k = 0; k < values.Length; k++) values[k] += input[k] * weight;
            return weight;
        }
    }

    public void Paint(int cx, int cy, int radius, LbmTool tool)
    {
        for (int y = Math.Max(0, cy - radius); y <= Math.Min(Height - 1, cy + radius); y++)
        for (int x = Math.Max(Buffer, cx - radius); x <= Math.Min(Width - Buffer - 1, cx + radius); x++)
        {
            if (!Disk(x - cx, y - cy, radius)) continue;
            int i = y * Width + x;
            if (tool is LbmTool.WarmDye or LbmTool.CoolDye)
            {
                if (!Solid(i)) _field[i].Dye = tool == LbmTool.WarmDye ? 1 : -1;
            }
            else if (Solid(i) != (tool == LbmTool.Wall))
            {
                _walls[i] = tool == LbmTool.Wall ? (byte)1 : (byte)0;
                _field[i] = default;
                _field[i].Collide(1, 0, 0, 1);
            }
        }
    }

    public void Advance(int steps, float speed, float viscosity, CancellationToken token = default)
    {
        if (steps > long.MaxValue - Step) throw new InvalidOperationException("Превышен предел счётчика шагов.");
        float omega = 1 / (.5f + 3 * viscosity);
        for (int k = 0; k < steps; k++)
        {
            token.ThrowIfCancellationRequested();
            for (int y = 0; y < Height; y++)
            {
                int row = y * Width;
                int up = (y + Height - 1) % Height * Width, down = (y + 1) % Height * Width;
                for (int x = 0; x < Width; x++)
                {
                    int i = row + x;
                    ref Site b = ref _next[i];
                    ref readonly Site a = ref _field[i];
                    if (Solid(i)) { b = a; continue; }
                    if (x == 0 || x == Width - 1)
                    {
                        b = default;
                        b.Collide(1, speed, 0, 1);
                        b.Dye = x == 0 ? Source(SourceRow(y)) : _field[i - 1].Dye;
                        continue;
                    }

                    int n = up + x, s = down + x;
                    b.Rest = a.Rest;
                    b.E = Solid(i - 1) ? a.W : _field[i - 1].E;
                    b.W = Solid(i + 1) ? a.E : _field[i + 1].W;
                    b.S = Solid(n) ? a.N : _field[n].S;
                    b.N = Solid(s) ? a.S : _field[s].N;
                    b.SE = Solid(n - 1) ? a.NW : _field[n - 1].SE;
                    b.NW = Solid(s + 1) ? a.SE : _field[s + 1].NW;
                    b.NE = Solid(s - 1) ? a.SW : _field[s - 1].NE;
                    b.SW = Solid(n + 1) ? a.NE : _field[n + 1].SW;
                    var (rho, u, v, _) = b.Read();
                    if (!Stable(rho, u, v))
                        throw new LbmInstabilityException();

                    // Absorb outgoing waves by relaxing the macroscopic field near both ends.
                    if (InBuffer(x))
                    {
                        float t = 1 - Math.Min(x, Width - 1 - x) / (float)Buffer;
                        float strength = .35f * t * t;
                        rho += strength * (1 - rho);
                        u += strength * (speed - u);
                        v *= 1 - strength;
                    }
                    b.Collide(rho, u, v, omega);
                    // Passive signed concentration, first order upwind with no flux through walls.
                    int ix = u >= 0 ? i - 1 : i + 1, iy = v >= 0 ? n : s;
                    b.Dye = a.Dye + Math.Abs(u) * (_field[Solid(ix) ? i : ix].Dye - a.Dye)
                                  + Math.Abs(v) * (_field[Solid(iy) ? i : iy].Dye - a.Dye);
                }
            }
            (_field, _next) = (_next, _field);
            Step++;
        }
    }
}
