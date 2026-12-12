using System.Collections.Concurrent;
using Samaia.Audio.Abstractions;
using Samaia.Core.Audio;
using Samaia.Core.Errors;
using Samaia.Core.Playback;

namespace Samaia.Audio.Playback;

/// <summary>
/// The audio engine. Every state change runs on one dedicated worker thread (commands are queued), so rapid
/// Play/Pause/Seek/Next sequences are serialized. The worker decodes into a lock-free ring; the output's real-time
/// thread only drains it (RenderMixer). Positions are derived from samples actually consumed by the output.
/// </summary>
public sealed class PlaybackEngine : IAudioPlaybackService
{
    const double RingSeconds = 0.5;
    const int BlockFrames = 1024;

    readonly IAudioDecoderFactory _decoders;
    readonly IAudioOutputFactory _outputs;
    readonly ConcurrentQueue<Action> _commands = new();
    readonly AutoResetEvent _wake = new(false);
    readonly Thread _worker;
    volatile bool _disposed;

    // Worker-owned state
    IAudioOutput? _output;
    SampleRing? _ring;
    RenderMixer? _mixer;
    TrackPipeline? _current;
    string? _nextPath;
    readonly Queue<Marker> _pending = new();
    float[] _block = [];
    string? _deviceId;

    // Published for other threads
    volatile Marker? _heard;
    volatile PlaybackStatus _status = PlaybackStatus.Stopped;
    volatile float _volume = 1f;
    volatile bool _muted;

    /// <summary>Where in the ring a track (or the end of playback, Path == null) starts being audible.</summary>
    sealed record Marker(long RingStart, string? Path, long SourceStart, double SourcePerRingFrame, int SourceRate, TimeSpan Duration, bool CanSeek);

    public PlaybackEngine(IAudioDecoderFactory decoders, IAudioOutputFactory outputs)
    {
        _decoders = decoders;
        _outputs = outputs;
        _worker = new Thread(WorkerLoop) { Name = "Samaia.AudioWorker", IsBackground = true, Priority = ThreadPriority.AboveNormal };
        _worker.SetApartmentState(ApartmentState.MTA); // Media Foundation / WASAPI COM objects live here
        _worker.Start();
    }

    public PlaybackStatus Status => _status;
    public string? CurrentPath => _heard?.Path;
    public TimeSpan Duration => _heard?.Duration ?? TimeSpan.Zero;
    public bool CanSeek => _heard?.CanSeek ?? false;
    /// <summary>Output underruns since start (diagnostic counter, no disk writes).</summary>
    public long Underruns => _mixer?.Underruns ?? 0;

    public TimeSpan Position
    {
        get
        {
            var m = _heard;
            var ring = _ring;
            if (m is null || ring is null || m.Path is null) return TimeSpan.Zero;
            long frames = Math.Max(0, (ring.ReadCount - m.RingStart) / Channels);
            double seconds = (m.SourceStart + frames * m.SourcePerRingFrame) / m.SourceRate;
            return TimeSpan.FromSeconds(Math.Min(seconds, m.Duration > TimeSpan.Zero ? m.Duration.TotalSeconds : seconds));
        }
    }

    volatile int _channels = 2;
    int Channels => _channels;

    public float Volume
    {
        get => _volume;
        set { _volume = Math.Clamp(value, 0f, 1f); ApplyGain(); }
    }

    public bool IsMuted
    {
        get => _muted;
        set { _muted = value; ApplyGain(); }
    }

    public string? OutputDeviceId
    {
        get => _deviceId;
        set => Post(() => SwitchDevice(value));
    }

    public event EventHandler<PlaybackStatus>? StatusChanged;
    public event EventHandler<TrackChangedEventArgs>? TrackChanged;
    public event EventHandler<PlaybackErrorEventArgs>? Error;

    public void Load(string path, TimeSpan startAt, bool autoPlay) => Post(() => DoLoad(path, startAt, autoPlay));
    public void SetNext(string? path) => Post(() => _nextPath = path);
    public void Play() => Post(DoPlay);
    public void Pause() => Post(DoPause);
    public void Stop() => Post(DoStop);
    public void Seek(TimeSpan position) => Post(() => DoSeek(position));

