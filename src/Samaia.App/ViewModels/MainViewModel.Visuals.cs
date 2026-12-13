using System.Collections.ObjectModel;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Samaia.App.Localization;
using Samaia.Core.Input;
using Samaia.Core.Models;
using Samaia.Core.Visuals;
using Samaia.Core.Windowing;

namespace Samaia.App.ViewModels;

public enum HotkeyState { Off, Registered, Invalid, InUse, Failed }

/// <summary>One editable global hotkey row in Settings.</summary>
public sealed partial class HotkeyRow(MainViewModel owner, HotkeyAction action) : ObservableObject
{
    public HotkeyAction Action { get; } = action;
    public string LabelKey => "S.Hotkey." + Action;
    [ObservableProperty] string _gesture = "";
    [ObservableProperty] HotkeyState _state;
    [ObservableProperty] string? _stateText;
    internal bool Syncing;
    partial void OnGestureChanged(string value) { if (!Syncing) owner.OnHotkeyEdited(this); }
}

/// <summary>Themes, visual effects, floating modes, Ghost mode and hotkeys (M3). Window work is done by WindowManager.</summary>
public sealed partial class MainViewModel
{
    const int AccentCacheSize = 256;
    readonly Dictionary<string, Color?> _accentCache = new(StringComparer.OrdinalIgnoreCase);

    public static IReadOnlyList<AppTheme> Themes { get; } = Enum.GetValues<AppTheme>();
    public static IReadOnlyList<DockPosition> DockPositions { get; } = Enum.GetValues<DockPosition>();
    public ObservableCollection<HotkeyRow> HotkeyRows { get; } = [];

    [ObservableProperty] AppTheme _theme = AppTheme.Dark;
    [ObservableProperty] double _glassTintOpacity = 0.55;
    [ObservableProperty] bool _starfieldEnabled = true;
    [ObservableProperty] bool _coverBlendEnabled = true;
    [ObservableProperty] bool _ambientGlowEnabled = true;
    [ObservableProperty] bool _lowPowerRendering;
    [ObservableProperty] bool _reduceMotion;
    [ObservableProperty] bool _alwaysOnTop = true;
    [ObservableProperty] bool _wheelAdjustsVolume = true;
    [ObservableProperty] int _pillCollapseDelayMs = 600;
    [ObservableProperty] bool _lyricsOverlayEnabled;
    [ObservableProperty] bool _minimizeToTray;
    [ObservableProperty] bool _libraryPinned = true;
    /// <summary>Library opened on demand while it is not pinned (not persisted).</summary>
    [ObservableProperty] bool _isLibraryOpen;
    [ObservableProperty] PlayerMode _mode = PlayerMode.Full;
    [ObservableProperty] bool _isGhost;
    [ObservableProperty] bool _isQueueOpen;
    [ObservableProperty] Color? _artAccent;
    [ObservableProperty] string? _volumeOsd;
    [ObservableProperty] string _renderingInfo = "";

    /// <summary>Set by WindowManager: Ghost may only be enabled while its exit hotkey is actually registered.</summary>
    public bool GhostHotkeyReady { get; set; }

    /// <summary>Raised when hotkey gestures change and must be re-registered.</summary>
    public event EventHandler? HotkeysChanged;

    public float OutputLevel => _engine.OutputLevel;
    public bool IsPlaying => Status == Core.Playback.PlaybackStatus.Playing;

    partial void OnStatusChanged(Core.Playback.PlaybackStatus value) => OnPropertyChanged(nameof(IsPlaying));

    void ApplyVisualSettings()
    {
        _syncing = true;
        Theme = _settings.Theme;
        GlassTintOpacity = _settings.GlassTintOpacity;
        StarfieldEnabled = _settings.StarfieldEnabled;
        CoverBlendEnabled = _settings.CoverBlendEnabled;
        AmbientGlowEnabled = _settings.AmbientGlowEnabled;
        LowPowerRendering = _settings.LowPowerRendering;
        ReduceMotion = _settings.ReduceMotion;
        AlwaysOnTop = _settings.AlwaysOnTop;
        WheelAdjustsVolume = _settings.WheelAdjustsVolume;
        PillCollapseDelayMs = _settings.PillCollapseDelayMs;
        LyricsOverlayEnabled = _settings.LyricsOverlayEnabled;
        MinimizeToTray = _settings.MinimizeToTray;
        LibraryPinned = _settings.LibraryPinned;
        HotkeyRows.Clear();
        var defaults = AppSettings.DefaultHotkeys();
        foreach (var action in Enum.GetValues<HotkeyAction>())
        {
            var row = new HotkeyRow(this, action) { Syncing = true };
            // Older/partial settings: missing actions get their default gesture.
            row.Gesture = _settings.Hotkeys.TryGetValue(action, out var g) ? g : defaults[action];
            row.Syncing = false;
            HotkeyRows.Add(row);
        }
        _syncing = false;
    }

