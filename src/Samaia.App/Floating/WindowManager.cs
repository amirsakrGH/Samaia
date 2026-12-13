using System.ComponentModel;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Samaia.App.Localization;
using Samaia.App.Theming;
using Samaia.App.ViewModels;
using Samaia.Core.Input;
using Samaia.Core.Models;
using Samaia.Core.Windowing;
using Samaia.Platform.Windows.Input;
using Samaia.Platform.Windows.MultiMonitor;
using Samaia.Platform.Windows.Windowing;
using Serilog;

namespace Samaia.App.Floating;

/// <summary>
/// Owns the player windows and switches between Full / Mini / Pill (spec 9), applies Ghost mode, the theme, the
/// lyrics overlay and the global hotkeys. All members run on the UI thread.
/// </summary>
public sealed class WindowManager : IDisposable
{
    readonly MainWindow _main;
    readonly MainViewModel _vm;
    readonly MonitorService _monitors = new();
    HotkeyService? _hotkeys;
    MiniPlayerWindow? _mini;
    PillWindow? _pill;
    LyricsOverlayWindow? _overlay;
    PlayerMode _shown = PlayerMode.Full;
    int _switchVersion;

    public WindowManager(MainWindow main, MainViewModel vm)
    {
        _main = main;
        _vm = vm;
        vm.PropertyChanged += OnVmChanged;
        vm.HotkeysChanged += (_, _) => RegisterHotkeys();
        vm.SettingsLoaded += (_, _) => OnSettingsLoaded();
        vm.FloatingClosed += (_, _) => _main.WindowState = WindowState.Minimized;
        vm.RenderingInfo = DescribeRendering();
        Log.Information("Rendering: {Info}; OS build {Build}", vm.RenderingInfo, Environment.OSVersion.Version.Build);
    }

    static string DescribeRendering()
    {
        int tier = RenderCapability.Tier >> 16;
        return tier == 0 ? Loc.Get("Msg.RenderSoftware") : Loc.Format("Msg.RenderHardware", tier);
    }

    void OnSettingsLoaded()
    {
        if (_vm.Theme != ThemeManager.Current) ThemeManager.Apply(_vm.Theme);
        _hotkeys ??= CreateHotkeys();
        RegisterHotkeys();
        RestoreMainPlacement();
        _vm.RestoreMode(); // raises Mode → ApplyMode
        UpdateOverlay();
    }

    HotkeyService CreateHotkeys()
    {
        var h = new HotkeyService();
        h.Pressed += (_, id) => OnHotkey((HotkeyAction)(id - 1));
        return h;
    }

