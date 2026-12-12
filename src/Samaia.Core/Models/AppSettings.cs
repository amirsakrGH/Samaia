namespace Samaia.Core.Models;

public enum AppLanguage { Arabic, English }
public enum AppTheme { Dark, Light, Glass, Recitation }

/// <summary>User settings. Every property has a safe default so older/partial saved JSON always loads.</summary>
public sealed record AppSettings
{
    public AppLanguage Language { get; init; } = AppLanguage.Arabic;
    public AppTheme Theme { get; init; } = AppTheme.Dark;
    public double Volume { get; init; } = 0.8;
    public bool IsMuted { get; init; }
    /// <summary>Null = follow the Windows default output device.</summary>
    public string? OutputDeviceId { get; init; }
    public bool ResumeEnabled { get; init; } = true;
    /// <summary>Files at least this long get automatic resume positions (spec 5.4: 10 minutes).</summary>
    public int ResumeMinMinutes { get; init; } = 10;
    /// <summary>Do not auto-play after a crash/restart unless the user opts in (spec 11.4).</summary>
    public bool AutoResumePlaybackOnStart { get; init; }
    public bool ReduceMotion { get; init; }
}