    void Post(Action a)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _commands.Enqueue(a);
        _wake.Set();
    }

    // Perceptual volume curve: squared slider value.
    void ApplyGain() { if (_mixer is { } m) m.TargetGain = _muted ? 0f : _volume * _volume; }

    void WorkerLoop()
    {
        while (!_disposed)
        {
            while (_commands.TryDequeue(out var cmd))
            {
                try { cmd(); }
                catch (Exception e) { RaiseError(_heard?.Path, SamaiaErrorKind.UnsupportedFeature, e.Message); }
            }
            try
            {
                Fill();
                PromoteMarkers();
                StopOutputWhenSilent();
            }
            catch (Exception e) { RaiseError(_heard?.Path, SamaiaErrorKind.DeviceUnavailable, e.Message); }

            bool waitingForFade = _status == PlaybackStatus.Paused && _output is { IsRunning: true };
            _wake.WaitOne(_status == PlaybackStatus.Playing || waitingForFade ? 100 : Timeout.Infinite);
        }
        CloseOutput();
        _current?.Dispose();
    }

    void DoLoad(string path, TimeSpan startAt, bool autoPlay)
    {
        SetStatus(PlaybackStatus.Loading);
        if (!EnsureOutput()) { SetStatus(PlaybackStatus.Stopped); return; }
        Flush();
        _current?.Dispose();
        _current = null;
        if (!TryOpen(path, out var pipeline)) { ClearToStopped(); return; }
        _current = pipeline;
        if (startAt > TimeSpan.Zero && pipeline.CanSeek)
            pipeline.Seek(Math.Min((long)(startAt.TotalSeconds * pipeline.SourceRate), Math.Max(0, (long)(pipeline.Duration.TotalSeconds * pipeline.SourceRate) - 1)));
        StartMarker(pipeline);
        Fill();
        PromoteMarkers();
        if (autoPlay) DoPlay(); else SetStatus(PlaybackStatus.Paused);
    }

    void DoPlay()
    {
        if (_heard?.Path is null)
        {
            // After Stop or end of playback: restart the last track from the beginning.
            if (_lastPath is { } p) DoLoad(p, TimeSpan.Zero, autoPlay: true);
            return;
        }
        if (!EnsureOutput()) return;
        _mixer!.ExpectData = true;
        _mixer.Paused = false;
        if (!_output!.IsRunning) _output.Start();
        SetStatus(PlaybackStatus.Playing);
    }

    void DoPause()
    {
        if (_status != PlaybackStatus.Playing) return;
        _mixer!.Paused = true; // render fades out, then holds position; StopOutputWhenSilent releases the device
        SetStatus(PlaybackStatus.Paused);
    }

    string? _lastPath;

    void DoStop()
    {
        if (_mixer is { } m) m.Paused = true;
        Flush();
        _output?.Stop();
        ClearToStopped();
    }

    void ClearToStopped()
    {
        _current?.Dispose();
        _current = null;
        _pending.Clear();
        _lastPath = _heard?.Path ?? _lastPath;
        _heard = null;
        SetStatus(PlaybackStatus.Stopped);
    }

    void DoSeek(TimeSpan position)
    {
        var heard = _heard;
        if (heard?.Path is null || !heard.CanSeek) return;
        // The decoder may already be on the gaplessly queued next track; seek applies to what the user hears.
        if (_current?.Path != heard.Path)
        {
            _current?.Dispose();
            _current = null;
            if (!TryOpen(heard.Path, out var p)) { ClearToStopped(); return; }
            _current = p;
        }
        Flush();
        long frame = (long)(Math.Clamp(position.TotalSeconds, 0, heard.Duration.TotalSeconds) * _current.SourceRate);
        _current.Seek(frame);
        var marker = StartMarker(_current, announce: false);
        Fill();
        _heard = marker; // publish the new position only once audio for it is buffered
        PromoteMarkers();
    }

    void SwitchDevice(string? deviceId)
    {
        _deviceId = deviceId;
        if (_output is null) return;
        var heard = _heard;
        var pos = Position;
        bool wasPlaying = _status == PlaybackStatus.Playing;
        CloseOutput();
        if (heard?.Path is { } path) DoLoad(path, pos, wasPlaying);
    }

    bool TryOpen(string path, out TrackPipeline pipeline)
    {
        pipeline = null!;
        try
        {
            var decoder = _decoders.Open(path);
            pipeline = new TrackPipeline(path, decoder, _output!.SampleRate, _output.Channels);
            return true;
        }
        catch (SamaiaException e) { RaiseError(path, e.Kind, e.Message); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { RaiseError(path, SamaiaErrorKind.PermissionDenied, e.Message); }
        return false;
    }

    Marker StartMarker(TrackPipeline p, bool announce = true)
    {
        _pending.Clear();
        var ring = _ring!;
        var m = new Marker(ring.Written, p.Path, p.SourcePosition, p.SourcePerOutputFrame, p.SourceRate, p.Duration, p.CanSeek);
        if (announce) _pending.Enqueue(m); // same track, new position (announce: false): caller sets _heard, no TrackChanged
        _mixer!.ExpectData = true;
        return m;
    }

    /// <summary>Decodes into the ring while there is room. Handles gapless continuation and end of playback.</summary>
    void Fill()
    {
        if (_ring is not { } ring || _current is null) return;
        int ch = _output!.Channels;
        if (_block.Length != BlockFrames * ch) _block = new float[BlockFrames * ch];
        while (_current is not null && ring.Free >= _block.Length)
        {
            int n;
            try { n = _current.Read(_block); }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                RaiseError(_current.Path, SamaiaErrorKind.CorruptFile, e.Message); // damaged mid-file: end this track
                n = 0;
            }
            if (n > 0) { ring.Write(_block.AsSpan(0, n)); continue; }

            _current.Dispose();
            _current = null;
            var next = _nextPath;
            _nextPath = null;
            if (next is not null && TryOpen(next, out var p))
            {
                _current = p;
                _pending.Enqueue(new Marker(ring.Written, p.Path, 0, p.SourcePerOutputFrame, p.SourceRate, p.Duration, p.CanSeek));
            }
            else
            {
                _pending.Enqueue(new Marker(ring.Written, null, 0, 1, 1, TimeSpan.Zero, false));
                _mixer!.ExpectData = false;
            }
        }
    }

    void PromoteMarkers()
    {
        if (_ring is not { } ring) return;
        while (_pending.Count > 0 && ring.ReadCount >= _pending.Peek().RingStart)
        {
            var m = _pending.Dequeue();
            if (m.Path is null)
            {
                _output?.Stop();
                _lastPath = _heard?.Path ?? _lastPath;
                _heard = null;
                SetStatus(PlaybackStatus.Stopped);
                TrackChanged?.Invoke(this, new TrackChangedEventArgs(null, TimeSpan.Zero));
                continue;
            }
            _heard = m;
            _lastPath = m.Path;
            TrackChanged?.Invoke(this, new TrackChangedEventArgs(m.Path, m.Duration));
        }
    }

    /// <summary>Releases the device once a pause fade-out has completed, so a paused player uses no CPU.</summary>
    void StopOutputWhenSilent()
    {
        if (_status == PlaybackStatus.Paused && _output is { IsRunning: true } o && _mixer!.IsSilent) o.Stop();
    }

    /// <summary>Drops buffered audio with an anti-click fade (render thread does the fade + discard).</summary>
    void Flush()
    {
        if (_mixer is not { } m) return;
        if (_output is { IsRunning: true })
        {
            int token = m.RequestFlush();
            var deadline = Environment.TickCount64 + 300;
            while (!m.IsFlushDone(token) && Environment.TickCount64 < deadline) Thread.Sleep(1);
            if (m.IsFlushDone(token)) return;
            // Render thread stalled (device not pulling): stop it, flush directly, and resume if we were playing.
            _output.Stop();
            m.FlushStopped();
            if (_status == PlaybackStatus.Playing) _output.Start();
            return;
        }
        m.FlushStopped();
    }

    bool EnsureOutput()
    {
        if (_output is not null) return true;
        try
        {
            var holder = new RenderSourceHolder();
            var output = _outputs.Open(_deviceId, holder);
            _ring = new SampleRing((int)(output.SampleRate * RingSeconds) * output.Channels);
            _mixer = new RenderMixer(_ring, output.SampleRate, output.Channels, () => _wake.Set());
            holder.Target = _mixer;
            _channels = output.Channels;
            output.Faulted += OnOutputFaulted;
            _output = output;
            ApplyGain();
            return true;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            RaiseError(null, SamaiaErrorKind.DeviceUnavailable, e.Message);
            return false;
        }
    }

    void OnOutputFaulted(Exception e) => Post(() =>
    {
        var heard = _heard;
        var pos = Position;
        bool wasPlaying = _status == PlaybackStatus.Playing;
        CloseOutput();
        RaiseError(heard?.Path, SamaiaErrorKind.DeviceUnavailable, e.Message);
        // Following the system default: try to continue on the new default device. A chosen device that vanished stays paused.
        if (heard?.Path is { } path)
        {
            if (_deviceId is null) DoLoad(path, pos, wasPlaying);
            else { DoLoad(path, pos, autoPlay: false); }
        }
        else SetStatus(PlaybackStatus.Stopped);
    });

    void CloseOutput()
    {
        if (_output is null) return;
        _output.Faulted -= OnOutputFaulted;
        try { _output.Stop(); } catch (Exception) { }
        _output.Dispose();
        _output = null;
        _ring = null;
        _mixer = null;
        _current?.Dispose();
        _current = null;
        _pending.Clear();
        _heard = null;
    }

    void SetStatus(PlaybackStatus s)
    {
        if (_status == s) return;
        _status = s;
        StatusChanged?.Invoke(this, s);
    }

    void RaiseError(string? path, SamaiaErrorKind kind, string message) => Error?.Invoke(this, new PlaybackErrorEventArgs(path, kind, message));

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _wake.Set();
        _worker.Join(2000);
        _wake.Dispose();
    }

    /// <summary>Lets the output be opened before the mixer (which needs the output's format) exists.</summary>
    sealed class RenderSourceHolder : IAudioRenderSource
    {
        public volatile IAudioRenderSource? Target;
        public void Render(Span<float> buffer) { if (Target is { } t) t.Render(buffer); else buffer.Clear(); }
    }
}
