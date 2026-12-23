using System.Runtime.InteropServices;
using FractalExplorerWPF.Core.PercolationMath;
using FractalExplorerWPF.Infrastructure;
using FractalExplorerWPF.Models;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace FractalExplorerWPF.Core.Rendering3D;

public sealed partial class Fractal3DRenderer
{
    private ID3D11PixelShader? _ifsPixelShader;
    private ID3D11PixelShader? _percolationPixelShader;
    internal (Percolation3DSettings Settings, Percolation3DStatistics Statistics)? PercolationField { get; private set; }
    private static ShaderCacheEntry PercolationPixelEntry() =>
        new("percolation3d-pixel", VolumeShader.Build(Fractal3DKind.Percolation3D), "PSMain", "ps_5_0");
    private ID3D11PixelShader? _flamePixelShader;
    private ID3D11PixelShader? _buddhabrotPixelShader;
    private Buddhabrot4DOrbitCloud? _buddhabrotCloud;
    internal int BuddhabrotSamplingBuilds { get; private set; }
    private ID3D11PixelShader? _dlaPixelShader;
    private ID3D11PixelShader? _kobayashiPixelShader;
    private ID3D11PixelShader? _excitablePixelShader;
    private ID3D11PixelShader? _ginzburgLandauPixelShader;
    private ID3D11PixelShader? _swiftHohenbergPixelShader;
    private ID3D11PixelShader? _phaseFieldCrystalPixelShader;
    private ID3D11PixelShader? _grayScottPixelShader;
    private ID3D11PixelShader? _leniaPixelShader;
    private ID3D11PixelShader? _physarumPixelShader;
    private ID3D11PixelShader? _turingPixelShader;
    private ID3D11PixelShader? _lbmPixelShader;
    private ID3D11PixelShader? _cahnHilliardPixelShader;
    private int _volumeSide;
    private Dla3DCluster? _dlaCluster;
    private Format _volumeFormat;
    // Metadata belongs to the uploaded volume, not to an unfinished/canceled growth batch.
    public int DlaParticleCount { get; private set; }
    public bool DlaBoundaryReached { get; private set; }
    public double DlaRadius { get; private set; }
    private ID3D11SamplerState? _ifsSampler;
    private ID3D11Texture3D? _ifsVolumeTexture;
    private ID3D11ShaderResourceView? _ifsVolumeView;
    private Fractal3DState? _ifsVolumeState;

