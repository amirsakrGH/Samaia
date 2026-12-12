using System.Collections.Concurrent;
using Samaia.Audio.Abstractions;
using Samaia.Audio.DSP;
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
    const double LoopEdgeFadeSeconds = 0.004;
    const double TrackGainRampSeconds = 0.05;

    readonly IAudioDecoderFactory _decoders;
    readonly IAudioOutputFactory _outputs;
    readonly Func<ITimeStretchProcessor> _stretchFactory;
    readonly ITrackGainProvider? _gains;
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
    float[] _mix = [];
    string? _deviceId;
    double _tempo = 1.0;
    bool _normalize;
    EqualizerSettings _eq = EqualizerSettings.Flat;

    // A–B loop (worker-owned) and crossfade state
    (string Path, long A, long B)? _loop;
    int _loopFadeInLeft;
    TrackPipeline? _fadingOut;   // outgoing track during a crossfade
    long _fadePos, _fadeLen;
    TrackPipeline? _crossNext;   // incoming track opened early, waiting for the crossfade start

    // Published for other threads
    volatile Marker? _heard;
    volatile PlaybackStatus _status = PlaybackStatus.Stopped;
    volatile float _volume = 1f;
    volatile bool _muted;
    volatile LoopRange? _loopRange;
    double _publishedTempo = 1.0, _crossfadeSeconds;

    /// <summary>Where in the ring a track (or the end of playback, Path == null) starts being audible.</summary>
    /// <remarks>Announce = false: same track at a new position (A–B loop wrap), no TrackChanged.</remarks>
    sealed record Marker(long RingStart, string? Path, long SourceStart, double SourcePerRingFrame, int SourceRate, TimeSpan Duration, bool CanSeek, bool Announce = true);

    public PlaybackEngine(IAudioDecoderFactory decoders, IAudioOutputFactory outputs,
        Func<ITimeStretchProcessor>? stretchFactory = null, ITrackGainProvider? gains = null)
    {
        _decoders = decoders;
        _outputs = outputs;
        _stretchFactory = stretchFactory ?? (() => new SoundTouchTimeStretch());
        _gains = gains;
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
    public float OutputLevel => _status == PlaybackStatus.Playing ? _mixer?.Level ?? 0f : 0f; // a stopped device leaves a stale value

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

    public double Tempo
    {
        get => Volatile.Read(ref _publishedTempo);
        set
        {
            double t = Math.Clamp(value, ITimeStretchProcessor.MinTempo, ITimeStretchProcessor.MaxTempo);
            Volatile.Write(ref _publishedTempo, t);
            Post(() => DoSetTempo(t));
        }
    }

    public double CrossfadeSeconds
    {
        get => Volatile.Read(ref _crossfadeSeconds);
        set => Volatile.Write(ref _crossfadeSeconds, value <= 0 ? 0 : Math.Clamp(value, 1, 6));
    }

    public bool NormalizationEnabled
    {
        get => _normalize;
        set => Post(() => { _normalize = value; UpdateGains(null); });
    }

    public EqualizerSettings Equalizer
    {
        get => _eq;
        set { _eq = value; Post(() => _mixer?.Dsp.SetEqualizer(value)); }
    }

    public void RefreshTrackGain(string path) => Post(() => UpdateGains(path));

    public LoopRange? Loop => _loopRange;
    public void SetLoop(TimeSpan a, TimeSpan b) => Post(() => DoSetLoop(a, b));
    public void ClearLoop() => Post(DoClearLoop);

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
        WakeWorker();
    }

    void WakeWorker()
    {
        try { _wake.Set(); }
        catch (ObjectDisposedException) { } // shutting down
    }

    // Perceptual volume curve: squared slider value.
    void ApplyGain() { if (_mixer is { } m) m.TargetGain = _muted ? 0f : _volume * _volume; }

    void WorkerLoop()
    {
        while (!_disposed)
        {
            while (!_disposed && _commands.TryDequeue(out var cmd))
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
            if (!_disposed) _wake.WaitOne(_status == PlaybackStatus.Playing || waitingForFade ? 100 : Timeout.Infinite);
        }
        CloseOutput();
        _wake.Dispose(); // owned by the worker: Dispose() may return before a busy worker reaches this point
    }

    void DoLoad(string path, TimeSpan startAt, bool autoPlay)
    {
        SetStatus(PlaybackStatus.Loading);
        if (!EnsureOutput()) { SetStatus(PlaybackStatus.Stopped); return; }
        Flush();
        _current?.Dispose();
        _current = null;
        CancelTransitions();
        SetLoopState(null);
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
        CancelTransitions();
        SetLoopState(null);
        _pending.Clear();
        _lastPath = _heard?.Path ?? _lastPath;
        _heard = null;
        SetStatus(PlaybackStatus.Stopped);
    }

    void DoSeek(TimeSpan position)
    {
        var heard = _heard;
        if (heard?.Path is null || !heard.CanSeek) return;
        if (_loopRange is { } r && (position < r.A || position >= r.B)) SetLoopState(null); // seeking out of the segment ends the loop
        CancelTransitions();
        // The decoder may already be on the gaplessly queued next track; seek applies to what the user hears.
        if (_current?.Path != heard.Path)
        {
            _current?.Dispose();
            _current = null;
            if (!TryOpen(heard.Path, out var p)) { ClearToStopped(); return; }
            _current = p;
        }
        Flush();
        _current.Tempo = _tempo;
        long frame = (long)Math.Round(Math.Clamp(position.TotalSeconds, 0, heard.Duration.TotalSeconds) * _current.SourceRate);
        _current.Seek(frame);
        _loopFadeInLeft = 0;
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
            pipeline = new TrackPipeline(path, decoder, _output!.SampleRate, _output.Channels, _tempo, _stretchFactory);
            pipeline.Gain = pipeline.AppliedGain = GainFor(path);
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

    /// <summary>Decodes into the ring while there is room. Handles A–B loops, crossfades, gapless continuation and end of playback.</summary>
    void Fill()
    {
        if (_ring is not { } ring || _current is null) return;
        int ch = _output!.Channels;
        if (_block.Length != BlockFrames * ch) { _block = new float[BlockFrames * ch]; _mix = new float[BlockFrames * ch]; }
        while (_current is not null && ring.Free >= _block.Length)
        {
            var cur = _current;
            int frames = BlockFrames;
            long untilB = long.MaxValue;
            bool looping = _loop is { } lp && string.Equals(lp.Path, cur.Path, StringComparison.OrdinalIgnoreCase);
            if (looping)
            {
                // Cut exactly at B (in output frames), then restart the decoder at A: no drift, however many passes.
                untilB = cur.OutputFramesUntil(_loop!.Value.B);
                if (untilB <= 0) { WrapLoop(cur); continue; }
                frames = (int)Math.Min(frames, untilB);
            }
            else if (_fadingOut is null)
            {
                long untilCrossfade = MaybeStartCrossfade(cur);
                cur = _current!;
                frames = (int)Math.Min(frames, untilCrossfade); // stop exactly where the overlap must begin
            }

            int n;
            try { n = cur.Read(_block.AsSpan(0, frames * ch)); }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                RaiseError(cur.Path, SamaiaErrorKind.CorruptFile, e.Message); // damaged mid-file: end this track
                n = 0;
            }
            if (n > 0)
            {
                var span = _block.AsSpan(0, n);
                ApplyTrackGain(cur, span, ch);
                if (looping) ApplyLoopEdges(span, ch, untilB);
                if (_fadingOut is not null) MixCrossfade(span, ch);
                ring.Write(span);
                continue;
            }
            if (looping) { WrapLoop(cur); continue; } // decoder ended before B (length estimate was long)

            _fadingOut?.Dispose();
            _fadingOut = null;
            _current.Dispose();
            _current = null;
            TrackPipeline? p = _crossNext;
            _crossNext = null;
            var next = _nextPath;
            _nextPath = null;
            if (p is not null || next is not null && TryOpen(next, out p))
            {
                _current = p;
                _pending.Enqueue(new Marker(ring.Written, p!.Path, p.SourcePosition, p.SourcePerOutputFrame, p.SourceRate, p.Duration, p.CanSeek));
            }
            else
            {
                _pending.Enqueue(new Marker(ring.Written, null, 0, 1, 1, TimeSpan.Zero, false));
                _mixer!.ExpectData = false;
            }
        }
    }

    void WrapLoop(TrackPipeline cur)
    {
        cur.Seek(_loop!.Value.A);
        _pending.Enqueue(new Marker(_ring!.Written, cur.Path, cur.SourcePosition, cur.SourcePerOutputFrame, cur.SourceRate, cur.Duration, cur.CanSeek, Announce: false));
        _loopFadeInLeft = (int)(LoopEdgeFadeSeconds * _output!.SampleRate);
    }

    /// <summary>Short fade-out into B and fade-in after A so the wrap does not click. Boundaries themselves do not move.</summary>
    void ApplyLoopEdges(Span<float> span, int ch, long untilB)
    {
        int fadeFrames = (int)(LoopEdgeFadeSeconds * _output!.SampleRate);
        int frames = span.Length / ch;
        for (int f = 0; f < frames; f++)
        {
            float g = 1f;
            long toB = untilB - f;
            if (toB <= fadeFrames) g = (float)toB / fadeFrames;
            if (_loopFadeInLeft > 0) { g *= 1f - (float)_loopFadeInLeft / fadeFrames; _loopFadeInLeft--; }
            if (g < 1f) for (int c = 0; c < ch; c++) span[f * ch + c] *= g;
        }
    }

    /// <summary>Starts the crossfade when due. Returns how many frames may still be read before it must start.</summary>
    long MaybeStartCrossfade(TrackPipeline cur)
    {
        double seconds = CrossfadeSeconds;
        if (seconds <= 0 || cur.RemainingOutputFrames is not long remaining || cur.LengthFrames is not long len) return long.MaxValue;
        if (_crossNext is null && _nextPath is null) return long.MaxValue;
        int rate = _output!.SampleRate;
        long want = Math.Min((long)(seconds * rate), (long)(len / cur.SourcePerOutputFrame / 2)); // at most half of the outgoing track
        if (remaining > want) return remaining - want;
        if (_crossNext is null)
        {
            var next = _nextPath!;
            _nextPath = null;
            if (!TryOpen(next, out var opened)) return long.MaxValue; // error raised; playback ends normally after this track
            _crossNext = opened;
        }
        var p = _crossNext;
        if (p.LengthFrames is long nlen) want = Math.Min(want, (long)(nlen / p.SourcePerOutputFrame / 2)); // and half of the incoming one
        if (remaining > want) return remaining - want;
        // Start: the incoming track becomes current (and owns the audible position); the outgoing one fades over its remaining frames.
        _crossNext = null;
        _fadingOut = cur;
        _fadeLen = Math.Max(1, remaining);
        _fadePos = 0;
        _current = p;
        _pending.Enqueue(new Marker(_ring!.Written, p.Path, p.SourcePosition, p.SourcePerOutputFrame, p.SourceRate, p.Duration, p.CanSeek));
        return long.MaxValue;
    }

    /// <summary>Equal-power mix of the outgoing track into the incoming block.</summary>
    void MixCrossfade(Span<float> incoming, int ch)
    {
        var a = _fadingOut!;
        int frames = incoming.Length / ch;
        int got;
        try { got = a.Read(_mix.AsSpan(0, frames * ch)) / ch; }
        catch (Exception e) when (e is not OutOfMemoryException) { RaiseError(a.Path, SamaiaErrorKind.CorruptFile, e.Message); got = 0; }
        ApplyTrackGain(a, _mix.AsSpan(0, got * ch), ch);
        for (int f = 0; f < frames; f++)
        {
            double t = Math.Min(1.0, (_fadePos + f + 0.5) / _fadeLen) * Math.PI / 2;
            float gin = (float)Math.Sin(t), gout = (float)Math.Cos(t);
            for (int c = 0; c < ch; c++)
            {
                int i = f * ch + c;
                incoming[i] = incoming[i] * gin + (f < got ? _mix[i] * gout : 0f);
            }
        }
        _fadePos += frames;
        if (got < frames || _fadePos >= _fadeLen)
        {
            a.Dispose();
            _fadingOut = null;
        }
    }

    void ApplyTrackGain(TrackPipeline p, Span<float> span, int ch)
    {
        float target = p.Gain, g = p.AppliedGain;
        if (target == 1f && g == 1f) return;
        float k = (float)(1 - Math.Exp(-1.0 / (TrackGainRampSeconds * _output!.SampleRate)));
        for (int f = 0; f < span.Length / ch; f++)
        {
            g += (target - g) * k;
            for (int c = 0; c < ch; c++) span[f * ch + c] *= g;
        }
        p.AppliedGain = MathF.Abs(target - g) < 1e-4f ? target : g;
    }

    float GainFor(string path)
    {
        if (!_normalize || _gains?.GetGainDb(path) is not double db) return 1f;
        return (float)Math.Pow(10, Math.Clamp(db, -12, 12) / 20);
    }

    void UpdateGains(string? path)
    {
        foreach (var p in new[] { _current, _fadingOut, _crossNext })
            if (p is not null && (path is null || string.Equals(p.Path, path, StringComparison.OrdinalIgnoreCase)))
                p.Gain = GainFor(p.Path);
    }

    void CancelTransitions()
    {
        _fadingOut?.Dispose();
        _fadingOut = null;
        _crossNext?.Dispose();
        _crossNext = null;
    }

    void DoSetTempo(double tempo)
    {
        if (Math.Abs(tempo - _tempo) < 1e-6) return;
        _tempo = tempo;
        // Re-buffer from what is audible now so the new speed is heard within one fade, not after the 0.5 s ring.
        if (_heard is { Path: not null, CanSeek: true }) DoSeek(Position);
        else if (_current is not null) _current.Tempo = tempo;
    }

    void DoSetLoop(TimeSpan a, TimeSpan b)
    {
        var heard = _heard;
        if (heard?.Path is null) return;
        if (!heard.CanSeek) { RaiseError(heard.Path, SamaiaErrorKind.UnsupportedFeature, "A–B loop needs a seekable file."); return; }
        long lengthFrames = (long)(heard.Duration.TotalSeconds * heard.SourceRate);
        if (AbLoop.Create((long)Math.Round(a.TotalSeconds * heard.SourceRate), (long)Math.Round(b.TotalSeconds * heard.SourceRate),
                lengthFrames > 0 ? lengthFrames : null, heard.SourceRate) is not { } loop) return;
        _loop = (heard.Path, loop.StartFrame, loop.EndFrame);
        _loopRange = new LoopRange(TimeSpan.FromSeconds((double)loop.StartFrame / heard.SourceRate), TimeSpan.FromSeconds((double)loop.EndFrame / heard.SourceRate));
        CancelTransitions();
        var pos = Position;
        // Outside the segment: jump to A. Inside, but already decoded past B (or onto the next track): re-buffer from here.
        if (pos < _loopRange.A || pos >= _loopRange.B) DoSeek(_loopRange.A);
        else if (_current is null || _current.Path != heard.Path || _current.SourcePosition > loop.EndFrame) DoSeek(pos);
    }

    void DoClearLoop()
    {
        if (_loop is null) return;
        SetLoopState(null);
        // The ring may already hold a wrap back to A; drop it so playback simply continues past B.
        if (_pending.Any(m => !m.Announce) && _heard is { Path: not null }) DoSeek(Position);
    }

    void SetLoopState((string Path, long A, long B)? loop)
    {
        _loop = loop;
        if (loop is null) _loopRange = null;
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
            if (!m.Announce) continue;
            _lastPath = m.Path;
            if (_loop is { } lp && !string.Equals(lp.Path, m.Path, StringComparison.OrdinalIgnoreCase)) SetLoopState(null);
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
            _mixer = new RenderMixer(_ring, output.SampleRate, output.Channels, WakeWorker);
            holder.Target = _mixer;
            _channels = output.Channels;
            output.Faulted += OnOutputFaulted;
            _output = output;
            _mixer.Dsp.SetEqualizer(_eq);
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
        CancelTransitions();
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
    }

    /// <summary>Lets the output be opened before the mixer (which needs the output's format) exists.</summary>
    sealed class RenderSourceHolder : IAudioRenderSource
    {
        public volatile IAudioRenderSource? Target;
        public void Render(Span<float> buffer) { if (Target is { } t) t.Render(buffer); else buffer.Clear(); }
    }
}
