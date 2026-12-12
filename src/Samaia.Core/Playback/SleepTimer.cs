namespace Samaia.Core.Playback;

public enum SleepMode { Off, Timed, EndOfTrack }

/// <summary>
/// Sleep timer (spec 10.1). Timed mode fades the volume out over the last <see cref="FadeDuration"/> and then
/// reports expiry; End-of-Track mode is handled by the controller (no next track is armed).
/// Policy: the timer is not persisted — after a restart it is off.
/// </summary>
public sealed class SleepTimer
{
    public static readonly IReadOnlyList<int> PresetMinutes = [15, 30, 45, 60];
    public static readonly TimeSpan FadeDuration = TimeSpan.FromSeconds(10);

    public SleepMode Mode { get; private set; }
    public DateTime? EndsUtc { get; private set; }

    public void StartTimed(TimeSpan duration, DateTime nowUtc)
    {
        if (duration <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(duration));
        Mode = SleepMode.Timed;
        EndsUtc = nowUtc + duration;
    }

    public void StartEndOfTrack()
    {
        Mode = SleepMode.EndOfTrack;
        EndsUtc = null;
    }

    public void Cancel()
    {
        Mode = SleepMode.Off;
        EndsUtc = null;
    }

    public TimeSpan? Remaining(DateTime nowUtc) => EndsUtc is { } end ? (end - nowUtc < TimeSpan.Zero ? TimeSpan.Zero : end - nowUtc) : null;

    /// <summary>Volume multiplier for the fade (1 outside it) and whether the timer just expired (then it turns itself off).</summary>
    public (float VolumeFactor, bool Expired) Evaluate(DateTime nowUtc)
    {
        if (Mode != SleepMode.Timed || EndsUtc is not { } end) return (1f, false);
        var left = end - nowUtc;
        if (left <= TimeSpan.Zero) { Cancel(); return (0f, true); }
        return left >= FadeDuration ? (1f, false) : ((float)(left / FadeDuration), false);
    }
}
