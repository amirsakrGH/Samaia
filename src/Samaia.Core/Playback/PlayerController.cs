using Samaia.Core.Models;
using Samaia.Core.Persistence;

namespace Samaia.Core.Playback;

/// <summary>
/// Application-level playback: owns the queue, arms gapless pre-roll, keeps the queue cursor in step with what is
/// audible, and stores smart-resume positions. Not thread-safe: call it from one thread (the UI thread); engine
/// events are marshalled through <c>post</c>.
/// </summary>
public sealed class PlayerController : IDisposable
{
    static readonly TimeSpan RestartThreshold = TimeSpan.FromSeconds(3);

    readonly IAudioPlaybackService _engine;
    readonly IPlaybackRepository _store;
    readonly Func<string, string?> _fileKey;
    readonly Action<Action> _post;
    readonly Func<AppSettings> _settings;
    readonly Dictionary<string, Task<string?>> _keys = new(StringComparer.OrdinalIgnoreCase);

    string? _loadingPath;      // a Load is in flight; its TrackChanged is not a natural advance
    string? _expectedNext;     // what the engine has been told to continue with
    bool _nextFailed;
    int _skippedInARow;
    int _loadVersion;
    (string Path, ResumePoint Point)? _pendingResume;

    public PlaybackQueue<string> Queue { get; } = new();
    /// <summary>The audible file, or null.</summary>
    public string? CurrentPath { get; private set; }
    public TimeSpan CurrentDuration { get; private set; }

    /// <summary>Raised (on the controller's thread) when the audible track changes.</summary>
    public event EventHandler? CurrentChanged;
    /// <summary>Engine errors, marshalled to the controller's thread.</summary>
    public event EventHandler<PlaybackErrorEventArgs>? Error;
    /// <summary>Failures of background persistence; never fatal for playback.</summary>
    public event EventHandler<Exception>? BackgroundFault;

    public PlayerController(IAudioPlaybackService engine, IPlaybackRepository store, Func<string, string?> fileKey,
        Action<Action> post, Func<AppSettings> settings)
    {
        _engine = engine;
        _store = store;
        _fileKey = fileKey;
        _post = post;
        _settings = settings;
        _engine.TrackChanged += OnEngineTrackChanged;
        _engine.Error += OnEngineError;
        Queue.Changed += (_, _) => ArmNext();
    }

    /// <summary>Appends files; with <paramref name="playNow"/> the first one starts (with smart resume).</summary>
    public Task OpenAsync(IReadOnlyList<string> paths, bool playNow)
    {
        if (paths.Count == 0) return Task.CompletedTask;
        int first = Queue.Items.Count;
        Queue.Add(paths);
        return playNow ? PlayAtAsync(first) : Task.CompletedTask;
    }

    /// <summary>Replaces the queue and plays <paramref name="startIndex"/>.</summary>
    public Task ReplaceQueueAsync(IReadOnlyList<string> paths, int startIndex)
    {
        Queue.Clear();
        Queue.Add(paths);
        return paths.Count == 0 ? Task.CompletedTask : PlayAtAsync(startIndex);
    }

    /// <summary>Plays a file from a given position (bookmarks, history): reuses its queue entry or appends it.</summary>
    public Task PlayFileAtAsync(string path, TimeSpan position)
    {
        int index = -1;
        for (int i = 0; i < Queue.Items.Count && index < 0; i++)
            if (string.Equals(Queue.Items[i], path, StringComparison.OrdinalIgnoreCase)) index = i;
        if (string.Equals(CurrentPath, path, StringComparison.OrdinalIgnoreCase)) { _engine.Seek(position); return Task.CompletedTask; }
        if (index < 0) { Queue.Add([path]); index = Queue.Items.Count - 1; }
        return LoadAsync(Queue.PlayAt(index), autoPlay: true, explicitStart: position);
    }

    public Task PlayAtAsync(int index) => LoadAsync(Queue.PlayAt(index), autoPlay: true, explicitStart: null);