    private ID3D11PixelShader GetIfsPixelShader(Fractal3DKind kind)
    {
        if (kind == Fractal3DKind.StandingWaves)
            return _standingWavePixel ??= _device!.CreatePixelShader(Compile(StandingWavePixelEntry()).Span);
        if (kind == Fractal3DKind.Percolation3D)
            return _percolationPixelShader ??= _device!.CreatePixelShader(Compile(PercolationPixelEntry()).Span);
        if (kind == Fractal3DKind.QuantumOrbitals)
            return _orbitalPixel ??= _device!.CreatePixelShader(Compile(OrbitalPixelEntry()).Span);
        if (kind == Fractal3DKind.Newton3D)
            return _newtonPixel ??= _device!.CreatePixelShader(Compile(NewtonPixelShaderEntry()).Span);
        if (kind == Fractal3DKind.Lyapunov3D)
            return _lyapunovPixel ??= _device!.CreatePixelShader(Compile(LyapunovPixelShaderEntry()).Span);
        if (kind == Fractal3DKind.Lenia3D)
            return _leniaPixelShader ??= _device!.CreatePixelShader(Compile(LeniaPixelShaderEntry()).Span);
        if (kind == Fractal3DKind.Physarum3D)
            return _physarumPixelShader ??= _device!.CreatePixelShader(Compile(PhysarumPixelShaderEntry()).Span);
        if (kind == Fractal3DKind.Kobayashi3D)
            return _kobayashiPixelShader ??= _device!.CreatePixelShader(Compile(KobayashiPixelShaderEntry()).Span);
        if (kind == Fractal3DKind.Excitable3D)
            return _excitablePixelShader ??= _device!.CreatePixelShader(Compile(ExcitablePixelShaderEntry()).Span);
        if (kind == Fractal3DKind.GinzburgLandau3D)
            return _ginzburgLandauPixelShader ??= _device!.CreatePixelShader(Compile(GinzburgLandauPixelShaderEntry()).Span);
        if (kind == Fractal3DKind.SwiftHohenberg3D)
            return _swiftHohenbergPixelShader ??= _device!.CreatePixelShader(Compile(SwiftHohenbergPixelShaderEntry()).Span);
        if (kind == Fractal3DKind.PhaseFieldCrystal3D)
            return _phaseFieldCrystalPixelShader ??= _device!.CreatePixelShader(Compile(PhaseFieldCrystalPixelShaderEntry()).Span);
        if (kind == Fractal3DKind.GrayScott3D)
            return _grayScottPixelShader ??= _device!.CreatePixelShader(Compile(GrayScottPixelShaderEntry()).Span);
        if (kind == Fractal3DKind.Lbm3D)
            return _lbmPixelShader ??= _device!.CreatePixelShader(Compile(LbmPixelShaderEntry()).Span);
        if (kind == Fractal3DKind.CahnHilliard3D)
            return _cahnHilliardPixelShader ??= _device!.CreatePixelShader(Compile(CahnHilliardPixelShaderEntry()).Span);
        if (kind == Fractal3DKind.Turing3D)
            return _turingPixelShader ??= _device!.CreatePixelShader(Compile(TuringPixelShaderEntry()).Span);
        if (kind == Fractal3DKind.Buddhabrot4D)
            return _buddhabrotPixelShader ??= _device!.CreatePixelShader(Compile(BuddhabrotPixelShaderEntry()).Span);
        if (kind == Fractal3DKind.Dla3D)
            return _dlaPixelShader ??= _device!.CreatePixelShader(Compile(DlaPixelShaderEntry()).Span);
        if (kind == Fractal3DKind.Lichtenberg3D)
            return _lichtenbergPixelShader ??= _device!.CreatePixelShader(Compile(LichtenbergPixelShaderEntry()).Span);
        if (kind == Fractal3DKind.Flame3D)
            return _flamePixelShader ??= _device!.CreatePixelShader(Compile(FlamePixelShaderEntry()).Span);
        if (_ifsPixelShader is not null) return _ifsPixelShader;
        _ifsPixelShader = _device!.CreatePixelShader(Compile(IfsPixelShaderEntry()).Span);
        return _ifsPixelShader;
    }

    private ID3D11SamplerState GetIfsSampler() =>
        _ifsSampler ??= _device!.CreateSamplerState(
            new SamplerDescription(Filter.MinMagMipLinear, TextureAddressMode.Clamp));

    /// <summary>Объём для трассировки: Ляпунов и моделирования живут на ГП, остальные строятся на ЦП и загружаются.</summary>
    private ID3D11ShaderResourceView EnsureDensityVolume(Fractal3DState state, CancellationToken token,
        IProgress<int>? progress = null)
    {
        if (state.Kind == Fractal3DKind.StandingWaves) return StandingWaveVolumeView(state, token);
        if (state.Kind == Fractal3DKind.QuantumOrbitals) return OrbitalVolumeView(state, token, progress);
        if (state.Kind == Fractal3DKind.Newton3D) return NewtonVolumeView(state, token, progress);
        if (state.Kind == Fractal3DKind.Lyapunov3D) return LyapunovVolumeView(state, token, progress);
        if (SimulationVolumeView(state, token) is { } simulation) return simulation;
        EnsureIfsVolume(state, token);
        return _ifsVolumeView!;
    }

