using System.Numerics;
using FractalExplorerWPF.Core.DoyleMath;
using FractalExplorerWPF.Models;
using Vortice.Direct3D11;

namespace FractalExplorerWPF.Core.Rendering3D;

public sealed partial class Fractal3DRenderer
{
    private DoyleSpirals3DSettings? _doyleGeometry;
    private ID3D11ShaderResourceView? _doyleNodes, _doyleLeaves, _doyleSpheres;
    private float _doyleRadius;

    private readonly record struct SphereLeaf(Vector4 Sphere, float Arm, int Selection) : ISurfaceBounds
    {
        public Vector3 Min => new Vector3(Sphere.X, Sphere.Y, Sphere.Z) - new Vector3(Sphere.W);
        public Vector3 Max => new Vector3(Sphere.X, Sphere.Y, Sphere.Z) + new Vector3(Sphere.W);
    }

    private void PrepareDoyleSpheres(Fractal3DState state, CancellationToken token, ref FrameConstants constants)
    {
        if (state.Kind != Fractal3DKind.DoyleSpirals3D || state.DoyleSpirals3D is not { } settings) return;
        if (_doyleGeometry != settings)
        {
            var packing = new DoyleSpherePacking(settings);
            var ordered = new SphereLeaf[packing.Spheres.Length];
            float radius = 0;
            for (int i = 0; i < ordered.Length; i++)
            {
                var sphere = packing.Spheres[i];
                var (arm, count) = packing.Planar.ArmColor(sphere.Index, mode: 1);
                int selection = sphere.Index == settings.Selected ? 2 : packing.Neighbors.Contains(sphere.Index) ? 1 : 0;
                ordered[i] = new(new Vector4(sphere.Center, (float)sphere.Radius), arm / (float)(count - 1), selection);
                radius = Math.Max(radius, sphere.Center.Length() + (float)sphere.Radius);
            }

            var (nodes, leafEnds) = SurfaceBvh<SphereLeaf>.Build(ordered, token);
            var leaves = new Vector4[ordered.Length];
            var spheres = new Vector4[ordered.Length];
            for (int i = 0; i < ordered.Length; i++)
            {
                spheres[i] = ordered[i].Sphere;
                leaves[i] = new(ordered[i].Arm, 0, ordered[i].Selection, leafEnds[i] ? 1 : 0);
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
            DisposeDoyleSpheres();
            (_doyleNodes, _doyleLeaves, _doyleSpheres) = (nodeView, leafView, sphereView);
            _doyleGeometry = settings;
            _doyleRadius = radius;
        }

        constants.ShapeA.X = _doyleRadius;
        _context!.PSSetShaderResource(2, _doyleNodes!);
        _context.PSSetShaderResource(3, _doyleLeaves!);
        _context.PSSetShaderResource(4, _doyleSpheres!);
    }

    private void DisposeDoyleSpheres()
    {
        _doyleNodes?.Dispose();
        _doyleLeaves?.Dispose();
        _doyleSpheres?.Dispose();
        (_doyleNodes, _doyleLeaves, _doyleSpheres) = (null, null, null);
        _doyleGeometry = null;
    }
}
