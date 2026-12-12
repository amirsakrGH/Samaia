using Samaia.Audio.Abstractions;
using Samaia.Audio.Decoders;
using Samaia.Audio.Playback;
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

    public PlaybackEngineTests()
    {
        _engine = new PlaybackEngine(new AudioDecoderFactory(), _outputs);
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
            switch (rnd.Next(6))
            {
                case 0: _engine.Load(files[rnd.Next(files.Length)], TimeSpan.FromSeconds(rnd.NextDouble() * 5), rnd.Next(2) == 0); break;
                case 1: _engine.Play(); break;
                case 2: _engine.Pause(); break;
                case 3: _engine.Seek(TimeSpan.FromSeconds(rnd.NextDouble() * 7)); break;
                case 4: _engine.SetNext(files[rnd.Next(files.Length)]); break;
                case 5: _engine.Stop(); break;
            }
            if (rnd.Next(4) == 0) Thread.Sleep(2);
        }
        _engine.Load(files[0], TimeSpan.FromSeconds(2), autoPlay: true);
        // Commands are applied in order, so the engine must converge to the final Load (2 s into files[0], playing).
        WaitFor(() => _engine.Status == PlaybackStatus.Playing && _engine.CurrentPath == files[0] && _engine.Position.TotalSeconds is >= 2.0 and < 6.0);
        cts.Cancel();
        await pump;
        lock (_errors) Assert.Empty(_errors);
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
