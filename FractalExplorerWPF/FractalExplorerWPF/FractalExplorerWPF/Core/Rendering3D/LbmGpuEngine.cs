using System.Runtime.InteropServices;
using FractalExplorerWPF.Core.Rendering;
using FractalExplorerWPF.Infrastructure;
using Vortice.D3DCompiler;
using Vortice.Direct3D11;
using static FractalExplorerWPF.Core.Rendering.LbmSimulation;

namespace FractalExplorerWPF.Core.Rendering3D;

// One private device per engine. Calls are serialized by the window's frame or atlas queue.
internal sealed class LbmGpuEngine : IDisposable
{
    internal static ShaderCacheEntry CacheEntry => new("lbm2d-evolve", ShaderSource.Load("LbmCompute.hlsl"), "Evolve", "cs_5_0");
    private readonly Direct3DDeviceHost _host = new();
    private readonly ID3D11ComputeShader _shader;
    private readonly ID3D11Buffer _constants, _staging;
    private readonly GpuStructuredBuffer _a, _b, _walls;
    private readonly byte[] _result = new byte[Count * 40];
    private bool _disposed;
    public string DeviceName => _host.AdapterName;

    public LbmGpuEngine()
    {
        try
        {
            var device = _host.Device;
            if (_host.IsSoftware) throw new InvalidOperationException("Нет аппаратной поддержки Direct3D 11.");
            _shader = device.CreateComputeShader(ShaderBytecodeCache.GetOrCompile(CacheEntry,
                e => Compiler.Compile(e.Source, e.EntryPoint, "LbmCompute", e.Profile)).Span);
            _constants = device.CreateBuffer(new BufferDescription { ByteWidth = 16, BindFlags = BindFlags.ConstantBuffer });
            _a = new(device, Count, 40);
            _b = new(device, Count, 40);
            _walls = new(device, Count / 4, 4);
            _staging = device.CreateBuffer(new BufferDescription { ByteWidth = (uint)_result.Length,
                Usage = ResourceUsage.Staging, CPUAccessFlags = CpuAccessFlags.Read });
        }
        catch { Dispose(); throw; }
    }

    public void Advance(LbmSimulation flow, int steps, float speed, float viscosity, CancellationToken token)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        token.ThrowIfCancellationRequested();
        if (steps == 0) return;
        var context = _host.Context;
        var (src, dst) = (_a, _b);
        context.UpdateSubresource(flow.Sites, src.Buffer);
        context.UpdateSubresource(flow.Walls, _walls.Buffer);
        uint[] args = [BitConverter.SingleToUInt32Bits(speed), BitConverter.SingleToUInt32Bits(1 / (.5f + 3 * viscosity)), Width, Height];
        context.UpdateSubresource(args, _constants);
        context.CSSetConstantBuffer(0, _constants);
        context.CSSetShader(_shader);
        context.CSSetShaderResource(1, _walls.View);
        for (int k = 0; k < steps; k++)
        {
            token.ThrowIfCancellationRequested();
            context.CSSetShaderResource(0, src.View);
            context.CSSetUnorderedAccessView(0, dst.WriteView);
            context.Dispatch((Width + 15) / 16, (Height + 7) / 8, 1);
            context.CSSetShaderResource(0, null);
            context.CSSetUnorderedAccessView(0, null);
            (src, dst) = (dst, src);
        }
        context.CopyResource(_staging, src.Buffer);
        var mapped = context.Map(_staging, MapMode.Read);
        try { Marshal.Copy(mapped.DataPointer, _result, 0, _result.Length); }
        finally { context.Unmap(_staging, 0); }
        token.ThrowIfCancellationRequested();
        flow.CommitGpuBatch(_result, steps);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _staging?.Dispose();
        _walls?.Dispose();
        _b?.Dispose();
        _a?.Dispose();
        _constants?.Dispose();
        _shader?.Dispose();
        _host.Release();
    }
}
