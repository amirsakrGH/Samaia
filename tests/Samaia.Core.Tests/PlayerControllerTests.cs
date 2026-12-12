using Samaia.Core.Errors;
using Samaia.Core.Models;
using Samaia.Core.Persistence;
using Samaia.Core.Playback;

namespace Samaia.Core.Tests;

public class PlayerControllerTests
{
    sealed class FakeEngine : IAudioPlaybackService
    {
        public List<string> Calls { get; } = [];
        public PlaybackStatus Status { get; set; }
        public string? CurrentPath { get; set; }
        public TimeSpan Position { get; set; }
        public TimeSpan Duration { get; set; }
        public bool CanSeek => true;
        public float Volume { get; set; }
        public float OutputLevel => 0f;
        public bool IsMuted { get; set; }
        public string? OutputDeviceId { get; set; }
        public string? Next { get; private set; }
        public double Tempo { get; set; } = 1;
        public double CrossfadeSeconds { get; set; }
        public bool NormalizationEnabled { get; set; }
        public Samaia.Core.Audio.EqualizerSettings Equalizer { get; set; } = Samaia.Core.Audio.EqualizerSettings.Flat;
        public void RefreshTrackGain(string path) { }
        public LoopRange? Loop { get; private set; }
        public void SetLoop(TimeSpan a, TimeSpan b) => Loop = new LoopRange(a, b);
        public void ClearLoop() => Loop = null;

        public void Load(string path, TimeSpan startAt, bool autoPlay) { Calls.Add($"load {path} {startAt.TotalSeconds} {autoPlay}"); Status = autoPlay ? PlaybackStatus.Playing : PlaybackStatus.Paused; }
        public void SetNext(string? path) => Next = path;
        public void Play() { Calls.Add("play"); Status = PlaybackStatus.Playing; }
        public void Pause() { Calls.Add("pause"); Status = PlaybackStatus.Paused; }
        public void Stop() { Calls.Add("stop"); Status = PlaybackStatus.Stopped; }
        public void Seek(TimeSpan position) { Calls.Add($"seek {position.TotalSeconds}"); Position = position; }

        /// <summary>What the real engine does when a file becomes audible.</summary>
        public void Hear(string? path, double durationSeconds)
        {
            if (path is null || path == Next) Next = null; // the real engine consumes _nextPath at the switch
            CurrentPath = path;
            Duration = TimeSpan.FromSeconds(durationSeconds);
            Position = TimeSpan.Zero;
            TrackChanged?.Invoke(this, new TrackChangedEventArgs(path, Duration));
        }
        public void Fail(string path) => Error?.Invoke(this, new PlaybackErrorEventArgs(path, SamaiaErrorKind.CorruptFile, "bad"));

        public event EventHandler<PlaybackStatus>? StatusChanged { add { } remove { } }
        public event EventHandler<TrackChangedEventArgs>? TrackChanged;
        public event EventHandler<PlaybackErrorEventArgs>? Error;
        public void Dispose() { }
    }

    sealed class MemoryStore : IPlaybackRepository
    {
        public Dictionary<string, ResumePoint> Resume { get; } = [];
        public (IReadOnlyList<string>, int, TimeSpan) Queue { get; set; } = ([], -1, TimeSpan.Zero);
        public Task<ResumePoint?> GetResumeAsync(string fileKey, CancellationToken ct = default) => Task.FromResult(Resume.GetValueOrDefault(fileKey));
        public Task SaveResumeAsync(ResumePoint point, CancellationToken ct = default) { Resume[point.FileKey] = point; return Task.CompletedTask; }
        public Task ClearResumeAsync(string fileKey, CancellationToken ct = default) { Resume.Remove(fileKey); return Task.CompletedTask; }
        public Task SaveQueueAsync(IReadOnlyList<string> paths, int currentIndex, TimeSpan currentPosition, CancellationToken ct = default) { Queue = (paths, currentIndex, currentPosition); return Task.CompletedTask; }
        public Task<(IReadOnlyList<string> Paths, int CurrentIndex, TimeSpan Position)> LoadQueueAsync(CancellationToken ct = default) => Task.FromResult(Queue);
    }

    readonly FakeEngine _engine = new();
    readonly MemoryStore _store = new();
    AppSettings _settings = new();
    PlayerController Create() => new(_engine, _store, p => "key:" + p, a => a(), () => _settings);

    const double Long = 1200; // 20 min: smart resume applies

    [Fact]
    public async Task Gapless_advance_moves_cursor_and_arms_following_track()
    {
        using var c = Create();
        await c.OpenAsync(["a", "b", "c"], playNow: true);
        _engine.Hear("a", 60);
        Assert.Equal("b", _engine.Next);

        _engine.Hear("b", 60); // natural, gapless switch
        Assert.Equal(1, c.Queue.CurrentIndex);
        Assert.Equal("c", _engine.Next);
        Assert.Equal("b", c.CurrentPath);

        _engine.Hear("c", 60);
        Assert.Null(_engine.Next);
        _engine.Hear(null, 0);
        Assert.Null(c.CurrentPath);
    }

