namespace Samaia.Core.Playback;

/// <summary>Smart resume rules (spec 5.4).</summary>
public static class ResumePolicy
{
    /// <summary>Positions this close to the end are treated as "finished" and not resumed.</summary>
    public static readonly TimeSpan EndGuard = TimeSpan.FromSeconds(15);
    /// <summary>Positions this close to the start are not worth saving.</summary>
    public static readonly TimeSpan StartGuard = TimeSpan.FromSeconds(5);
    /// <summary>A duration mismatch above this means the file content changed.</summary>
    public static readonly TimeSpan DurationTolerance = TimeSpan.FromSeconds(2);

    public static bool AppliesTo(TimeSpan duration, int minMinutes) => duration >= TimeSpan.FromMinutes(minMinutes);

    public static bool IsWorthSaving(TimeSpan position, TimeSpan duration) => position > StartGuard && position < duration - EndGuard;

    /// <summary>Returns where to start, or null to start from the beginning.</summary>
    public static TimeSpan? Validate(TimeSpan saved, TimeSpan savedDuration, TimeSpan currentDuration)
    {
        if (currentDuration <= TimeSpan.Zero) return null;
        if ((savedDuration - currentDuration).Duration() > DurationTolerance) return null;
        if (!IsWorthSaving(saved, currentDuration)) return null;
        return saved;
    }
}
