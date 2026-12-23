using FractalExplorerWPF.Core.Rendering;
using FractalExplorerWPF.Models;

namespace FractalExplorerWPF.Infrastructure;

public sealed class LbmSaveStore() : FractalSaveStore<LbmState>("Lbm", s => s.SaveName,
    s => { _ = new LbmSimulation(s); return true; });
