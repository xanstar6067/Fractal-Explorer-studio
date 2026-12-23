using FractalExplorerWPF.Infrastructure;
using FractalExplorerWPF.Models;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace FractalExplorerWPF.Core.Rendering3D;

public sealed record Lbm3DVolume(Lbm3DGpuSimulation Source, long Version, long Step, int Size, int Slot)
    : IGpuVolumeTicket<Lbm3DGpuSimulation>;

/// <summary>Два поля D3Q19 для шагов и два независимых снимка для показа и сохранения.</summary>
public sealed class Lbm3DGpuSimulation : GpuVolumeSimulation<Lbm3DSettings, Lbm3DField, Lbm3DVolume>
{
    internal static IReadOnlyList<ShaderCacheEntry> CacheEntries { get; } =
        new[] { "Initialize", "Evolve", "Measure", "Publish" }.Select(entry =>
            new ShaderCacheEntry("lbm3d-" + entry, ShaderSource.Load("Lbm3DCompute.hlsl"), entry, "cs_5_0")).ToArray();

    private readonly GpuFieldSlot?[] _slots = new GpuFieldSlot?[SlotCount];
    private GpuStructuredBuffer _current = null!, _next = null!, _links = null!, _moments = null!;

    public Lbm3DGpuSimulation(Direct3DDeviceHost host, Lbm3DSettings settings) : this(host, settings, false) { }

    private Lbm3DGpuSimulation(Direct3DDeviceHost host, Lbm3DSettings settings, bool gateHeld)
        : base(host, CacheEntries, "Lbm3D", "LBM 3D", 4) => Initialize(settings, gateHeld);

    internal static Lbm3DGpuSimulation CreateLocked(Direct3DDeviceHost host, Lbm3DSettings settings) =>
        new(host, settings, true);

    private protected override int StepsPerSubmit => 8;

    private protected override void ResetCoreLocked(Lbm3DSettings settings)
    {
        int n = settings.Size;
        if (_current is null || Size != n)
        {
            DisposeResourcesCore();
            int cells = n * n * n;
            var device = Host.Device;
            _current = new(device, cells * Lbm3DField.Directions, 4);
            _next = new(device, cells * Lbm3DField.Directions, 4);
            _links = new(device, cells, 4);
            _moments = new(device, cells, 16);
            for (int i = 0; i < SlotCount; i++)
                _slots[i] = new(device, n, sizeof(float), Format.R16G16B16A16_Float, planes: Lbm3DField.Directions);
        }
        Settings = settings with { Field = null, Live = null };
        CurrentStep = settings.Field?.Step ?? 0;
        Parameters[0] = n;
        Parameters[1] = (float)(1 / (.5 + 3 * settings.Viscosity));
        Parameters[2] = (float)settings.Speed;
        Parameters[3] = (float)settings.Scene;
        ConstantsDirty = true;

        // Маска отражений определяется геометрией и восстанавливается также при загрузке поля.
        var context = BindLocked("Initialize");
        context.CSSetUnorderedAccessView(0, _current.WriteView);
        context.CSSetUnorderedAccessView(1, _links.WriteView);
        DispatchCube(8, 4, 4);
        context.CSSetUnorderedAccessView(0, null!);
        context.CSSetUnorderedAccessView(1, null!);
        if (settings.Field is { } field) context.UpdateSubresource(field.Values, _current.Buffer);
    }

    private protected override void StepLocked()
    {
        var context = BindLocked("Evolve");
        context.CSSetShaderResource(0, _current.View);
        context.CSSetShaderResource(1, _links.View);
        context.CSSetUnorderedAccessView(0, _next.WriteView);
        DispatchCube(8, 4, 4);
        context.CSSetUnorderedAccessView(0, null!);
        context.CSSetShaderResource(0, null!);
        context.CSSetShaderResource(1, null!);
        (_current, _next) = (_next, _current);
    }

    private protected override void PublishToSlotLocked(int slot)
    {
        var target = _slots[slot]!;
        var context = BindLocked("Measure");
        context.CopyResource(target.Field.Buffer, _current.Buffer);
        context.CSSetShaderResource(0, _current.View);
        context.CSSetUnorderedAccessView(2, _moments.WriteView);
        DispatchCube(8, 4, 4);
        context.CSSetShaderResource(0, null!);
        context.CSSetUnorderedAccessView(2, null!);

        BindLocked("Publish");
        context.CSSetShaderResource(1, _links.View);
        context.CSSetShaderResource(2, _moments.View);
        context.CSSetUnorderedAccessView(3, target.Display.WriteView);
        DispatchCube(8, 4, 4);
        context.CSSetShaderResource(1, null!);
        context.CSSetShaderResource(2, null!);
        context.CSSetUnorderedAccessView(3, null!);
    }

    private protected override Lbm3DVolume CreateVolume(long version, int slot) => new(this, version, CurrentStep, Size, slot);
    private protected override ID3D11ShaderResourceView DisplayView(int slot) => _slots[slot]!.Display.View;
    private protected override Lbm3DField ReadSlotLocked(Lbm3DVolume volume) =>
        new(Size, volume.Step, ReadFloatsLocked(_slots[volume.Slot]!.Field.Buffer));
    private protected override Lbm3DField ReadCurrentLocked() => new(Size, CurrentStep, ReadFloatsLocked(_current.Buffer));

    private protected override void DisposeResourcesCore()
    {
        _current?.Dispose();
        _next?.Dispose();
        _links?.Dispose();
        _moments?.Dispose();
        _current = _next = _links = _moments = null!;
        for (int i = 0; i < SlotCount; i++) { _slots[i]?.Dispose(); _slots[i] = null; }
    }
}