    public int ThemeIndex { get => (int)Theme; set { if (value >= 0) Theme = (AppTheme)value; } }
    public bool IsGlassTheme => Theme == AppTheme.Glass;
    [ObservableProperty] string? _backdropInfo;

    partial void OnThemeChanged(AppTheme value)
    {
        OnPropertyChanged(nameof(ThemeIndex));
        OnPropertyChanged(nameof(IsGlassTheme));
        if (_syncing) return;
        UpdateSettings(s => s with { Theme = value });
        _engine.CrossfadeSeconds = _settings.EffectiveCrossfadeSeconds; // Recitation theme forbids overlap
        OnPropertyChanged(nameof(IsRecitationTheme));
    }

    public bool IsRecitationTheme => Theme == AppTheme.Recitation;

    partial void OnGlassTintOpacityChanged(double value) { if (!_syncing) UpdateSettings(s => s with { GlassTintOpacity = Math.Round(value, 2) }); }
    partial void OnStarfieldEnabledChanged(bool value) { if (!_syncing) UpdateSettings(s => s with { StarfieldEnabled = value }); }
    partial void OnCoverBlendEnabledChanged(bool value) { if (!_syncing) UpdateSettings(s => s with { CoverBlendEnabled = value }); }
    partial void OnAmbientGlowEnabledChanged(bool value) { if (!_syncing) UpdateSettings(s => s with { AmbientGlowEnabled = value }); }
    partial void OnLowPowerRenderingChanged(bool value) { if (!_syncing) UpdateSettings(s => s with { LowPowerRendering = value }); }
    partial void OnReduceMotionChanged(bool value) { if (!_syncing) UpdateSettings(s => s with { ReduceMotion = value }); }
    partial void OnAlwaysOnTopChanged(bool value) { if (!_syncing) UpdateSettings(s => s with { AlwaysOnTop = value }); }
    partial void OnWheelAdjustsVolumeChanged(bool value) { if (!_syncing) UpdateSettings(s => s with { WheelAdjustsVolume = value }); }
    partial void OnPillCollapseDelayMsChanged(int value) { if (!_syncing) UpdateSettings(s => s with { PillCollapseDelayMs = Math.Clamp(value, 0, 5000) }); }
    partial void OnLyricsOverlayEnabledChanged(bool value) { if (!_syncing) UpdateSettings(s => s with { LyricsOverlayEnabled = value }); }
    partial void OnMinimizeToTrayChanged(bool value) { if (!_syncing) UpdateSettings(s => s with { MinimizeToTray = value }); }
    partial void OnLibraryPinnedChanged(bool value) { IsLibraryOpen = false; if (!_syncing) UpdateSettings(s => s with { LibraryPinned = value }); }

    // ---- floating modes ----

    [RelayCommand] void ShowFull() => Mode = PlayerMode.Full;
    [RelayCommand] void ShowMini() => Mode = PlayerMode.Mini;
    [RelayCommand] void ShowPill() => Mode = PlayerMode.Pill;
    [RelayCommand] void CycleMode() => Mode = Mode switch { PlayerMode.Full => PlayerMode.Mini, PlayerMode.Mini => PlayerMode.Pill, _ => PlayerMode.Full };
    [RelayCommand] void ToggleQueue() => IsQueueOpen = !IsQueueOpen;
    [RelayCommand] void ToggleLibrary() { if (!LibraryPinned) IsLibraryOpen = !IsLibraryOpen; }

    /// <summary>Closing a floating player returns to the full player, minimized, so playback and the taskbar entry remain.</summary>
    public event EventHandler? FloatingClosed;
    [RelayCommand] void CloseFloating() { Mode = PlayerMode.Full; FloatingClosed?.Invoke(this, EventArgs.Empty); }

    partial void OnModeChanged(PlayerMode value)
    {
        if (value == PlayerMode.Full && IsGhost) IsGhost = false; // the main window is never click-through
        if (!_syncing) UpdateSettings(s => s with { Mode = value });
    }

    internal void RestoreMode() { _syncing = true; Mode = _settings.Mode; _syncing = false; OnPropertyChanged(nameof(Mode)); }

    internal SavedPlacement? GetPlacement(PlayerMode mode) => mode == PlayerMode.Mini ? _settings.MiniPlacement : _settings.PillPlacement;
    internal DockPosition GetDock(PlayerMode mode) => mode == PlayerMode.Mini ? _settings.MiniDock : _settings.PillDock;
    internal MiniPlayerSize MiniSize => _settings.MiniSize;
    internal double FloatingMarginDip => _settings.FloatingMarginDip;
    internal string? LyricsOverlayMonitorId => _settings.LyricsOverlayMonitorId;

