using System.Numerics;
using FractalExplorerWPF.Models;
using Vortice.Direct3D11;

namespace FractalExplorerWPF.Core.Rendering3D;

public sealed partial class Fractal3DRenderer
{
    private (Fractal3DKind Kind, object Key)? _sphereGeometry;
    private ID3D11ShaderResourceView? _sphereNodes, _sphereLeaves, _spheres;
    private float _sphereRadius;

    private void PrepareSphereSurface(Fractal3DState state, CancellationToken token, ref FrameConstants constants)
    {
        var mode = Fractal3DCatalog.Mode(state.Kind);
        if (mode.SphereGeometryKey(state) is not { } key) return;
        if (_sphereGeometry is not { } previous || !previous.Equals((state.Kind, key)))
        {
            var ordered = mode.BuildSphereSurface(state);
            float radius = 0;
            foreach (var leaf in ordered)
            {
                var sphere = leaf.Sphere;
                radius = Math.Max(radius, new Vector3(sphere.X, sphere.Y, sphere.Z).Length() + sphere.W);
            }

            var (nodes, leafEnds) = SurfaceBvh<SphereSurface>.Build(ordered, token);
            var leaves = new Vector4[ordered.Length];
            var spheres = new Vector4[ordered.Length];
            for (int i = 0; i < ordered.Length; i++)
            {
                spheres[i] = ordered[i].Sphere;
                leaves[i] = new(ordered[i].PaletteValue, 0, ordered[i].Selection, leafEnds[i] ? 1 : 0);
            }
            token.ThrowIfCancellationRequested();
            ID3D11ShaderResourceView? nodeView = null, leafView = null, sphereView = null;
            try
            {
                nodeView = CreateView(nodes);
                leafView = CreateView(leaves);
                sphereView = CreateView(spheres);
            }
            catch
            {
                nodeView?.Dispose();
                leafView?.Dispose();
                sphereView?.Dispose();
                throw;
            }
            DisposeSphereSurface();
            (_sphereNodes, _sphereLeaves, _spheres) = (nodeView, leafView, sphereView);
            _sphereGeometry = (state.Kind, key);
            _sphereRadius = radius;
        }

        constants.ShapeA.X = _sphereRadius;
        _context!.PSSetShaderResource(2, _sphereNodes!);
        _context.PSSetShaderResource(3, _sphereLeaves!);
        _context.PSSetShaderResource(4, _spheres!);
    }

    private void DisposeSphereSurface()
    {
        _sphereNodes?.Dispose();
        _sphereLeaves?.Dispose();
        _spheres?.Dispose();
        (_sphereNodes, _sphereLeaves, _spheres) = (null, null, null);
        _sphereGeometry = null;
    }
}