    public void PlayPause()
    {
        switch (_engine.Status)
        {
            case PlaybackStatus.Playing: _engine.Pause(); _ = Guard(SaveResumeAsync()); break;
            case PlaybackStatus.Paused: _engine.Play(); break;
            default:
                if (CurrentPath is null && Queue.Current is { } p) _ = LoadAsync(p, true, null);
                else _engine.Play();
                break;
        }
    }

    public async Task StopAsync()
    {
        await SaveResumeAsync();
        _engine.Stop();
    }

    public void Seek(TimeSpan position) => _engine.Seek(position);

    public Task NextAsync() => Queue.TryNext(userInitiated: true, out var p) && p is not null ? LoadAsync(p, true, null) : Task.CompletedTask;

    /// <summary>Restarts the current track when past a few seconds, otherwise goes to the previous one.</summary>
    public Task PreviousAsync()
    {
        if (CurrentPath is not null && _engine.Position > RestartThreshold) { _engine.Seek(TimeSpan.Zero); return Task.CompletedTask; }
        return Queue.TryPrevious(out var p) && p is not null ? LoadAsync(p, true, null) : Task.CompletedTask;
    }

    /// <summary>Periodic checkpoint (resume position + queue) so a crash loses little.</summary>
    public Task SaveSessionAsync() => Guard(SaveSessionCoreAsync());

    async Task SaveSessionCoreAsync()
    {
        await SaveResumeAsync();
        var position = CurrentPath is not null && CurrentPath == Queue.Current ? _engine.Position : TimeSpan.Zero;
        await _store.SaveQueueAsync(Queue.Items.ToList(), Queue.CurrentIndex, position);
    }

    /// <summary>Restores the saved queue and loads its current item paused (or playing, if the user opted in).</summary>
    public async Task RestoreSessionAsync()
    {
        var (paths, index, position) = await _store.LoadQueueAsync();
        if (paths.Count == 0) return;
        Queue.Add(paths);
        if (index < 0 || index >= paths.Count) return;
        await LoadAsync(Queue.PlayAt(index), _settings().AutoResumePlaybackOnStart, position);
    }

    async Task LoadAsync(string path, bool autoPlay, TimeSpan? explicitStart)
    {
        int version = ++_loadVersion;
        await Guard(SaveResumeAsync());
        var start = explicitStart ?? TimeSpan.Zero;
        _pendingResume = null;
        if (explicitStart is null && _settings().ResumeEnabled)
        {
            try
            {
                if (await KeyAsync(path) is { } key && await _store.GetResumeAsync(key) is { } point)
                {
                    start = point.Position;
                    _pendingResume = (path, point);
                }
            }
            catch (Exception e) { BackgroundFault?.Invoke(this, e); }
        }
        if (version != _loadVersion) return; // a newer request superseded this one while we were awaiting
        _loadingPath = path;
        _expectedNext = null;
        _nextFailed = false;
        _engine.Load(path, start, autoPlay);
        ArmNext();
    }

    bool _stopAfterCurrent;

    /// <summary>Sleep timer "end of track": no next track is armed, so playback ends after the current one.</summary>
    public bool StopAfterCurrent
    {
        get => _stopAfterCurrent;
        set { _stopAfterCurrent = value; ArmNext(); }
    }

    void ArmNext()
    {
        string? next = !_stopAfterCurrent && Queue.TryPeekNext(out var p) ? p : null;
        if (next == _expectedNext) return;
        _expectedNext = next;
        _engine.SetNext(next);
    }

    void OnEngineTrackChanged(object? sender, TrackChangedEventArgs e) => _post(() => HandleTrackChanged(e));
    void OnEngineError(object? sender, PlaybackErrorEventArgs e) => _post(() => HandleError(e));

