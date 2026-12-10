using FractalExplorerWPF.Models;
using System.Numerics;
using Vortice.Direct3D11;

namespace FractalExplorerWPF.Core.Rendering3D;

public sealed partial class Fractal3DRenderer
{
    private object? _triangleGeometryKey;
    private ID3D11ShaderResourceView? _triangleNodes, _triangleIndices, _triangleVertices;
    private float _triangleRadius;
    internal int ParametricSkippedSamples { get; private set; }
    internal int TriangleMeshBuilds { get; private set; }

    private void PrepareTriangleSurface(Fractal3DState state, CancellationToken token, ref FrameConstants constants)
    {
        if (Fractal3DCatalog.Mode(state.Kind).ShaderKind != Fractal3DKind.ParametricSurface) return;

        ParametricSurfaceSettings? parametric = null;
        object key;
        if (state.Kind == Fractal3DKind.Spidron3D)
        {
            var settings = state.Spidron3D ?? new();
            key = settings.Layout == Spidron3DLayout.Single ? settings with { GapPercent = 0 } : settings;
        }
        else
        {
            parametric = state.ParametricSurface ?? new();
            key = parametric.GeometryKey();
        }
        if (!Equals(key, _triangleGeometryKey))
        {
            TriangleSurfaceMesh mesh = key is Spidron3DSettings geometry
                ? Spidron3DMesh.Build(geometry, token)
                : ParametricSurfaceMesh.Build(parametric!, token);
            token.ThrowIfCancellationRequested();
            ID3D11ShaderResourceView? nodes = null, triangles = null, vertices = null;
            try
            {
                nodes = CreateView(mesh.Nodes);
                triangles = CreateView(mesh.Triangles);
                vertices = CreateView(mesh.Vertices);
            }
            catch
            {
                nodes?.Dispose();
                triangles?.Dispose();
                vertices?.Dispose();
                throw;
            }

            DisposeTriangleSurface();
            (_triangleNodes, _triangleIndices, _triangleVertices) = (nodes, triangles, vertices);
            _triangleRadius = mesh.Radius;
            ParametricSkippedSamples = mesh.SkippedSamples;
            _triangleGeometryKey = key;
            TriangleMeshBuilds++;
        }

        constants.ShapeA.X = _triangleRadius;
        _context!.PSSetShaderResource(2, _triangleNodes!);
        _context.PSSetShaderResource(3, _triangleIndices!);
        _context.PSSetShaderResource(4, _triangleVertices!);
    }

    private ID3D11ShaderResourceView CreateView(Vector4[] data)
    {
        using var buffer = CreateLSystemBuffer(data);
        return _device!.CreateShaderResourceView(buffer);
    }

    private void DisposeTriangleSurface()
    {
        _triangleNodes?.Dispose();
        _triangleIndices?.Dispose();
        _triangleVertices?.Dispose();
        _triangleNodes = _triangleIndices = _triangleVertices = null;
        _triangleGeometryKey = null;
    }
}
