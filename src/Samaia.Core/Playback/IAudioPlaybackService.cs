using Samaia.Core.Audio;
using Samaia.Core.Errors;

namespace Samaia.Core.Playback;

public enum PlaybackStatus { Stopped, Loading, Playing, Paused }

/// <summary>An active A–B loop on the audible track.</summary>
public sealed record LoopRange(TimeSpan A, TimeSpan B);

public sealed class PlaybackErrorEventArgs(string? path, SamaiaErrorKind kind, string message) : EventArgs
{
    public string? Path { get; } = path;
    public SamaiaErrorKind Kind { get; } = kind;
    public string Message { get; } = message;
}

public sealed class TrackChangedEventArgs(string? path, TimeSpan duration) : EventArgs
{
    /// <summary>The file now audible, or null when playback ran out of tracks.</summary>
    public string? Path { get; } = path;
    public TimeSpan Duration { get; } = duration;
}

/// <summary>
/// Serialized audio engine facade. All methods are non-blocking and thread-safe: commands are queued to the
/// audio worker thread. Events are raised on the worker thread; UI code must marshal to its dispatcher.
/// </summary>
public interface IAudioPlaybackService : IDisposable
{
    PlaybackStatus Status { get; }
    /// <summary>The file currently audible (lags decoding by the output buffer).</summary>
    string? CurrentPath { get; }
    /// <summary>Audible position, computed from samples actually consumed by the output.</summary>
    TimeSpan Position { get; }
    TimeSpan Duration { get; }
    bool CanSeek { get; }

    /// <summary>0..1, applied with a short ramp (no zipper noise).</summary>
    float Volume { get; set; }

    /// <summary>Approximate RMS of what is being heard (0 when not playing). Cheap, lock-free; for visuals only.</summary>
    float OutputLevel { get; }
    bool IsMuted { get; set; }

    /// <summary>Output device id, or null to follow the Windows default device.</summary>
    string? OutputDeviceId { get; set; }

    /// <summary>Pitch-preserving speed, 0.5–2.5. Changing it re-buffers from the current position.</summary>
    double Tempo { get; set; }
    /// <summary>0 = gapless transitions; 1–6 s = equal-power crossfade into the SetNext track (takes precedence over gapless).</summary>
    double CrossfadeSeconds { get; set; }
    bool NormalizationEnabled { get; set; }
    EqualizerSettings Equalizer { get; set; }
    /// <summary>Re-reads the normalization gain for a file whose loudness was just measured.</summary>
    void RefreshTrackGain(string path);

    LoopRange? Loop { get; }
    /// <summary>Repeats [a, b) of the audible track with sample-accurate boundaries. Ignored if shorter than 100 ms or not seekable.</summary>
    void SetLoop(TimeSpan a, TimeSpan b);
    void ClearLoop();

    void Load(string path, TimeSpan startAt, bool autoPlay);
    /// <summary>The track to continue with gaplessly when the current one ends naturally; null = stop at end.</summary>
    void SetNext(string? path);
    void Play();
    void Pause();
    void Stop();
    void Seek(TimeSpan position);

    event EventHandler<PlaybackStatus>? StatusChanged;
    /// <summary>Raised when the audible track changes, including the gapless switch to the SetNext track.</summary>
    event EventHandler<TrackChangedEventArgs>? TrackChanged;
    event EventHandler<PlaybackErrorEventArgs>? Error;
}

public sealed record AudioDeviceInfo(string Id, string Name, bool IsDefault);

public interface IAudioDeviceService
{
    IReadOnlyList<AudioDeviceInfo> GetOutputDevices();
    /// <summary>Raised (on a background thread) when devices are added/removed or the default changes.</summary>
    event EventHandler? DevicesChanged;
}
