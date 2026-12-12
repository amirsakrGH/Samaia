using System.Collections.Concurrent;
using Samaia.Core.Audio;
using Samaia.Core.Persistence;

namespace Samaia.Audio.DSP;

/// <summary>ITU-R BS.1770-4 integrated loudness (K-weighted, 400 ms blocks with 75 % overlap, −70 LUFS absolute and −10 LU relative gates).</summary>
public static class LoudnessMeter
{
    public static LoudnessInfo Measure(IAudioDecoder decoder, CancellationToken ct)
    {
        int rate = decoder.SampleRate, ch = decoder.Channels;
        int used = Math.Min(ch, 2); // front L/R (mono is played on both speakers, so it counts twice)
        var shelf = new Biquad[used];
        var pass = new Biquad[used];
        for (int c = 0; c < used; c++) { shelf[c] = Biquad.HighShelf(rate, 1681.9744509555319, 3.99984385397, 0.7071752369554193); pass[c] = Biquad.HighPass(rate, 38.13547087613982, 0.5003270373253953); }

        int step = rate / 10;               // 100 ms hop
        var stepEnergy = new List<double>(); // mean-square sum over channels per 100 ms step
        double acc = 0, peak = 0;
        int inStep = 0;
        var buf = new float[4096 * ch];
        int n;
        while ((n = decoder.Read(buf)) > 0)
        {
            ct.ThrowIfCancellationRequested();
            for (int f = 0; f < n / ch; f++)
            {
                double e = 0;
                for (int c = 0; c < used; c++)
                {
                    double x = buf[f * ch + c];
                    peak = Math.Max(peak, Math.Abs(x));
                    double y = pass[c].Process(shelf[c].Process(x));
                    e += y * y;
                }
                if (ch == 1) e *= 2;
                acc += e;
                if (++inStep == step) { stepEnergy.Add(acc / step); acc = 0; inStep = 0; }
            }
        }
        // 400 ms blocks = 4 consecutive steps.
        var blocks = new List<double>();
        for (int i = 0; i + 4 <= stepEnergy.Count; i++) blocks.Add((stepEnergy[i] + stepEnergy[i + 1] + stepEnergy[i + 2] + stepEnergy[i + 3]) / 4);
        static double Lufs(double ms) => -0.691 + 10 * Math.Log10(ms);
        var abs = blocks.Where(b => b > 0 && Lufs(b) > -70).ToList();
        if (abs.Count == 0) return new LoudnessInfo(-70, peak);
        double relGate = Lufs(abs.Average()) - 10;
        var rel = abs.Where(b => Lufs(b) > relGate).ToList();
        return new LoudnessInfo(Lufs(rel.Average()), peak);
    }

    struct Biquad
    {
        double _b0, _b1, _b2, _a1, _a2, _z1, _z2;

        public double Process(double x)
        {
            double y = _b0 * x + _z1;
            _z1 = _b1 * x - _a1 * y + _z2;
            _z2 = _b2 * x - _a2 * y;
            return y;
        }

        // Rate-independent K-weighting design (as in libebur128); reproduces the BS.1770 48 kHz reference coefficients.
        public static Biquad HighShelf(int rate, double fc, double gainDb, double q)
        {
            double K = Math.Tan(Math.PI * fc / rate), Vh = Math.Pow(10, gainDb / 20), Vb = Math.Pow(Vh, 0.4996667741545416);
            double a0 = 1 + K / q + K * K;
            return new Biquad
            {
                _b0 = (Vh + Vb * K / q + K * K) / a0,
                _b1 = 2 * (K * K - Vh) / a0,
                _b2 = (Vh - Vb * K / q + K * K) / a0,
                _a1 = 2 * (K * K - 1) / a0,
                _a2 = (1 - K / q + K * K) / a0,
            };
        }

        public static Biquad HighPass(int rate, double fc, double q)
        {
            double K = Math.Tan(Math.PI * fc / rate), a0 = 1 + K / q + K * K;
            return new Biquad { _b0 = 1, _b1 = -2, _b2 = 1, _a1 = 2 * (K * K - 1) / a0, _a2 = (1 - K / q + K * K) / a0 };
        }
    }
}

/// <summary>
/// Loudness normalization gains: measured once per file content (in the background, lowest priority, one file at a time),
/// cached in the database, served to the engine from memory.
/// </summary>
public sealed class LoudnessNormalizer(IAudioDecoderFactory decoders, ILoudnessRepository store, Func<string, string?> fileKey) : ITrackGainProvider
{
    /// <summary>Reference level (ReplayGain 2.0 / EBU-ish for music players).</summary>
    public const double TargetLufs = -18;
    readonly ConcurrentDictionary<string, double> _gains = new(StringComparer.OrdinalIgnoreCase);
    readonly ConcurrentDictionary<string, Task> _inFlight = new(StringComparer.OrdinalIgnoreCase);
    readonly SemaphoreSlim _one = new(1, 1);

    public double? GetGainDb(string path) => _gains.TryGetValue(path, out var g) ? g : null;

    /// <summary>Gain that reaches the target without pushing the sample peak over full scale.</summary>
    public static double GainFor(LoudnessInfo info)
    {
        double gain = TargetLufs - info.IntegratedLufs;
        if (info.SamplePeak > 0) gain = Math.Min(gain, -20 * Math.Log10(info.SamplePeak));
        return Math.Clamp(gain, -12, 12);
    }

    /// <summary>Ensures a gain is known for <paramref name="path"/>; calls <paramref name="onReady"/> when it becomes available.</summary>
    public Task EnsureAsync(string path, Action<string> onReady, CancellationToken ct = default)
    {
        if (_gains.ContainsKey(path)) return Task.CompletedTask;
        return _inFlight.GetOrAdd(path, p => Task.Run(async () =>
        {
            try
            {
                if (fileKey(p) is not { } key) return;
                var info = await store.GetAsync(key, ct).ConfigureAwait(false);
                if (info is null)
                {
                    await _one.WaitAsync(ct).ConfigureAwait(false);
                    try
                    {
                        var previous = Thread.CurrentThread.Priority;
                        Thread.CurrentThread.Priority = ThreadPriority.Lowest; // never compete with the audio worker
                        try { using var d = decoders.Open(p); info = LoudnessMeter.Measure(d, ct); }
                        finally { Thread.CurrentThread.Priority = previous; }
                    }
                    finally { _one.Release(); }
                    await store.SaveAsync(key, info, ct).ConfigureAwait(false);
                }
                _gains[p] = GainFor(info);
                onReady(p);
            }
            finally { _inFlight.TryRemove(p, out _); }
        }, ct));
    }
}
