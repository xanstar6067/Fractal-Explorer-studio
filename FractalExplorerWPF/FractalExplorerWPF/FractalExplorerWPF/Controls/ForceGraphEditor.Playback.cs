using System.Numerics;
using FractalExplorerWPF.Core.Graphs;
using FractalExplorerWPF.Models;

namespace FractalExplorerWPF.Controls;

public partial class ForceGraphEditor
{
    private const double PlaybackDelaySteps = 6;
    private const int MaxPlaybackSamples = 24;
    private readonly List<ForceGraphSettings> _layoutSamples = [];
    // Fractional simulation step relative to the oldest retained sample.
    private double _layoutPlaybackOffset;

    private void PublishLayout(ForceGraphSettings before, ForceGraphSettings after)
    {
        if (_layoutSamples.Count == 0 || !ReferenceEquals(_layoutSamples[^1].Particles, before.Particles))
        {
            _layoutSamples.Clear();
            _layoutSamples.Add(before);
            _layoutPlaybackOffset = -PlaybackDelaySteps;
        }

        _layoutSamples.Add(after);
        if (_layoutSamples.Count > MaxPlaybackSamples)
        {
            _layoutPlaybackOffset = Math.Max(0, _layoutPlaybackOffset - (_layoutSamples[1].Step - _layoutSamples[0].Step));
            _layoutSamples.RemoveAt(0);
        }
    }

    internal bool AdvanceLayoutPlayback(double elapsed)
    {
        if (!IsPlaying || _layoutSamples.Count < 2 || !ReferenceEquals(_layoutSamples[^1].Particles, _state.Particles))
            return false;

        var first = _layoutSamples[0];
        double latest = _layoutSamples[^1].Step - first.Step;
        double previous = Math.Max(0, _layoutPlaybackOffset);
        // Keep a small lead for interpolation. If work runs slower than real time, ease
        // the playback rate down instead of repeatedly running into the newest sample.
        double stepRate = Math.Min(ForceGraphSimulation.StepsPerSecond, 1000 / Math.Max(.1, _stepMilliseconds));
        _layoutPlaybackOffset = Math.Min(latest, _layoutPlaybackOffset + elapsed * stepRate);
        if (latest - _layoutPlaybackOffset > 2 * PlaybackDelaySteps)
            _layoutPlaybackOffset = latest - PlaybackDelaySteps;

        bool changed = Math.Max(0, _layoutPlaybackOffset) > previous;
        while (_layoutSamples.Count > 1 && _layoutPlaybackOffset >= _layoutSamples[1].Step - _layoutSamples[0].Step)
        {
            _layoutPlaybackOffset -= _layoutSamples[1].Step - _layoutSamples[0].Step;
            _layoutSamples.RemoveAt(0);
        }
        return changed;
    }

    internal ForceGraphSettings CaptureLayoutFrame(ForceGraphSettings state)
    {
        if (!IsPlaying || _layoutSamples.Count == 0 || !ReferenceEquals(_layoutSamples[^1].Particles, state.Particles))
            return state;

        var before = _layoutSamples[0];
        if (_layoutPlaybackOffset <= 0 || _layoutSamples.Count == 1)
            return state with { Particles = before.Particles, Step = before.Step };

        var after = _layoutSamples[1];
        float fraction = (float)(_layoutPlaybackOffset / (after.Step - before.Step));
        var particles = new GraphParticle[before.Particles.Length];
        for (int i = 0; i < particles.Length; i++)
        {
            var start = before.Particles[i];
            var end = after.Particles[i];
            particles[i] = end.Pinned || start == end ? end : GraphParticle.At(
                Vector3.Lerp(start.Position, end.Position, fraction),
                Vector3.Lerp(start.Velocity, end.Velocity, fraction));
        }
        return state with { Particles = particles, Step = before.Step + (long)_layoutPlaybackOffset };
    }
}