    internal void SavePlacement(PlayerMode mode, SavedPlacement placement, DockPosition? dock = null) => UpdateSettings(s => mode == PlayerMode.Mini
        ? s with { MiniPlacement = placement, MiniDock = dock ?? s.MiniDock }
        : s with { PillPlacement = placement, PillDock = dock ?? s.PillDock });

    internal SavedPlacement? MainPlacement => _settings.MainPlacement;
    internal bool MainMaximized => _settings.MainMaximized;
    /// <summary>Only updates memory: called on exit right before <see cref="ShutdownAsync"/> saves the settings.</summary>
    internal void SetMainPlacement(SavedPlacement? placement, bool maximized) => _settings = _settings with { MainPlacement = placement, MainMaximized = maximized };

    internal void SetMiniSize(MiniPlayerSize size) => UpdateSettings(s => s with { MiniSize = size });
    internal void SetLyricsOverlayMonitor(string? id) => UpdateSettings(s => s with { LyricsOverlayMonitorId = id });

    [RelayCommand]
    void ToggleGhost()
    {
        if (IsGhost) { IsGhost = false; return; }
        if (Mode == PlayerMode.Full) { StatusMessage = Loc.Get("Msg.GhostNeedsFloating"); return; }
        // Without a working exit hotkey a click-through window could not be turned back (safety rule).
        if (!GhostHotkeyReady) { StatusMessage = Loc.Get("Msg.GhostNeedsHotkey"); return; }
        IsGhost = true;
    }

    [RelayCommand] void VolumeUp() => ChangeVolumeBy(0.05);
    [RelayCommand] void VolumeDown() => ChangeVolumeBy(-0.05);

    public void ChangeVolumeBy(double delta)
    {
        Volume = Math.Clamp(Math.Round(Volume + delta, 2), 0, 1);
        if (IsMuted && delta > 0) IsMuted = false;
        VolumeOsd = $"{Volume * 100:0}%";
    }

    // ---- hotkeys ----

    internal void OnHotkeyEdited(HotkeyRow row)
    {
        var text = row.Gesture.Trim();
        if (text.Length > 0 && !HotkeyGesture.TryParse(text, out _))
        {
            row.State = HotkeyState.Invalid;
            row.StateText = Loc.Get("Msg.HotkeyInvalid");
            return;
        }
        UpdateSettings(s => s with { Hotkeys = HotkeyRows.ToDictionary(r => r.Action, r => r.Gesture.Trim()) });
        HotkeysChanged?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    void ResetHotkeys()
    {
        var d = AppSettings.DefaultHotkeys();
        foreach (var r in HotkeyRows) { r.Syncing = true; r.Gesture = d[r.Action]; r.Syncing = false; }
        UpdateSettings(s => s with { Hotkeys = d });
        HotkeysChanged?.Invoke(this, EventArgs.Empty);
    }

    internal void ReportHotkey(HotkeyAction action, HotkeyState state)
    {
        var row = HotkeyRows.FirstOrDefault(r => r.Action == action);
        if (row is null) return;
        row.State = state;
        row.StateText = state switch
        {
            HotkeyState.Registered => "✓",
            HotkeyState.InUse => Loc.Get("Msg.HotkeyInUse"),
            HotkeyState.Invalid => Loc.Get("Msg.HotkeyInvalid"),
            HotkeyState.Failed => Loc.Get("Msg.HotkeyFailed"),
            _ => null,
        };
    }

    // ---- accent from artwork ----

    /// <summary>Runs on a worker thread with a frozen bitmap; returns the cached accent for the file.</summary>
    Color? ComputeAccent(string path, BitmapSource? art)
    {
        lock (_accentCache)
            if (_accentCache.TryGetValue(path, out var cached)) return cached;
        Color? result = null;
        if (art is not null)
        {
            var small = new TransformedBitmap(art, new ScaleTransform(32.0 / art.PixelWidth, 32.0 / art.PixelHeight));
            var bgra = new FormatConvertedBitmap(small, PixelFormats.Bgra32, null, 0);
            var px = new byte[bgra.PixelWidth * bgra.PixelHeight * 4];
            bgra.CopyPixels(px, bgra.PixelWidth * 4, 0);
            if (AccentColor.Extract(px) is { } c) result = Color.FromRgb(c.R, c.G, c.B);
        }
        lock (_accentCache)
        {
            if (_accentCache.Count >= AccentCacheSize) _accentCache.Clear();
            _accentCache[path] = result;
        }
        return result;
    }
}
