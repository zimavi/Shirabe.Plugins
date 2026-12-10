using System.Runtime.CompilerServices;

using Shirabe.Plugins;

namespace LowPass;

/// <summary>The value the audio thread reads. A volatile field: no lock, and the audio thread sees a change at its next block.</summary>
public sealed class LowPassParameters
{
    public volatile float CutoffHz = (float)LowPassPlugin.DefaultCutoffHz;
}

/// <summary>
/// A one-pole low-pass filter per channel. Everything that allocates happens in <see cref="Prepare"/>; <see cref="Process"/>
/// and <see cref="Reset"/> run on the audio thread, are marked <see cref="RealTimeSafeAttribute"/> and are checked by the
/// analyzer when the project builds. Try putting a <c>new float[1]</c> in <see cref="Process"/> and build.
/// </summary>
public sealed class LowPassProcessor(LowPassParameters parameters) : IDspProcessor
{
    private float[] _state = [];
    private int _channels = 2;
    private float _sampleRate = 48_000;
    private float _cutoff;
    private float _alpha = 1;

    public void Prepare(DspFormat format, int maxFrames)
    {
        _channels = format.Channels;
        _sampleRate = format.SampleRate;
        _state = new float[format.Channels]; // here, not in Process
        _cutoff = 0; // so that the first block works the coefficient out
    }

    // AggressiveOptimization: compiled fully optimized before its first call, so slow unoptimized code never runs on the audio thread.
    [RealTimeSafe, MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public void Process(Span<float> interleaved)
    {
        var cutoff = parameters.CutoffHz;
        if (cutoff != _cutoff)
        {
            _cutoff = cutoff;
            _alpha = 1f - MathF.Exp(-MathF.Tau * cutoff / _sampleRate);
        }

        var channels = _channels;
        var state = _state;
        for (var frame = 0; frame + channels <= interleaved.Length; frame += channels)
        {
            for (var channel = 0; channel < channels; channel++)
            {
                state[channel] += _alpha * (interleaved[frame + channel] - state[channel]);
                interleaved[frame + channel] = state[channel];
            }
        }
    }

    [RealTimeSafe, MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public void Reset() => Array.Clear(_state);

    public void Dispose()
    {
    }
}
