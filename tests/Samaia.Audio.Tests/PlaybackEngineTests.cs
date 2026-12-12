using Samaia.Audio.Abstractions;
using Samaia.Audio.Decoders;
using Samaia.Audio.Playback;
using Samaia.Audio.DSP;
using Samaia.Core.Audio;
using Samaia.Core.Playback;

namespace Samaia.Audio.Tests;

/// <summary>
/// Engine tests against a deterministic fake output: the test thread plays the role of the real-time thread
/// and pulls samples, so timing assertions are exact and need no audio hardware.
/// </summary>
public sealed class PlaybackEngineTests : IDisposable
{
    const int Rate = 48000; // engine rate differs from the 44.1 kHz fixtures, so resampling is exercised
    static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "fixtures", name);

    readonly FakeOutputFactory _outputs = new();
    readonly PlaybackEngine _engine;
    readonly List<string?> _trackChanges = [];
    readonly List<PlaybackErrorEventArgs> _errors = [];
    readonly GainTable _gainTable = new();

    sealed class GainTable : ITrackGainProvider
    {
        public readonly System.Collections.Concurrent.ConcurrentDictionary<string, double> Db = new();
        public double? GetGainDb(string path) => Db.TryGetValue(path, out var d) ? d : null;
    }

    public PlaybackEngineTests()
    {
        _engine = new PlaybackEngine(new AudioDecoderFactory(), _outputs, gains: _gainTable);
        _engine.TrackChanged += (_, e) => { lock (_trackChanges) _trackChanges.Add(e.Path); };
        _engine.Error += (_, e) => { lock (_errors) _errors.Add(e); };
    }

    public void Dispose() => _engine.Dispose();

    [Fact]
    public void Plays_and_reports_audible_position()
    {
        _engine.Load(Fixture("tone.flac"), TimeSpan.Zero, autoPlay: true);
        WaitFor(() => _engine.Status == PlaybackStatus.Playing);
        var pcm = Pull(1.5);
        Assert.InRange(_engine.Position.TotalSeconds, 1.49, 1.51);
        Assert.Equal(TimeSpan.FromSeconds(6), _engine.Duration);
        var onsets = DecoderMatrixTests.Onsets(pcm, 2, Rate);
        Assert.InRange(onsets[0] * 1000, 999, 1003); // fade-in + resampler latency, both ≤ 3 ms
    }

    [Theory]
    [InlineData("tone.flac")]
    [InlineData("tone.mp3")]
    [InlineData("tone.opus")]
    public void Seek_is_sample_accurate_through_the_whole_chain(string file)
    {
        _engine.Load(Fixture(file), TimeSpan.Zero, autoPlay: true);
        WaitFor(() => _engine.Status == PlaybackStatus.Playing);
        Pull(0.2);
        _engine.Seek(TimeSpan.FromSeconds(2.9));
        WaitFor(() => _engine.Position.TotalSeconds is > 2.89 and < 2.91);
        var pcm = Pull(0.3);
        var onsets = DecoderMatrixTests.Onsets(pcm, 2, Rate);
        Assert.NotEmpty(onsets);
        Assert.InRange(onsets[0] * 1000, 99, 101.5);
    }

    [Fact]
    public void Starts_at_requested_resume_position()
    {
        _engine.Load(Fixture("tone.flac"), TimeSpan.FromSeconds(4.9), autoPlay: true);
        WaitFor(() => _engine.Status == PlaybackStatus.Playing);
        Assert.InRange(_engine.Position.TotalSeconds, 4.89, 4.91);
        var onsets = DecoderMatrixTests.Onsets(Pull(0.3), 2, Rate);
        Assert.InRange(onsets[0] * 1000, 99, 101.5);
    }

    [Fact]
    public void Continues_gaplessly_into_next_track_and_stops_at_end()
    {
        _engine.Load(Fixture("tone.flac"), TimeSpan.Zero, autoPlay: true);
        _engine.SetNext(Fixture("tone.opus"));
        WaitFor(() => _engine.Status == PlaybackStatus.Playing);
        var pcm = Pull(12.5);
        var onsets = DecoderMatrixTests.Onsets(pcm, 2, Rate);
        Assert.Equal(6, onsets.Count);
        // Second track's bursts land exactly 6 s after the first track's: no gap, no overlap.
        for (int i = 0; i < 3; i++) Assert.InRange((onsets[i + 3] - onsets[i] - 6.0) * 1000, -1.0, 1.0);
        WaitFor(() => _engine.Status == PlaybackStatus.Stopped);
        lock (_trackChanges) Assert.Equal([Fixture("tone.flac"), Fixture("tone.opus"), null], _trackChanges);
    }

    [Fact]
    public void Pause_fades_out_holds_position_and_releases_device()
    {
        _engine.Load(Fixture("tone_pcm16.wav"), TimeSpan.Zero, autoPlay: true);
        WaitFor(() => _engine.Status == PlaybackStatus.Playing);
        Pull(0.5);
        _engine.Pause();
        WaitFor(() => _engine.Status == PlaybackStatus.Paused);
        Pull(0.05); // completes the 8 ms fade
        WaitFor(() => !_outputs.Last!.IsRunning);
        var held = _engine.Position;
        Assert.InRange(held.TotalSeconds, 0.5, 0.52);
        _engine.Play();
        WaitFor(() => _outputs.Last!.IsRunning);
        Pull(0.5);
        Assert.InRange(_engine.Position.TotalSeconds, held.TotalSeconds + 0.49, held.TotalSeconds + 0.51);
    }

    [Fact]
    public void Volume_zero_and_mute_silence_output()
    {
        _engine.Load(Fixture("tone_pcm16.wav"), TimeSpan.FromSeconds(0.9), autoPlay: true);
        _engine.IsMuted = true;
        WaitFor(() => _engine.Status == PlaybackStatus.Playing);
        var pcm = Pull(0.3);
        Assert.True(pcm.Skip(Rate / 10 * 2).All(x => Math.Abs(x) < 0.01f)); // after gain ramp, burst at 1.0 s is inaudible
    }

    [Fact]
    public void Corrupt_file_reports_error_and_stops()
    {
        _engine.Load(Fixture("garbage.mp3"), TimeSpan.Zero, autoPlay: true);
        WaitFor(() => { lock (_errors) return _errors.Count > 0; });
        WaitFor(() => _engine.Status == PlaybackStatus.Stopped);
        lock (_errors) Assert.Equal(Core.Errors.SamaiaErrorKind.CorruptFile, _errors[0].Kind);
    }

    [Fact]
    public async Task Rapid_random_commands_leave_engine_consistent()
    {
        var rnd = new Random(7);
        string[] files = [Fixture("tone.flac"), Fixture("tone.mp3"), Fixture("tone.opus"), Fixture("tone.m4a")];
        using var cts = new CancellationTokenSource();
        var pump = Task.Run(() => { while (!cts.IsCancellationRequested) { _outputs.Last?.Pump(256); Thread.Sleep(1); } }, TestContext.Current.CancellationToken);
        for (int i = 0; i < 300; i++)
        {
            switch (rnd.Next(9))
            {
                case 0: _engine.Load(files[rnd.Next(files.Length)], TimeSpan.FromSeconds(rnd.NextDouble() * 5), rnd.Next(2) == 0); break;
                case 1: _engine.Play(); break;
                case 2: _engine.Pause(); break;
                case 3: _engine.Seek(TimeSpan.FromSeconds(rnd.NextDouble() * 7)); break;
                case 4: _engine.SetNext(files[rnd.Next(files.Length)]); break;
                case 5: _engine.Stop(); break;
                case 6: _engine.Tempo = 0.5 + rnd.NextDouble() * 2; break;
                case 7: _engine.SetLoop(TimeSpan.FromSeconds(rnd.NextDouble() * 3), TimeSpan.FromSeconds(3 + rnd.NextDouble() * 3)); break;
                case 8: _engine.ClearLoop(); _engine.CrossfadeSeconds = rnd.Next(0, 4); break;
            }
            if (rnd.Next(4) == 0) Thread.Sleep(2);
        }
        _engine.Tempo = 1.0;
        _engine.ClearLoop();
        _engine.Load(files[0], TimeSpan.FromSeconds(2), autoPlay: true);
        // Commands are applied in order, so the engine must converge to the final Load (2 s into files[0], playing).
        WaitFor(() => _engine.Status == PlaybackStatus.Playing && _engine.CurrentPath == files[0] && _engine.Position.TotalSeconds is >= 2.0 and < 6.0);
        cts.Cancel();
        await pump;
        lock (_errors) Assert.Empty(_errors);
    }

    [Theory]
    [InlineData(2.0)]
    [InlineData(0.5)]
    public void Speed_change_preserves_position_mapping(double tempo)
    {
        _engine.Tempo = tempo;
        _engine.Load(Fixture("tone_pcm16.wav"), TimeSpan.Zero, autoPlay: true);
        WaitFor(() => _engine.Status == PlaybackStatus.Playing);
        var pcm = Pull(1.0);
        // Position advances by tempo × wall time; WSOLA alignment is within tens of ms (measured, see M2 report).
        Assert.InRange(_engine.Position.TotalSeconds, tempo - 0.01, tempo + 0.01);
        if (tempo == 2.0)
        {
            var onsets = DecoderMatrixTests.Onsets(pcm, 2, Rate);
            Assert.InRange(onsets[0], 0.5 - 0.03, 0.5 + 0.03); // the 1.0 s burst, heard at 0.5 s
        }
    }

    [Fact]
    public void AB_loop_repeats_with_exact_period_and_no_drift()
    {
        _engine.Load(Fixture("tone.flac"), TimeSpan.Zero, autoPlay: true);
        WaitFor(() => _engine.Status == PlaybackStatus.Playing);
        Pull(0.1);
        _engine.SetLoop(TimeSpan.FromSeconds(0.9), TimeSpan.FromSeconds(1.4));
        WaitFor(() => _engine.Loop is not null && _engine.Position.TotalSeconds is >= 0.9 and < 0.91);
        var pcm = Pull(5.0); // 10 passes
        var onsets = DecoderMatrixTests.Onsets(pcm, 2, Rate);
        Assert.Equal(10, onsets.Count);
        Assert.InRange(onsets[0] * 1000, 99, 101.5); // burst at 1.0 s = 0.1 s after A
        for (int i = 1; i < onsets.Count; i++) Assert.InRange((onsets[i] - onsets[i - 1]) * 1000, 499.95, 500.05);
        // Last pass lands where the first did: no accumulated drift.
        Assert.InRange((onsets[^1] - onsets[0] - 4.5) * 1000, -0.05, 0.05);
        Assert.InRange(_engine.Position.TotalSeconds, 0.9, 1.4);
        lock (_trackChanges) Assert.Single(_trackChanges); // wraps are not track changes
    }

    [Fact]
    public void Clearing_the_loop_continues_past_B()
    {
        _engine.Load(Fixture("tone.flac"), TimeSpan.FromSeconds(0.5), autoPlay: true);
        WaitFor(() => _engine.Status == PlaybackStatus.Playing);
        _engine.SetLoop(TimeSpan.FromSeconds(0.5), TimeSpan.FromSeconds(1.5));
        WaitFor(() => _engine.Loop is not null);
        Pull(0.6);
        _engine.ClearLoop();
        WaitFor(() => _engine.Loop is null);
        Pull(1.0);
        Assert.InRange(_engine.Position.TotalSeconds, 2.0, 2.2);
    }

    [Fact]
    public void Crossfade_overlaps_tracks_by_the_configured_duration()
    {
        _engine.CrossfadeSeconds = 2;
        _engine.Load(Fixture("tone.flac"), TimeSpan.Zero, autoPlay: true);
        _engine.SetNext(Fixture("tone.opus"));
        WaitFor(() => _engine.Status == PlaybackStatus.Playing);
        var pcm = Pull(10.5);
        var onsets = DecoderMatrixTests.Onsets(pcm, 2, Rate);
        // Track B starts at 4 s (6 s − 2 s overlap): its bursts at 1/3/5 s land at 5/7/9 s; A's 5 s burst coincides.
        Assert.Equal(5, onsets.Count);
        Assert.InRange(onsets[3] * 1000, 6999, 7003);
        Assert.InRange(onsets[4] * 1000, 8999, 9003);
        WaitFor(() => _engine.Status == PlaybackStatus.Stopped);
        lock (_trackChanges) Assert.Equal([Fixture("tone.flac"), Fixture("tone.opus"), null], _trackChanges);
    }

    [Fact]
    public void Normalization_gain_is_applied_per_track()
    {
        _gainTable.Db[Fixture("tone_pcm16.wav")] = -6.0206; // ×0.5
        _engine.NormalizationEnabled = true;
        _engine.Load(Fixture("tone_pcm16.wav"), TimeSpan.FromSeconds(0.9), autoPlay: true);
        WaitFor(() => _engine.Status == PlaybackStatus.Playing);
        var pcm = Pull(0.3);
        float peak = pcm.Max(MathF.Abs);
        Assert.InRange(peak, 0.8f * 0.5f * 0.97f, 0.8f * 0.5f * 1.03f); // fixture bursts peak at 0.8
    }

    [Fact]
    public void Equalizer_boost_is_compensated_by_preamp_and_cut_band_is_attenuated()
    {
        const int rate = 48000;
        var gains = new float[10];
        gains[5] = 6f;  // 1 kHz +6 dB
        var dsp = new OutputDsp(rate, 2);
        dsp.SetEqualizer(new EqualizerSettings(gains));
        Assert.InRange(Rms(dsp, 1000, rate), 0.7071 * 0.95, 0.7071 * 1.05);              // +6 dB band, −6 dB preamp → unity
        Assert.InRange(Rms(dsp, 125, rate), 0.7071 * 0.5 * 0.95, 0.7071 * 0.5 * 1.08);   // untouched band only gets the preamp
    }

    [Fact]
    public void Limiter_keeps_output_below_full_scale()
    {
        var dsp = new OutputDsp(48000, 2);
        float max = 0;
        for (int i = 0; i < 48000; i++)
        {
            float x = 2f * MathF.Sin(2 * MathF.PI * 440 * i / 48000f);
            Span<float> frame = [x, x];
            dsp.ProcessLimiter(frame);
            max = MathF.Max(max, MathF.Abs(frame[0]));
        }
        Assert.True(max <= 0.9801f, $"peak {max}");
    }

    static double Rms(OutputDsp dsp, double hz, int rate)
    {
        double sum = 0; int count = 0;
        for (int i = 0; i < rate; i++)
        {
            float x = (float)Math.Sin(2 * Math.PI * hz * i / rate);
            Span<float> frame = [x, x];
            dsp.ProcessEq(frame);
            if (i > rate / 2) { sum += frame[0] * frame[0]; count++; } // after settling
        }
        return Math.Sqrt(sum / count);
    }

    /// <summary>Pulls audio like a device would (10 ms periods), giving the worker time to refill.</summary>
    float[] Pull(double seconds)
    {
        int frames = (int)(seconds * Rate), period = Rate / 100;
        var result = new float[frames * 2];
        for (int done = 0; done < frames;)
        {
            int n = Math.Min(period, frames - done);
            WaitFor(() => _outputs.Last is { } o && (!o.IsRunning || o.Source is not null), 2000);
            _outputs.Last!.Pump(n, result.AsSpan(done * 2, n * 2));
            done += n;
            Thread.Sleep(0);
            SpinUntilRingReady();
        }
        return result;
    }

    void SpinUntilRingReady()
    {
        // Give the worker a moment to top up the ring (it is woken by every render call).
        var until = Environment.TickCount64 + 50;
        while (Environment.TickCount64 < until && _engine.Status == PlaybackStatus.Loading) Thread.Sleep(1);
        Thread.Sleep(1);
    }

    static void WaitFor(Func<bool> condition, int timeoutMs = 5000)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (!condition())
        {
            if (Environment.TickCount64 > deadline) throw new TimeoutException("Condition not met in time.");
            Thread.Sleep(2);
        }
    }

    sealed class FakeOutputFactory : IAudioOutputFactory
    {
        public volatile FakeOutput? Last;
        public IAudioOutput Open(string? deviceId, IAudioRenderSource source) => Last = new FakeOutput(source);
    }

    sealed class FakeOutput(IAudioRenderSource source) : IAudioOutput
    {
        readonly object _gate = new();
        public IAudioRenderSource? Source => source;
        public int SampleRate => Rate;
        public int Channels => 2;
        public bool IsRunning { get; private set; }
        public event Action<Exception>? Faulted { add { } remove { } }
        public void Start() { lock (_gate) IsRunning = true; }
        // Like WASAPI: when Stop returns, the render callback is no longer running.
        public void Stop() { lock (_gate) IsRunning = false; }
        public void Dispose() => Stop();

        public void Pump(int frames, Span<float> into = default)
        {
            lock (_gate)
            {
                if (!IsRunning) { if (!into.IsEmpty) into.Clear(); return; }
                if (into.IsEmpty) { Span<float> tmp = stackalloc float[frames * 2]; source.Render(tmp); }
                else source.Render(into);
            }
        }
    }
}
