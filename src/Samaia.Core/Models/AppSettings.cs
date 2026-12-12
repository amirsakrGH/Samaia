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

    /// <summary>0 = gapless; 1–6 s crossfade. Forced off in Recitation mode.</summary>
    public double CrossfadeSeconds { get; init; }
    public bool NormalizationEnabled { get; init; }
    public bool EqualizerEnabled { get; init; }
    public float[] EqualizerGainsDb { get; init; } = new float[10];
    public double PlaybackSpeed { get; init; } = 1.0;
    public bool HistoryEnabled { get; init; } = true;
    /// <summary>Recitation & Focus: no crossfade or decorative overlap (spec 6.2).</summary>
    public bool RecitationMode { get; init; }

    public double EffectiveCrossfadeSeconds => RecitationMode ? 0 : CrossfadeSeconds;
}
