using FractalExplorerWPF.Models;

namespace FractalExplorerWPF.Core.Rendering3D;

/// <summary>
/// Исходник пиксельного шейдера трассировки лучей по дистанционной оценке (distance estimation).
/// Вид фрактала подставляется препроцессором (<c>FRACTAL_KIND</c> против имён <c>KIND_…</c>,
/// <c>Shaders/Fractal3D.hlsl</c>): по одному шейдеру на вариант формулы, без ветвления
/// по режиму в горячем цикле. Палитра, источник цвета и стиль
/// освещения приходят константами и ветвятся единообразно для всего кадра, поэтому набор встроенных
/// шейдеров не умножает число компиляций. Своя геометрия и освещение режима встают в места
/// <c>@ModeGeometry</c> и <c>@ModeRendering</c>.
/// </summary>
internal static class Fractal3DShader
{
    public static string Build(Fractal3DKind kind, ImplicitSurfaceSettings? implicitSurface = null)
    {
        Fractal3DKind shaderKind = Fractal3DCatalog.Mode(kind).ShaderKind;
        string geometry = shaderKind switch
        {
            Fractal3DKind.JuliaMating => ShaderSource.Load("JuliaMating.hlsl"),
            Fractal3DKind.Kleinian => ShaderSource.Load("Kleinian.hlsl"),
            Fractal3DKind.AntoineNecklace => ShaderSource.Load("Antoine.hlsl"),
            Fractal3DKind.SierpinskiDodecahedron => ShaderSource.Load("SierpinskiDodecahedron.hlsl"),
            Fractal3DKind.HyperbolicHoneycomb => HyperbolicHoneycombShader.Geometry,
            Fractal3DKind.ImplicitSurface => ImplicitSurfaceShader.Build(implicitSurface ?? new()),
            Fractal3DKind.PeriodicSurfaces => PeriodicSurfaceShader.Source,
            Fractal3DKind.Polytope4D => ShaderSource.Load("Polytope4D.hlsl"),
            Fractal3DKind.ParametricSurface or Fractal3DKind.DoyleSpirals3D => ShaderSource.Load("ParametricSurface.hlsl"),
            Fractal3DKind.Hopf => HopfShader.Source,
            Fractal3DKind.Terrain => TerrainShader.Source,
            Fractal3DKind.LSystem3D or Fractal3DKind.AbcFlow or Fractal3DKind.ForceGraph => LSystem3DShader.Source,
            _ => ""
        };
        string rendering = kind == Fractal3DKind.HyperbolicHoneycomb ? HyperbolicHoneycombShader.Rendering : "";
        return ShaderSource.KindDefines + $"#define FRACTAL_KIND KIND_{shaderKind}\n" +
            ShaderSource.Load("Fractal3D.hlsl", ("ModeGeometry", geometry), ("ModeRendering", rendering),
                ("HybridProgram", kind == Fractal3DKind.BulbBoxHybrid ? ShaderSource.Load("BulbBoxHybrid.hlsl") : ""));
    }
}
