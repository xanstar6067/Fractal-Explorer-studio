using System.IO;
using System.IO.Compression;
using System.Text.Json;
using FractalExplorerWPF.Models;

namespace FractalExplorerWPF.Infrastructure;

/// <summary>Embedded, already arranged scenes. Opening presets never runs a force simulation.</summary>
internal static class ForceGraphPresetLibrary
{
    private static readonly Lazy<Fractal3DState[]> Snapshots=new(()=>new[]{"clouds","fans","facebook"}.Select(Read).ToArray());

    public static IReadOnlyList<Fractal3DState> CreatePresets() => Snapshots.Value.Select(s=>s.Clone()).ToArray();

    private static Fractal3DState Read(string name)
    {
        using var resource=typeof(ForceGraphPresetLibrary).Assembly.GetManifestResourceStream(
            "FractalExplorerWPF.Assets.Graphs.Presets."+name+".json.gz")
            ?? throw new InvalidOperationException($"В сборке отсутствует готовая сцена графа: {name}.");
        using var zip=new GZipStream(resource,CompressionMode.Decompress);
        var state=JsonSerializer.Deserialize<Fractal3DState>(zip,JsonOptionsFactory.Create())
            ?? throw new InvalidOperationException($"Не удалось прочитать готовую сцену графа: {name}.");
        if(state.Kind!=Fractal3DKind.ForceGraph || state.ForceGraph.Particles.Length==0)
            throw new InvalidOperationException($"Готовая сцена графа не содержит укладку: {name}.");
        state.ForceGraph.Validate();
        return state;
    }
}
