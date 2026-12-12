using Samaia.Audio.Abstractions;
using Samaia.Audio.DSP;

namespace Samaia.Audio.Playback;

/// <summary>
/// Real-time side of the engine: drains the ring, applies volume/mute and anti-click micro-fades,
/// and performs flushes requested by the worker after fading out. Allocation-free, lock-free.
/// </summary>
internal sealed class RenderMixer(SampleRing ring, int sampleRate, int channels, Action wakeWorker) : IAudioRenderSource
{
    const double FadeSeconds = 0.008;
    readonly float _step = (float)(1.0 / (FadeSeconds * sampleRate));

    float _fade;           // 0..1 transport fade (pause/seek micro-fades)
    float _gain;           // smoothed user volume
    volatile float _targetGain = 1f;
    volatile bool _paused = true;
    int _flushRequest, _flushAck;
    long _underruns;
    volatile bool _expectData;
    volatile float _level;

    public float TargetGain { set => _targetGain = value; }
    public OutputDsp Dsp { get; } = new(sampleRate, channels);
    public bool Paused { get => _paused; set => _paused = value; }
    /// <summary>When true, an empty ring while playing counts as an underrun (false at end of stream).</summary>
    public bool ExpectData { set => _expectData = value; }
    public long Underruns => Interlocked.Read(ref _underruns);
    /// <summary>RMS of the last callback after volume and DSP (0..~1). Written once per callback; safe to read from any thread.</summary>
    public float Level => _level;
    /// <summary>True once a pause fade has fully completed (safe to stop the device).</summary>
    public bool IsSilent => _paused && Volatile.Read(ref _fade) == 0f;

    public int RequestFlush() => Interlocked.Increment(ref _flushRequest);
    public bool IsFlushDone(int token) => Volatile.Read(ref _flushAck) >= token;

    /// <summary>Worker-side flush when the output is stopped (render thread not running).</summary>
    public void FlushStopped()
    {
        ring.DiscardAll();
        _fade = 0f;
        Dsp.Reset();
        Volatile.Write(ref _flushAck, Volatile.Read(ref _flushRequest));
    }

    public void Render(Span<float> buffer)
    {
        int flushReq = Volatile.Read(ref _flushRequest);
        bool flushing = flushReq != Volatile.Read(ref _flushAck);
        bool fadeOut = _paused || flushing;
        int frames = buffer.Length / channels;
        int i = 0;
        float sumSq = 0f;

        for (int f = 0; f < frames; f++)
        {
            if (fadeOut && _fade <= 0f)
            {
                if (flushing)
                {
                    ring.DiscardAll();
                    Volatile.Write(ref _flushAck, flushReq);
                    flushing = false;
                    fadeOut = _paused;
                    if (!fadeOut) { f--; continue; } // resume with a fade-in on fresh data
                }
                buffer[i..].Clear(); // paused & silent: hold position, output silence
                i = buffer.Length;
                break;
            }
            var frame = buffer.Slice(i, channels);
            if (ring.Read(frame) < channels)
            {
                frame.Clear();
                if (_expectData && !_paused) Interlocked.Increment(ref _underruns);
                // Ring empty: emit remaining silence for this callback.
                buffer[(i + channels)..].Clear();
                i = buffer.Length;
                break;
            }
            _fade = fadeOut ? MathF.Max(0f, _fade - _step) : MathF.Min(1f, _fade + _step);
            _gain += (_targetGain - _gain) * 0.002f;
            float g = _fade * _gain;
            Dsp.ProcessEq(frame);
            for (int c = 0; c < channels; c++) frame[c] *= g;
            Dsp.ProcessLimiter(frame);
            sumSq += frame[0] * frame[0];
            i += channels;
        }
        _level = frames > 0 ? MathF.Sqrt(sumSq / frames) : 0f;
        wakeWorker();
    }
}
