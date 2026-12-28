using FractalExplorerWPF.Core.Rendering3D;
using FractalExplorerWPF.Models;

namespace FractalExplorerWPF.Core.Rendering;

internal sealed class LbmExecution(Func<LbmGpuEngine>? createDevice = null) : IDisposable
{
    private LbmGpuEngine? _gpu;
    public string? DeviceName => _gpu?.DeviceName;
    public string? Failure { get; private set; }

    public void Advance(LbmSimulation flow, LbmBackend backend, int steps, float speed, float viscosity, CancellationToken token)
    {
        if (steps > long.MaxValue - flow.Step) throw new InvalidOperationException("Превышен предел счётчика шагов.");
        if (backend == LbmBackend.Gpu && Failure is null)
        {
            try
            {
                token.ThrowIfCancellationRequested();
                _gpu ??= createDevice?.Invoke() ?? new LbmGpuEngine();
                // Bound queued work and cancellation latency in long atlas trials.
                while (steps > 0)
                {
                    int batch = Math.Min(steps, 256);
                    _gpu.Advance(flow, batch, speed, viscosity, token);
                    steps -= batch;
                }
                return;
            }
            catch (Exception ex) when (ex is not (OperationCanceledException or LbmInstabilityException))
            {
                // GPU publication is atomic. Retry from the unchanged field.
                Failure = ex.Message;
                Dispose();
            }
        }
        flow.Advance(steps, speed, viscosity, token);
    }

    public void Dispose()
    {
        _gpu?.Dispose();
        _gpu = null;
    }
}
