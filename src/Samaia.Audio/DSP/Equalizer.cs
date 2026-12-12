using Samaia.Core.Audio;

namespace Samaia.Audio.DSP;

/// <summary>Immutable biquad coefficient set, built off the real-time thread and swapped in atomically.</summary>
internal sealed class EqCoefficients
{
    // Per band: b0, b1, b2, a1, a2 (normalized by a0).
    public readonly double[] C;
    public readonly int Bands;
    public readonly float Preamp;

    EqCoefficients(double[] c, int bands, float preamp) { C = c; Bands = bands; Preamp = preamp; }

    public static EqCoefficients? Create(EqualizerSettings s, int sampleRate)
    {
        if (s.IsFlat) return null;
        var list = new List<double>();
        for (int b = 0; b < EqualizerSettings.BandHz.Count; b++)
        {
            double f = EqualizerSettings.BandHz[b], g = s.GainsDb[b];
            if (Math.Abs(g) < 0.05 || f >= sampleRate * 0.45) continue; // skip flat bands and bands near Nyquist
            // RBJ cookbook peaking EQ, Q = √2 (one octave bandwidth).
            double A = Math.Pow(10, g / 40), w = 2 * Math.PI * f / sampleRate, alpha = Math.Sin(w) / (2 * Math.Sqrt(2));
            double cos = Math.Cos(w), a0 = 1 + alpha / A;
            list.AddRange([(1 + alpha * A) / a0, -2 * cos / a0, (1 - alpha * A) / a0, -2 * cos / a0, (1 - alpha / A) / a0]);
        }
        return new EqCoefficients(list.ToArray(), list.Count / 5, (float)Math.Pow(10, s.PreampDb / 20));
    }
}

/// <summary>Real-time EQ + limiter state for one output stream. Allocation-free in <see cref="Process"/>.</summary>
internal sealed class OutputDsp(int sampleRate, int channels)
{
    const int MaxBands = 10;
    readonly double[] _z = new double[MaxBands * 8 * 2]; // z1,z2 per band per channel (up to 8 channels)
    EqCoefficients? _active;
    volatile EqCoefficients? _pending;
    volatile bool _pendingSet;

    // Limiter: instant attack, ~80 ms release, stereo-linked. Only engages above the ceiling.
    const float Ceiling = 0.98f;
    readonly float _release = (float)(1 - Math.Exp(-1.0 / (0.08 * sampleRate)));
    float _limitGain = 1f;

    /// <summary>Called from any thread; picked up at the next render frame.</summary>
    public void SetEqualizer(EqualizerSettings s)
    {
        _pending = EqCoefficients.Create(s, sampleRate);
        _pendingSet = true;
    }

    /// <summary>Applies EQ to one interleaved frame (pre-volume).</summary>
    public void ProcessEq(Span<float> frame)
    {
        if (_pendingSet)
        {
            _pendingSet = false;
            var next = _pending;
            // Keep filter memory across preset changes only when the band layout is the same; otherwise reset (no ringing from stale state).
            if (next is null || _active is null || next.Bands != _active.Bands) Array.Clear(_z);
            _active = next;
        }
        if (_active is not { } eq) return;
        var c = eq.C;
        for (int ch = 0; ch < channels && ch < 8; ch++)
        {
            double x = frame[ch] * eq.Preamp;
            for (int b = 0; b < eq.Bands; b++)
            {
                int k = b * 5, z = (b * 8 + ch) * 2;
                double y = c[k] * x + _z[z];
                _z[z] = c[k + 1] * x - c[k + 3] * y + _z[z + 1];
                _z[z + 1] = c[k + 2] * x - c[k + 4] * y;
                x = y;
            }
            frame[ch] = (float)x;
        }
    }

    /// <summary>Final safety limiter (post-volume). Identity while the signal stays under the ceiling.</summary>
    public void ProcessLimiter(Span<float> frame)
    {
        float peak = 0f;
        for (int ch = 0; ch < frame.Length; ch++) peak = MathF.Max(peak, MathF.Abs(frame[ch]));
        // Recover first, then clamp, so the applied gain never lets this frame exceed the ceiling.
        if (_limitGain < 1f) _limitGain = MathF.Min(1f, _limitGain + (1f - _limitGain) * _release);
        if (peak * _limitGain > Ceiling) _limitGain = Ceiling / peak * 0.9999f;
        if (_limitGain < 1f) for (int ch = 0; ch < frame.Length; ch++) frame[ch] *= _limitGain;
    }

    public void Reset() { Array.Clear(_z); _limitGain = 1f; }
}
