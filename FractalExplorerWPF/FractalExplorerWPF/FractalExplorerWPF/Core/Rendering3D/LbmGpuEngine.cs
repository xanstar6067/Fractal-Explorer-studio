using System.Runtime.InteropServices;
using FractalExplorerWPF.Core.Rendering;
using FractalExplorerWPF.Infrastructure;
using Vortice.D3DCompiler;
using Vortice.Direct3D11;

namespace FractalExplorerWPF.Core.Rendering3D;

// One private device per engine. Calls are serialized by the window's frame or atlas queue.
internal sealed class LbmGpuEngine : IDisposable
{
    internal static ShaderCacheEntry CacheEntry => new("lbm2d-evolve", ShaderSource.Load("LbmCompute.hlsl"), "Evolve", "cs_5_0");
    private readonly Direct3DDeviceHost _host = new();
    private readonly ID3D11ComputeShader _shader;
    private readonly ID3D11Buffer _constants;
    private ID3D11Buffer _staging = null!;
    private GpuStructuredBuffer _a = null!, _b = null!, _walls = null!;
    private byte[] _result = [];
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
        }
        catch { Dispose(); throw; }
    }

    private void EnsureBuffers(LbmSimulation flow)
    {
        if (_a?.Count == flow.Count) return;
        ReleaseBuffers();
        var device = _host.Device;
        _result = new byte[flow.Count * 40];
        _a = new(device, flow.Count, 40);
        _b = new(device, flow.Count, 40);
        _walls = new(device, flow.Walls.Length / 4, 4);
        _staging = device.CreateBuffer(new BufferDescription { ByteWidth = (uint)_result.Length,
            Usage = ResourceUsage.Staging, CPUAccessFlags = CpuAccessFlags.Read });
    }

    public void Advance(LbmSimulation flow, int steps, float speed, float viscosity, CancellationToken token)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        token.ThrowIfCancellationRequested();
        if (steps == 0) return;
        EnsureBuffers(flow);
        uint width = (uint)flow.Width, height = (uint)flow.Height;
        var context = _host.Context;
        var (src, dst) = (_a, _b);
        context.UpdateSubresource(flow.Sites, src.Buffer);
        context.UpdateSubresource(flow.Walls, _walls.Buffer);
        uint[] args = [BitConverter.SingleToUInt32Bits(speed), BitConverter.SingleToUInt32Bits(1 / (.5f + 3 * viscosity)), width, height];
        context.UpdateSubresource(args, _constants);
        context.CSSetConstantBuffer(0, _constants);
        context.CSSetShader(_shader);
        context.CSSetShaderResource(1, _walls.View);
        for (int k = 0; k < steps; k++)
        {
            token.ThrowIfCancellationRequested();
            context.CSSetShaderResource(0, src.View);
            context.CSSetUnorderedAccessView(0, dst.WriteView);
            context.Dispatch((width + 15) / 16, (height + 7) / 8, 1);
            context.CSSetShaderResource(0, null);
            context.CSSetUnorderedAccessView(0, null);
            (src, dst) = (dst, src);
        }
        context.CSSetShaderResource(1, null);
        context.CopyResource(_staging, src.Buffer);
        var mapped = context.Map(_staging, MapMode.Read);
        try { Marshal.Copy(mapped.DataPointer, _result, 0, _result.Length); }
        finally { context.Unmap(_staging, 0); }
        token.ThrowIfCancellationRequested();
        flow.CommitGpuBatch(_result, steps);
    }

    private void ReleaseBuffers()
    {
        _staging?.Dispose();
        _walls?.Dispose();
        _b?.Dispose();
        _a?.Dispose();
        _a = _b = _walls = null!;
        _staging = null!;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        ReleaseBuffers();
        _constants?.Dispose();
        _shader?.Dispose();
        _host.Release();
    }
}