    void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MainViewModel.Theme):
                ThemeManager.Apply(_vm.Theme);
                break;
            case nameof(MainViewModel.Mode):
                _ = ApplyModeAsync(_vm.Mode);
                break;
            case nameof(MainViewModel.IsGhost):
                ApplyGhost();
                break;
            case nameof(MainViewModel.AlwaysOnTop):
                if (_mini is not null) _mini.Topmost = _vm.AlwaysOnTop;
                if (_pill is not null) _pill.Topmost = _vm.AlwaysOnTop;
                break;
            case nameof(MainViewModel.LyricsOverlayEnabled) or nameof(MainViewModel.CurrentLyric) or nameof(MainViewModel.HasLyrics) or nameof(MainViewModel.IsPlaying):
                UpdateOverlay();
                break;
            case nameof(MainViewModel.FlowDirection):
                _vm.RenderingInfo = DescribeRendering();
                break;
        }
    }

    // ---------- modes ----------

    Window? Floating(PlayerMode mode) => mode switch { PlayerMode.Mini => _mini, PlayerMode.Pill => _pill, _ => null };

    async Task ApplyModeAsync(PlayerMode mode)
    {
        if (mode == _shown) return;
        int version = ++_switchVersion;
        var previous = _shown;
        _shown = mode;
        if (mode == PlayerMode.Full)
        {
            Floating(previous)?.Hide();
            _main.Show();
            if (_main.WindowState == WindowState.Minimized) _main.WindowState = WindowState.Normal;
            _main.Activate();
            _main.PlayEnterAnimation();
        }
        else
        {
            var target = mode == PlayerMode.Mini ? (Window)(_mini ??= new MiniPlayerWindow(_vm, _monitors)) : _pill ??= new PillWindow(_vm, _monitors);
            var controller = target is MiniPlayerWindow m ? m.Controller : ((PillWindow)target).Controller;
            if (target is PillWindow p) p.ApplyDock(_vm.GetDock(PlayerMode.Pill));
            controller.PlaceInitial();
            target.Topmost = _vm.AlwaysOnTop;
            if (previous == PlayerMode.Full) await _main.PlayExitAnimationAsync(); // morph: main glides out as the floating card grows in
            if (version != _switchVersion) return; // a newer switch won
            Floating(previous)?.Hide();
            target.Show();
            if (target is MiniPlayerWindow mw) mw.AnimateIn(); else ((PillWindow)target).AnimateIn();
            if (previous == PlayerMode.Full) _main.Hide();
            ApplyGhost();
        }
        UpdateOverlay();
    }

    // Last Normal-state placement: while maximized/minimized the window rect is not the one to restore.
    SavedPlacement? _lastNormal;
    bool _maximizedBeforeMinimize;

    void TrackMainPlacement()
    {
        if (_main.WindowState != WindowState.Normal || _main.InPresentation) return;
        var hwnd = new WindowInteropHelper(_main).Handle;
        if (hwnd == 0) return;
        var r = WindowBounds.Get(hwnd);
        _lastNormal = new SavedPlacement(WindowPlacementCalculator.MonitorFor(r, _monitors.GetMonitors()).Id, r, _main.ActualWidth, _main.ActualHeight);
    }

    /// <summary>Puts the main window back where it was last session; falls back to the primary monitor if that monitor is gone.</summary>
    void RestoreMainPlacement()
    {
        var hwnd = new WindowInteropHelper(_main).Handle;
        if (_vm.MainPlacement is { } saved && hwnd != 0)
        {
            var (mon, r) = WindowPlacementCalculator.Restore(saved, _monitors.GetMonitors(), saved.WidthDip, saved.HeightDip, DockPosition.TopCenter, 16);
            _main.Width = Math.Max(_main.MinWidth, r.Width / mon.Scale);
            _main.Height = Math.Max(_main.MinHeight, r.Height / mon.Scale);
            WindowBounds.MoveTo(hwnd, r.X, r.Y);
            if (_vm.MainMaximized) _main.WindowState = WindowState.Maximized;
        }
        TrackMainPlacement();
        // Deferred: during maximize, LocationChanged fires while WindowState still reads Normal.
        _main.LocationChanged += (_, _) => _main.Dispatcher.BeginInvoke(TrackMainPlacement, System.Windows.Threading.DispatcherPriority.Background);
        _main.SizeChanged += (_, _) => _main.Dispatcher.BeginInvoke(TrackMainPlacement, System.Windows.Threading.DispatcherPriority.Background);
        _main.StateChanged += (_, _) =>
        {
            if (_main.WindowState == WindowState.Maximized) _maximizedBeforeMinimize = true;
            else if (_main.WindowState == WindowState.Normal) { _maximizedBeforeMinimize = false; TrackMainPlacement(); }
        };
    }

    /// <summary>Called on exit before the settings are saved.</summary>
    public void SaveMainPlacement()
    {
        TrackMainPlacement();
        bool maximized = _main.WindowState == WindowState.Maximized || (_main.WindowState == WindowState.Minimized && _maximizedBeforeMinimize);
        _vm.SetMainPlacement(_lastNormal ?? _vm.MainPlacement, maximized);
    }

    void ApplyGhost()
    {
        bool on = _vm.IsGhost && _shown != PlayerMode.Full;
        _mini?.Controller.SetGhost(on && _shown == PlayerMode.Mini);
        _pill?.Controller.SetGhost(on && _shown == PlayerMode.Pill);
        if (_vm.IsGhost) _vm.StatusMessage = Loc.Get("GhostActive");
        else if (_vm.StatusMessage == Loc.Get("GhostActive")) _vm.StatusMessage = null;
    }

    // ---------- lyrics overlay ----------

    void UpdateOverlay()
    {
        bool show = _vm.LyricsOverlayEnabled && _vm.IsPlaying && _vm.HasLyrics && !string.IsNullOrWhiteSpace(_vm.CurrentLyric);
        if (!show) { _overlay?.Hide(); return; }
        _overlay ??= new LyricsOverlayWindow(_vm, _monitors);
        if (!_overlay.IsVisible)
        {
            var monitors = _monitors.GetMonitors();
            if (monitors.Count == 0) return;
            var monitor = monitors.FirstOrDefault(m => m.Id == _vm.LyricsOverlayMonitorId) ?? MonitorOf(ActiveWindow(), monitors);
            _overlay.PlaceOn(monitor);
            _overlay.Show();
        }
    }

    Window ActiveWindow() => Floating(_shown) ?? _main;

    static MonitorDescriptor MonitorOf(Window w, IReadOnlyList<MonitorDescriptor> monitors)
    {
        var hwnd = new WindowInteropHelper(w).Handle;
        return hwnd == 0 ? monitors.First(m => m.IsPrimary) : WindowPlacementCalculator.MonitorFor(WindowBounds.Get(hwnd), monitors);
    }

    // ---------- hotkeys ----------

    void RegisterHotkeys()
    {
        if (_hotkeys is null) return;
        _hotkeys.UnregisterAll();
        foreach (var row in _vm.HotkeyRows)
        {
            var text = row.Gesture.Trim();
            HotkeyState state;
            if (text.Length == 0) state = HotkeyState.Off;
            else if (!HotkeyGesture.TryParse(text, out var g)) state = HotkeyState.Invalid;
            else state = _hotkeys.Register((int)row.Action + 1, g) switch
            {
                HotkeyRegistration.Registered => HotkeyState.Registered,
                HotkeyRegistration.InUse => HotkeyState.InUse,
                HotkeyRegistration.InvalidKey => HotkeyState.Invalid,
                _ => HotkeyState.Failed,
            };
            if (state is HotkeyState.InUse or HotkeyState.Failed) Log.Warning("Hotkey {Action} ({Gesture}) not registered: {State}", row.Action, text, state);
            _vm.ReportHotkey(row.Action, state);
        }
        _vm.GhostHotkeyReady = _vm.HotkeyRows.Any(r => r.Action == HotkeyAction.ToggleGhost && r.State == HotkeyState.Registered);
        if (_vm.IsGhost && !_vm.GhostHotkeyReady) _vm.IsGhost = false; // never leave a click-through window without its exit key
    }

    void OnHotkey(HotkeyAction action)
    {
        switch (action)
        {
            case HotkeyAction.PlayPause: _vm.PlayPauseCommand.Execute(null); break;
            case HotkeyAction.Next: _vm.NextCommand.Execute(null); break;
            case HotkeyAction.Previous: _vm.PreviousCommand.Execute(null); break;
            case HotkeyAction.VolumeUp: _vm.ChangeVolumeBy(0.05); break;
            case HotkeyAction.VolumeDown: _vm.ChangeVolumeBy(-0.05); break;
            case HotkeyAction.CycleMode: _vm.CycleModeCommand.Execute(null); break;
            case HotkeyAction.ToggleGhost: _vm.ToggleGhostCommand.Execute(null); break;
            case HotkeyAction.SeekBack: _vm.SkipBackCommand.Execute(null); break;
            case HotkeyAction.SeekForward: _vm.SkipForwardCommand.Execute(null); break;
        }
    }

    bool _disposed;

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _hotkeys?.Dispose(); // unregisters every hotkey (spec 9.6)
        _mini?.Close();
        _pill?.Close();
        _overlay?.Close();
    }
}