    private void EnsureIfsVolume(Fractal3DState state, CancellationToken token)
    {
        if (_ifsVolumeState is not null && SameVolumeGeometry(_ifsVolumeState, state)) return;
        Percolation3DSettings? percolation = state.Kind == Fractal3DKind.Percolation3D ? state.Percolation3D ?? new() : null;
        bool colorVolume = state.Kind is Fractal3DKind.Flame3D or Fractal3DKind.Buddhabrot4D;
        bool ageVolume = state.Kind is Fractal3DKind.Dla3D or Fractal3DKind.Lichtenberg3D;
        int side = percolation?.Size ?? (colorVolume ? Flame3DVolume.Side : ageVolume ? Dla3DVolume.Side : Ifs3DVolume.Side);
        int bytesPerCell = percolation is not null ? 4 : colorVolume ? 8 : ageVolume ? 2 : 1;
        Format format = percolation is not null ? Format.R8G8B8A8_UInt :
            colorVolume ? Format.R16G16B16A16_Float : ageVolume ? Format.R8G8_UNorm : Format.R8_UNorm;
        Percolation3DStatistics? statistics = null;
        byte[] voxels;
        if (percolation is not null)
            (voxels, statistics) = Percolation3DVolume.Build(percolation, token);
        else voxels = state.Kind switch
        {
            Fractal3DKind.Buddhabrot4D => BuildBuddhabrotVolume(state, token),
            Fractal3DKind.Dla3D => BuildDlaVolume(state, token),
            Fractal3DKind.Lichtenberg3D => BuildLichtenbergVolume(state, token),
            Fractal3DKind.Flame3D => Flame3DVolume.Build(state, token),
            Fractal3DKind.StrangeAttractor => Attractor3DVolume.Build(state, token),
            _ => Ifs3DVolume.Build(state, token)
        };
        token.ThrowIfCancellationRequested();
        // Once upload starts, an allocation/map failure must not leave a valid-looking
        // snapshot pointing at a replaced or partially updated texture.
        _ifsVolumeState = null;
        PercolationField = null;

        if (_ifsVolumeTexture is not null && (_volumeFormat != format || _volumeSide != side))
        {
            _context!.PSSetShaderResource(0, null!);
            _ifsVolumeView?.Dispose(); _ifsVolumeTexture.Dispose();
            _ifsVolumeView = null; _ifsVolumeTexture = null;
        }
        if (_ifsVolumeTexture is null)
        {
            _ifsVolumeTexture = _device!.CreateTexture3D(new Texture3DDescription
            {
                Width = (uint)side,
                Height = (uint)side,
                Depth = (uint)side,
                MipLevels = 1,
                Format = format,
                Usage = ResourceUsage.Dynamic,
                BindFlags = BindFlags.ShaderResource,
                CPUAccessFlags = CpuAccessFlags.Write
            });
            _ifsVolumeView = _device.CreateShaderResourceView(_ifsVolumeTexture);
        }

        ID3D11DeviceContext context = _context!;
        MappedSubresource mapped = context.Map(_ifsVolumeTexture, 0, MapMode.WriteDiscard);
        try
        {
            int rowBytes = side * bytesPerCell;
            if (mapped.RowPitch == rowBytes && mapped.DepthPitch == rowBytes * side)
            {
                Marshal.Copy(voxels, 0, mapped.DataPointer, voxels.Length);
            }
            else
            {
                for (int z = 0; z < side; z++)
                for (int y = 0; y < side; y++)
                {
                    nint destination = IntPtr.Add(mapped.DataPointer, checked((int)(z * mapped.DepthPitch + y * mapped.RowPitch)));
                    Marshal.Copy(voxels, (z * side + y) * rowBytes, destination, rowBytes);
                }
            }
        }
        finally { context.Unmap(_ifsVolumeTexture, 0); }
        _volumeFormat = format;
        _volumeSide = side;
        _ifsVolumeState = state.Clone();
        PercolationField = percolation is not null && statistics is not null ? (percolation, statistics) : null;
        if (state.Kind == Fractal3DKind.Lichtenberg3D)
        {
            LichtenbergDisplayedField = _lichtenberg!.Snapshot();
            _lichtenbergAnchor = LichtenbergDisplayedField;
            LichtenbergBoundaryReached = _lichtenberg.BoundaryReached;
            _ifsVolumeState.Lichtenberg = state.Lichtenberg with
                { Field = LichtenbergDisplayedField, SegmentCount = LichtenbergDisplayedField.Count };
        }
        if (state.Kind == Fractal3DKind.Dla3D)
        {
            DlaParticleCount = _dlaCluster!.Count;
            DlaBoundaryReached = _dlaCluster.BoundaryReached;
            DlaRadius = _dlaCluster.Radius / (Dla3DVolume.Side / 2d);
        }
    }

