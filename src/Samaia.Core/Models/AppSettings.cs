using Samaia.Core.Windowing;

namespace Samaia.Core.Models;

public enum AppLanguage { Arabic, English }
public enum AppTheme { Dark, Light, Glass, Recitation }
public enum PlayerMode { Full, Mini, Pill }
public enum MiniPlayerSize { Compact, Medium, Large }

/// <summary>Global hotkey actions (spec 9.6). Gestures are stored as text, e.g. "Ctrl+Alt+G"; empty = not registered.</summary>
public enum HotkeyAction { PlayPause, Next, Previous, VolumeUp, VolumeDown, CycleMode, ToggleGhost, SeekBack, SeekForward }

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

    // ---- M3: visuals and floating modes ----
    /// <summary>App-owned tint over the native/fallback glass (the DWM material itself has no opacity control).</summary>
    public double GlassTintOpacity { get; init; } = 0.55;
    public bool StarfieldEnabled { get; init; } = true;
    public bool CoverBlendEnabled { get; init; } = true;
    public bool AmbientGlowEnabled { get; init; } = true;
    /// <summary>Caps app-owned animation loops at 30 FPS instead of 60.</summary>
    public bool LowPowerRendering { get; init; }

    public PlayerMode Mode { get; init; } = PlayerMode.Full;
    public bool AlwaysOnTop { get; init; } = true;
    public bool WheelAdjustsVolume { get; init; } = true;
    public MiniPlayerSize MiniSize { get; init; } = MiniPlayerSize.Medium;
    public DockPosition MiniDock { get; init; } = DockPosition.BottomRight;
    public DockPosition PillDock { get; init; } = DockPosition.TopCenter;
    public double FloatingMarginDip { get; init; } = 16;
    public int PillCollapseDelayMs { get; init; } = 600;
    public SavedPlacement? MiniPlacement { get; init; }
    public SavedPlacement? PillPlacement { get; init; }
    /// <summary>Main window's last normal (not maximized) placement; null = default centred.</summary>
    public SavedPlacement? MainPlacement { get; init; }
    public bool MainMaximized { get; init; }
    public bool LyricsOverlayEnabled { get; init; }
    /// <summary>Minimizing the main window hides it to the tray icon instead of the taskbar.</summary>
    public bool MinimizeToTray { get; init; }
    /// <summary>Library panel always shown; false = hidden until opened, with now-playing centred.</summary>
    public bool LibraryPinned { get; init; }
    /// <summary>Asks GitHub for a newer release at start and daily (the app's only network use).</summary>
    public bool CheckForUpdates { get; init; } = true;
    /// <summary>Monitor for the lyrics overlay; null = the monitor of the active player window.</summary>
    public string? LyricsOverlayMonitorId { get; init; }

    public Dictionary<HotkeyAction, string> Hotkeys { get; init; } = DefaultHotkeys();

    public static Dictionary<HotkeyAction, string> DefaultHotkeys() => new()
    {
        [HotkeyAction.PlayPause] = "Ctrl+Alt+P",
        [HotkeyAction.Next] = "Ctrl+Alt+Right",
        [HotkeyAction.Previous] = "Ctrl+Alt+Left",
        [HotkeyAction.VolumeUp] = "Ctrl+Alt+Up",
        [HotkeyAction.VolumeDown] = "Ctrl+Alt+Down",
        [HotkeyAction.CycleMode] = "Ctrl+Alt+M",
        [HotkeyAction.ToggleGhost] = "Ctrl+Alt+G",
        [HotkeyAction.SeekBack] = "",
        [HotkeyAction.SeekForward] = "",
    };

    /// <summary>The Recitation theme implies the recitation audio policy (no crossfade / decorative overlap).</summary>
    public bool IsRecitation => RecitationMode || Theme == AppTheme.Recitation;
    public double EffectiveCrossfadeSeconds => IsRecitation ? 0 : CrossfadeSeconds;
}