    [Fact]
    public async Task Smart_resume_saves_on_pause_restores_on_play_and_clears_when_finished()
    {
        using var c = Create();
        await c.OpenAsync(["book"], playNow: true);
        _engine.Hear("book", Long);
        _engine.Position = TimeSpan.FromSeconds(300);
        c.PlayPause(); // pause saves
        await WaitUntil(() => _store.Resume.ContainsKey("key:book"));
        Assert.Equal(TimeSpan.FromSeconds(300), _store.Resume["key:book"].Position);

        await c.PlayAtAsync(0);
        Assert.Contains("load book 300 True", _engine.Calls);
        _engine.Hear("book", Long);
        Assert.DoesNotContain(_engine.Calls, x => x.StartsWith("seek"));

        _engine.Hear(null, 0); // finished naturally
        await WaitUntil(() => !_store.Resume.ContainsKey("key:book"));
    }

    [Fact]
    public async Task Resume_point_is_dropped_when_the_real_duration_differs()
    {
        _store.Resume["key:book"] = new ResumePoint("key:book", "book", TimeSpan.FromSeconds(300), TimeSpan.FromSeconds(Long), DateTime.UtcNow);
        using var c = Create();
        await c.OpenAsync(["book"], playNow: true);
        _engine.Hear("book", Long + 60);
        Assert.Equal("seek 0", _engine.Calls[^1]);
    }

    [Fact]
    public async Task Short_tracks_get_no_resume_point()
    {
        using var c = Create();
        await c.OpenAsync(["song"], playNow: true);
        _engine.Hear("song", 200);
        _engine.Position = TimeSpan.FromSeconds(100);
        await c.StopAsync();
        Assert.Empty(_store.Resume);
    }

    [Fact]
    public async Task Failed_gapless_next_is_skipped()
    {
        using var c = Create();
        await c.OpenAsync(["a", "bad", "c"], playNow: true);
        _engine.Hear("a", 60);
        _engine.Fail("bad");    // engine could not open the pre-rolled file
        _engine.Hear(null, 0);  // so playback ended after "a"
        await WaitUntil(() => _engine.Calls[^1] == "load c 0 True");
        Assert.Equal(2, c.Queue.CurrentIndex);
    }

    [Fact]
    public async Task Failed_load_clears_current_track()
    {
        using var c = Create();
        await c.OpenAsync(["a", "bad"], playNow: true);
        _engine.Hear("a", 60);
        await c.NextAsync();
        _engine.Fail("bad");
        Assert.Null(c.CurrentPath);
    }

    [Fact]
    public async Task Previous_restarts_after_three_seconds_otherwise_goes_back()
    {
        using var c = Create();
        await c.OpenAsync(["a", "b"], playNow: true);
        _engine.Hear("a", 60);
        await c.NextAsync();
        _engine.Hear("b", 60);
        _engine.Position = TimeSpan.FromSeconds(10);
        await c.PreviousAsync();
        Assert.Equal("seek 0", _engine.Calls[^1]);
        Assert.Equal(1, c.Queue.CurrentIndex);

        _engine.Position = TimeSpan.FromSeconds(1);
        await c.PreviousAsync();
        Assert.Equal("load a 0 True", _engine.Calls[^1]);
    }

    [Fact]
    public async Task Loading_a_track_that_was_armed_as_next_is_not_a_double_advance()
    {
        using var c = Create();
        await c.OpenAsync(["a", "b", "c"], playNow: true);
        _engine.Hear("a", 60);
        await c.PlayAtAsync(1); // user picks the armed next track
        _engine.Hear("b", 60);
        Assert.Equal(1, c.Queue.CurrentIndex);
    }

    [Fact]
    public async Task Session_round_trips_queue_and_position_and_loads_paused_by_default()
    {
        using (var c = Create())
        {
            await c.OpenAsync(["a", "b"], playNow: true);
            _engine.Hear("a", 60);
            await c.NextAsync();
            _engine.Hear("b", 60);
            _engine.Position = TimeSpan.FromSeconds(42);
            await c.SaveSessionAsync();
        }
        _engine.Calls.Clear();
        using var restored = Create();
        await restored.RestoreSessionAsync();
        Assert.Equal(["a", "b"], restored.Queue.Items);
        Assert.Equal(1, restored.Queue.CurrentIndex);
        Assert.Equal("load b 42 False", _engine.Calls[^1]);
    }

    [Fact]
    public async Task Stop_after_current_disarms_next_and_resets_at_end()
    {
        using var c = Create();
        await c.OpenAsync(["a", "b"], playNow: true);
        _engine.Hear("a", 60);
        Assert.Equal("b", _engine.Next);
        c.StopAfterCurrent = true;
        Assert.Null(_engine.Next);
        _engine.Hear(null, 0);
        Assert.False(c.StopAfterCurrent);
        Assert.Equal(0, c.Queue.CurrentIndex);
    }

    static async Task WaitUntil(Func<bool> condition)
    {
        for (int i = 0; i < 200 && !condition(); i++) await Task.Delay(10, TestContext.Current.CancellationToken);
        Assert.True(condition());
    }
}