    private byte[] BuildDlaVolume(Fractal3DState state, CancellationToken token)
    {
        Dla3DSettings settings = (state.Dla ?? new()).Normalized();
        if (_dlaCluster is null || !_dlaCluster.Settings.SameGrowth(settings) || _dlaCluster.Count > settings.ParticleCount)
            _dlaCluster = new(settings);
        _dlaCluster.GrowTo(settings.ParticleCount, token);
        return Dla3DVolume.Build(_dlaCluster, token);
    }

    private byte[] BuildBuddhabrotVolume(Fractal3DState state, CancellationToken token)
    {
        var settings = state.Buddhabrot ?? new();
        settings.Validate();
        if (_buddhabrotCloud is null || !_buddhabrotCloud.Settings.SameSampling(settings))
        {
            var cloud = Buddhabrot4DOrbitCloud.Build(settings, token);
            token.ThrowIfCancellationRequested();
            _buddhabrotCloud = cloud;
            BuddhabrotSamplingBuilds++;
        }
        return Buddhabrot4DVolume.Build(_buddhabrotCloud, settings, token);
    }

    internal static bool SameVolumeGeometry(Fractal3DState first, Fractal3DState second)
    {
        if (first.Kind != second.Kind) return false;
        if (first.Kind == Fractal3DKind.Percolation3D)
            return (first.Percolation3D ?? new()).SameField(second.Percolation3D ?? new());
        if (first.Kind == Fractal3DKind.Lyapunov3D) return first.Lyapunov.SameField(second.Lyapunov);
        if (first.Kind == Fractal3DKind.Lichtenberg3D)
            return first.Lichtenberg.SameGrowth(second.Lichtenberg) &&
                first.Lichtenberg.SegmentCount == second.Lichtenberg.SegmentCount &&
                (ReferenceEquals(first.Lichtenberg.Field, second.Lichtenberg.Field) ||
                 first.Lichtenberg.Field is null && second.Lichtenberg.Field is null);
        if (first.Kind == Fractal3DKind.Kobayashi3D)
            return first.Kobayashi.Live == second.Kobayashi.Live && first.Kobayashi.SameEvolution(second.Kobayashi);
        if (first.Kind == Fractal3DKind.Excitable3D)
            return first.Excitable.Live == second.Excitable.Live && first.Excitable.SameEvolution(second.Excitable);
        if (first.Kind == Fractal3DKind.GinzburgLandau3D)
            return first.GinzburgLandau.Live == second.GinzburgLandau.Live && first.GinzburgLandau.SameEvolution(second.GinzburgLandau);
        if (first.Kind == Fractal3DKind.SwiftHohenberg3D)
            return first.SwiftHohenberg.Live == second.SwiftHohenberg.Live && first.SwiftHohenberg.SameEvolution(second.SwiftHohenberg);
        if (first.Kind == Fractal3DKind.PhaseFieldCrystal3D)
            return first.PhaseFieldCrystal.Live == second.PhaseFieldCrystal.Live && first.PhaseFieldCrystal.SameEvolution(second.PhaseFieldCrystal);
        if (first.Kind == Fractal3DKind.GrayScott3D)
            return first.GrayScott.Live == second.GrayScott.Live && first.GrayScott.SameEvolution(second.GrayScott);
        if (first.Kind == Fractal3DKind.Lenia3D)
            return first.Lenia.Live == second.Lenia.Live && first.Lenia.SameEvolution(second.Lenia);
        if (first.Kind == Fractal3DKind.Lbm3D)
            return first.Lbm.Live == second.Lbm.Live && first.Lbm.SameEvolution(second.Lbm);
        if (first.Kind == Fractal3DKind.CahnHilliard3D)
            return first.CahnHilliard.Live == second.CahnHilliard.Live && first.CahnHilliard.SameEvolution(second.CahnHilliard);
        if (first.Kind == Fractal3DKind.Turing3D)
            return first.Turing.Live == second.Turing.Live && first.Turing.SameEvolution(second.Turing);
        if (first.Kind == Fractal3DKind.Buddhabrot4D)
            return (first.Buddhabrot ?? new()).SameVolume(second.Buddhabrot ?? new());
        if (first.Kind == Fractal3DKind.Dla3D)
        {
            Dla3DSettings a = (first.Dla ?? new()).Normalized(), b = (second.Dla ?? new()).Normalized();
            return a.SameGrowth(b) && a.ParticleCount == b.ParticleCount;
        }
        if (first.Kind == Fractal3DKind.Flame3D)
        {
            var a = first.Flame; var b = second.Flame;
            return first.Iterations == second.Iterations && a.Seed == b.Seed && a.Warmup == b.Warmup &&
                a.Transforms.Count == b.Transforms.Count && a.Transforms.Zip(b.Transforms).All(pair =>
                    pair.First.Weight == pair.Second.Weight && pair.First.Variation == pair.Second.Variation &&
                    pair.First.Amount == pair.Second.Amount && pair.First.ColorSpeed == pair.Second.ColorSpeed &&
                    pair.First.Color == pair.Second.Color &&
                    Flame3DSettings.Values(pair.First.Map).SequenceEqual(Flame3DSettings.Values(pair.Second.Map)));
        }
        if (first.Kind == Fractal3DKind.StrangeAttractor)
        {
            Attractor3DSettings a = first.Attractor, b = second.Attractor;
            return first.Iterations == second.Iterations && a.System == b.System &&
                a.A == b.A && a.B == b.B && a.C == b.C && a.D == b.D && a.E == b.E && a.F == b.F &&
                a.TimeStep == b.TimeStep && a.StartX == b.StartX && a.StartY == b.StartY && a.StartZ == b.StartZ;
        }
        if (first.Iterations != second.Iterations || first.IfsTransforms.Count != second.IfsTransforms.Count)
            return false;
        for (int i = 0; i < first.IfsTransforms.Count; i++)
        {
            Ifs3DTransform a = first.IfsTransforms[i], b = second.IfsTransforms[i];
            if (a.M11 != b.M11 || a.M12 != b.M12 || a.M13 != b.M13 ||
                a.M21 != b.M21 || a.M22 != b.M22 || a.M23 != b.M23 ||
                a.M31 != b.M31 || a.M32 != b.M32 || a.M33 != b.M33 ||
                a.Tx != b.Tx || a.Ty != b.Ty || a.Tz != b.Tz || a.Probability != b.Probability)
                return false;
        }
        return true;
    }

