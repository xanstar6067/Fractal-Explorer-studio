using System.Numerics;
using System.Runtime.InteropServices;
using FractalExplorerWPF.Infrastructure;
using Vortice.D3DCompiler;
using Vortice.Direct3D11;

namespace FractalExplorerWPF.Core.Rendering3D;

internal sealed class SchrodingerGpuEngine : IDisposable
{
    internal static IReadOnlyList<ShaderCacheEntry> Entries => new[] { "SolveX", "SolveY" }
        .Select(name => new ShaderCacheEntry($"schrodinger-{name}", ShaderSource.Load("Schrodinger.hlsl"), name, "cs_5_0")).ToArray();

    private readonly Direct3DDeviceHost _host = new();
    private readonly int _size;
    private readonly GpuStructuredBuffer _field, _scratch, _phase, _factors;
    private readonly ID3D11ComputeShader _solveX, _solveY;
    private readonly ID3D11Buffer _staging;
    private readonly ID3D11Query _completion;
    private readonly float[] _transfer;
    internal string AdapterName => _host.AdapterName;

    internal SchrodingerGpuEngine(int size, Complex off)
    {
        _size = size;
        int count = size * size;
        _transfer = new float[count * 2];
        try
        {
            var device = _host.Device;
            if (_host.IsSoftware)
                throw new InvalidOperationException("Для расчёта на ГП нужен Direct3D 11. Выберите ЦП.");
            ID3D11ComputeShader Compile(ShaderCacheEntry entry) =>
                device.CreateComputeShader(ShaderBytecodeCache.GetOrCompile(entry,
                    e => Compiler.Compile(e.Source, e.EntryPoint, "Fractal3D", e.Profile)).Span);
            var entries = Entries;
            _solveX = Compile(entries[0]);
            _solveY = Compile(entries[1]);
            _field = new(device, count, 8);
            _scratch = new(device, count, 8);
            _phase = new(device, count, 8);
            var factors = Factorize(size, off);
            _factors = new(device, factors.Length, 16);
            _host.Context.UpdateSubresource(factors, _factors.Buffer);
            _completion = device.CreateQuery(new QueryDescription(QueryType.Event, QueryFlags.None));
            _staging = device.CreateBuffer(new BufferDescription { ByteWidth = (uint)(count * 8),
                Usage = ResourceUsage.Staging, CPUAccessFlags = CpuAccessFlags.Read });
        }
        catch { Dispose(); throw; }
    }

    // Параллельная циклическая редукция. На каждом уровне исключаем соседей
    // на расстоянии d. Коэффициенты общие для всех строк, столбцов и шагов.
    private static Vector4[] Factorize(int n, Complex off)
    {
        var factors = new List<Vector4>();
        var rows = new (Complex Left, Complex Center, Complex Right)[n];
        for (int i = 0; i < n; i++)
            rows[i] = (i == 0 ? 0 : off, 1 - 2 * off, i == n - 1 ? 0 : off);
        for (int d = 1; d < n; d *= 2)
        {
            var next = new (Complex, Complex, Complex)[n];
            for (int i = 0; i < n; i++)
            {
                var a = i >= d ? rows[i - d] : default;
                var b = i + d < n ? rows[i + d] : default;
                Complex l = i >= d ? -rows[i].Left / a.Center : 0;
                Complex r = i + d < n ? -rows[i].Right / b.Center : 0;
                factors.Add(new((float)l.Real, (float)l.Imaginary, (float)r.Real, (float)r.Imaginary));
                next[i] = (l * a.Left, rows[i].Center + l * a.Right + r * b.Left, r * b.Right);
            }
            rows = next;
        }
        foreach (var row in rows)
        {
            Complex scale = 2 / row.Center;
            factors.Add(new((float)scale.Real, (float)scale.Imaginary, 0, 0));
        }
        return factors.ToArray();
    }

    internal void Upload(Complex[] wave, Complex[] phase)
    {
        UploadWave(wave);
        Write(phase, _phase);
    }

    internal void UploadWave(Complex[] wave) => Write(wave, _field);

    private void Write(Complex[] source, GpuStructuredBuffer target)
    {
        for (int i = 0; i < source.Length; i++)
        {
            _transfer[2 * i] = (float)source[i].Real;
            _transfer[2 * i + 1] = (float)source[i].Imaginary;
        }
        _host.Context.UpdateSubresource(_transfer, target.Buffer);
    }

    internal void Advance(long steps, Complex[] wave, CancellationToken token, Action<long> report)
    {
        var context = _host.Context;
        context.CSSetShaderResource(1, _phase.View);
        context.CSSetShaderResource(2, _factors.View);
        for (long i = 0; i < steps; i++)
        {
            token.ThrowIfCancellationRequested();
            Pass(_solveX, _field, _scratch);
            Pass(_solveY, _scratch, _field);
            // Ограничиваем очередь, чтобы отмена не оставляла сотни шагов в драйвере.
            if ((i + 1) % 8 == 0 || i + 1 == steps)
            {
                WaitForBatch(token);
                report(i + 1);
            }
        }
        context.CopyResource(_staging, _field.Buffer);
        var mapped = context.Map(_staging, MapMode.Read);
        try { Marshal.Copy(mapped.DataPointer, _transfer, 0, _transfer.Length); }
        finally { context.Unmap(_staging, 0); }
        for (int i = 0; i < wave.Length; i++)
            wave[i] = new(_transfer[2 * i], _transfer[2 * i + 1]);

        void Pass(ID3D11ComputeShader shader, GpuStructuredBuffer source, GpuStructuredBuffer target)
        {
            context.CSSetShader(shader);
            context.CSSetShaderResource(0, source.View);
            context.CSSetUnorderedAccessView(0, target.WriteView);
            context.Dispatch((uint)_size, 1, 1);
            context.CSSetShaderResource(0, null);
            context.CSSetUnorderedAccessView(0, null);
        }
    }

    private void WaitForBatch(CancellationToken token)
    {
        var context = _host.Context;
        context.End(_completion);
        context.Flush();
        var timer = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            token.ThrowIfCancellationRequested();
            var result = context.GetData(_completion, IntPtr.Zero, 0, AsyncGetDataFlags.None);
            result.CheckError();
            if (result.Code == 0) return;
            if (timer.Elapsed.TotalSeconds > 15)
                throw new TimeoutException("Видеокарта не завершила расчёт. Уменьшите сетку или выберите ЦП.");
            Thread.Sleep(1);
        }
    }

    public void Dispose()
    {
        _completion?.Dispose();
        _staging?.Dispose();
        _factors?.Dispose();
        _phase?.Dispose();
        _scratch?.Dispose();
        _field?.Dispose();
        _solveX?.Dispose();
        _solveY?.Dispose();
        _host.Release();
    }
}