    void HandleTrackChanged(TrackChangedEventArgs e)
    {
        string? previous = CurrentPath;
        TimeSpan previousDuration = CurrentDuration;
        bool loaded = _loadingPath is not null && string.Equals(e.Path, _loadingPath, StringComparison.OrdinalIgnoreCase);
        if (loaded) _loadingPath = null;
        bool natural = !loaded && _loadingPath is null;

        if (natural && previous is not null) _ = Guard(ClearResumeAsync(previous, previousDuration)); // finished: no resume point

        CurrentPath = e.Path;
        CurrentDuration = e.Duration;

        if (natural)
        {
            _expectedNext = null; // the engine consumed it
            if (e.Path is not null)
            {
                _skippedInARow = 0;
                if (!Queue.TryNext(userInitiated: false, out var item) || !string.Equals(item, e.Path, StringComparison.OrdinalIgnoreCase))
                    SyncCursorTo(e.Path);
            }
            else if (_stopAfterCurrent) _stopAfterCurrent = false; // ended as requested; normal behaviour afterwards
            else if (_nextFailed && _skippedInARow < Queue.Items.Count)
            {
                // Gapless open of the next file failed: skip it and continue with the one after (with a gap).
                _nextFailed = false;
                _skippedInARow++;
                Queue.TryNext(userInitiated: false, out _);
                if (Queue.TryNext(userInitiated: false, out var after) && after is not null) _ = LoadAsync(after, true, null);
            }
        }

        if (_pendingResume is { } pr && e.Path is not null && string.Equals(pr.Path, e.Path, StringComparison.OrdinalIgnoreCase))
        {
            _pendingResume = null;
            // The key matched, but the stored point must still fit this file's real duration (spec 5.4).
            if (ResumePolicy.Validate(pr.Point.Position, pr.Point.Duration, e.Duration) is null) _engine.Seek(TimeSpan.Zero);
        }

        ArmNext();
        CurrentChanged?.Invoke(this, EventArgs.Empty);
    }

    void HandleError(PlaybackErrorEventArgs e)
    {
        if (e.Path is not null && string.Equals(e.Path, _loadingPath, StringComparison.OrdinalIgnoreCase))
        {
            // The engine stops without a TrackChanged on a failed load: nothing is audible any more.
            _loadingPath = null;
            _pendingResume = null;
            CurrentPath = null;
            CurrentDuration = TimeSpan.Zero;
            CurrentChanged?.Invoke(this, EventArgs.Empty);
        }
        else if (e.Path is not null && string.Equals(e.Path, _expectedNext, StringComparison.OrdinalIgnoreCase)) _nextFailed = true;
        Error?.Invoke(this, e);
    }

    void SyncCursorTo(string path)
    {
        for (int i = 0; i < Queue.Items.Count; i++)
            if (string.Equals(Queue.Items[i], path, StringComparison.OrdinalIgnoreCase)) { Queue.PlayAt(i); return; }
    }

    async Task SaveResumeAsync()
    {
        var path = CurrentPath;
        var duration = CurrentDuration;
        var settings = _settings();
        if (path is null || !settings.ResumeEnabled || !ResumePolicy.AppliesTo(duration, settings.ResumeMinMinutes)) return;
        if (!string.Equals(_engine.CurrentPath, path, StringComparison.OrdinalIgnoreCase)) return;
        var position = _engine.Position;
        if (await KeyAsync(path) is not { } key) return;
        if (ResumePolicy.IsWorthSaving(position, duration))
            await _store.SaveResumeAsync(new ResumePoint(key, path, position, duration, DateTime.UtcNow));
        else
            await _store.ClearResumeAsync(key);
    }

    async Task ClearResumeAsync(string path, TimeSpan duration)
    {
        var settings = _settings();
        if (!settings.ResumeEnabled || !ResumePolicy.AppliesTo(duration, settings.ResumeMinMinutes)) return;
        if (await KeyAsync(path) is { } key) await _store.ClearResumeAsync(key);
    }

    // shortcut: keys are cached per path for the session; a file rewritten in place keeps its old key until restart.
    /// <summary>Content fingerprint, computed once per path off the calling thread (it reads 128 KiB).</summary>
    Task<string?> KeyAsync(string path)
    {
        if (!_keys.TryGetValue(path, out var task))
        {
            task = Task.Run(() => { try { return _fileKey(path); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; } });
            _keys[path] = task;
        }
        return task;
    }

    async Task Guard(Task task)
    {
        try { await task; }
        catch (Exception e) { BackgroundFault?.Invoke(this, e); }
    }

    public void Dispose()
    {
        _engine.TrackChanged -= OnEngineTrackChanged;
        _engine.Error -= OnEngineError;
    }
}