    private void DisposeIfsResources()
    {
        _ifsVolumeView?.Dispose();
        _ifsVolumeTexture?.Dispose();
        _ifsPixelShader?.Dispose();
        _flamePixelShader?.Dispose();
        _buddhabrotPixelShader?.Dispose();
        _buddhabrotCloud = null;
        _dlaPixelShader?.Dispose();
        _lichtenbergPixelShader?.Dispose();
        _lichtenberg?.Dispose(); _lichtenberg = null;
        _lichtenbergOrigin = _lichtenbergAnchor = null;
        LichtenbergDisplayedField = null;
        _grayScottPixelShader?.Dispose();
        _kobayashiPixelShader?.Dispose();
        _excitablePixelShader?.Dispose(); _excitablePixelShader = null;
        _ginzburgLandauPixelShader?.Dispose(); _ginzburgLandauPixelShader = null;
        _swiftHohenbergPixelShader?.Dispose(); _swiftHohenbergPixelShader = null;
        _phaseFieldCrystalPixelShader?.Dispose(); _phaseFieldCrystalPixelShader = null;
        _turingPixelShader?.Dispose();
        _lbmPixelShader?.Dispose();
        _cahnHilliardPixelShader?.Dispose();
        _leniaPixelShader?.Dispose();
        DisposeLyapunov();
        DisposeOrbitals();
        DisposeStandingWaves();
        _percolationPixelShader?.Dispose();
        PercolationField = null;
        DisposeNewton();
        _physarumPixelShader?.Dispose();
        DisposeSimulationPreviews();
        _dlaCluster = null;
        _ifsSampler?.Dispose();
        _ifsVolumeState = null;
    }
}
