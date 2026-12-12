using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using Samaia.App.ViewModels;
using Samaia.Core.Models;
using Samaia.Core.Windowing;
using Samaia.Platform.Windows.MultiMonitor;
using Samaia.Platform.Windows.Windowing;
using Serilog;

namespace Samaia.App.Floating;

/// <summary>
/// Shared behaviour of the floating windows (spec 9.1–9.5): layered + non-activating styles, Ghost click-through,
/// placement restore with off-screen recovery, docking presets, magnetic snapping, monitor picker, and re-validation
/// after display/DPI/work-area changes. Positions are handled in physical pixels via the stable monitor identity.
/// </summary>
public sealed class FloatingController
{
    const double SnapThresholdDip = 24;

    readonly Window _w;
    readonly MainViewModel _vm;
    readonly PlayerMode _mode;
    readonly MonitorService _monitors;
    readonly DispatcherTimer _revalidate;
    nint _hwnd;

    public FloatingController(Window window, MainViewModel vm, PlayerMode mode, MonitorService monitors)
    {
        _w = window;
        _vm = vm;
        _mode = mode;
        _monitors = monitors;
        _revalidate = new DispatcherTimer(TimeSpan.FromMilliseconds(500), DispatcherPriority.Background, (_, _) => { _revalidate!.Stop(); EnsureVisible(); }, window.Dispatcher);
        _revalidate.Stop();
        window.SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(window).Handle;
            WindowStyles.SetNoActivate(_hwnd, true); // never take focus from the game / app in front (spec 9.4)
            HwndSource.FromHwnd(_hwnd)?.AddHook(WndProc);
        };
        window.Topmost = vm.AlwaysOnTop;
    }

    public nint Handle => _hwnd;

    public void EnsureHandle()
    {
        if (_hwnd == 0) new WindowInteropHelper(_w).EnsureHandle();
    }

    /// <summary>Restores the saved placement or docks at the saved preset on the primary monitor.</summary>
    public void PlaceInitial()
    {
        EnsureHandle();
        var monitors = _monitors.GetMonitors();
        if (monitors.Count == 0) return;
        var (_, r) = WindowPlacementCalculator.Restore(_vm.GetPlacement(_mode), monitors, _w.Width, _w.Height, _vm.GetDock(_mode), _vm.FloatingMarginDip);
        WindowBounds.MoveTo(_hwnd, r.X, r.Y);
    }

    public void Dock(DockPosition dock, MonitorDescriptor? monitor = null)
    {
        EnsureHandle();
        var monitors = _monitors.GetMonitors();
        if (monitors.Count == 0) return;
        var mon = monitor ?? WindowPlacementCalculator.MonitorFor(WindowBounds.Get(_hwnd), monitors);
        var r = WindowPlacementCalculator.Dock(dock, mon, _w.Width, _w.Height, _vm.FloatingMarginDip);
        WindowBounds.MoveTo(_hwnd, r.X, r.Y);
        _vm.SavePlacement(_mode, new SavedPlacement(mon.Id, r, _w.Width, _w.Height), dock);
    }

    public void MoveToMonitor(MonitorDescriptor monitor) => Dock(_vm.GetDock(_mode), monitor);

    public IReadOnlyList<MonitorDescriptor> Monitors() => _monitors.GetMonitors();

    /// <summary>Called after a drag: snaps to nearby work-area edges and remembers the spot.</summary>
    public void SnapAndSave()
    {
        var monitors = _monitors.GetMonitors();
        if (monitors.Count == 0 || _hwnd == 0) return;
        var r = WindowBounds.Get(_hwnd);
        var mon = WindowPlacementCalculator.MonitorFor(r, monitors);
        int threshold = (int)Math.Round(SnapThresholdDip * mon.Scale), margin = (int)Math.Round(_vm.FloatingMarginDip * mon.Scale);
        var snapped = WindowPlacementCalculator.Clamp(WindowPlacementCalculator.Snap(r, mon.WorkArea, threshold, margin), mon.WorkArea);
        if (snapped != r) WindowBounds.MoveTo(_hwnd, snapped.X, snapped.Y);
        _vm.SavePlacement(_mode, new SavedPlacement(mon.Id, snapped, _w.Width, _w.Height));
    }

    /// <summary>Off-screen recovery after monitor/resolution/taskbar changes.</summary>
    public void EnsureVisible()
    {
        if (_hwnd == 0) return;
        var monitors = _monitors.GetMonitors();
        if (monitors.Count == 0) return;
        var r = WindowBounds.Get(_hwnd);
        var current = new SavedPlacement(WindowPlacementCalculator.MonitorFor(r, monitors).Id, r, _w.Width, _w.Height);
        var (mon, fixedRect) = WindowPlacementCalculator.Restore(current, monitors, _w.Width, _w.Height, _vm.GetDock(_mode), _vm.FloatingMarginDip);
        if (fixedRect.X == r.X && fixedRect.Y == r.Y) return;
        Log.Information("{Mode} window moved back on screen: {From} → {To} on {Monitor}", _mode, r, fixedRect, mon.Name);
        WindowBounds.MoveTo(_hwnd, fixedRect.X, fixedRect.Y);
        _vm.SavePlacement(_mode, new SavedPlacement(mon.Id, fixedRect, _w.Width, _w.Height));
    }

    public void SetGhost(bool on)
    {
        EnsureHandle();
        WindowStyles.SetClickThrough(_hwnd, on);
    }

    nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == WindowBounds.MessageDisplayChange || msg == WindowBounds.MessageDpiChanged
            || (msg == WindowBounds.MessageSettingChange && wParam == WindowBounds.WorkAreaChanged))
        {
            _revalidate.Stop(); // debounce: displays report several changes in a row
            _revalidate.Start();
        }
        return 0;
    }

    /// <summary>Context menu shared by the floating windows: modes, docking, monitor picker, pin, Ghost, lyrics line, exit.</summary>
    public ContextMenu BuildMenu(Action? extra = null)
    {
        var menu = new ContextMenu();
        menu.Opened += (_, _) => Fill(menu, extra);
        menu.Items.Add(new MenuItem()); // placeholder so the menu opens; replaced on Opened
        return menu;
    }

    void Fill(ContextMenu menu, Action? extra)
    {
        menu.Items.Clear();
        menu.FlowDirection = _vm.FlowDirection;
        menu.Items.Add(Item("S.FullPlayer", () => _vm.Mode = PlayerMode.Full));
        menu.Items.Add(Item(_mode == PlayerMode.Mini ? "S.Pill" : "S.MiniPlayer", () => _vm.Mode = _mode == PlayerMode.Mini ? PlayerMode.Pill : PlayerMode.Mini));
        menu.Items.Add(new Separator());
        var dock = Item("S.Dock", null);
        foreach (var d in MainViewModel.DockPositions)
        {
            var di = Item("S.Dock." + d, () => Dock(d));
            di.IsCheckable = true;
            di.IsChecked = _vm.GetDock(_mode) == d;
            dock.Items.Add(di);
        }
        menu.Items.Add(dock);
        var monitorsItem = Item("S.MoveToMonitor", null);
        foreach (var m in _monitors.GetMonitors())
        {
            var mi = new MenuItem { Header = m.IsPrimary ? $"{m.Name} ★" : m.Name };
            var target = m;
            mi.Click += (_, _) => MoveToMonitor(target);
            monitorsItem.Items.Add(mi);
        }
        menu.Items.Add(monitorsItem);
        if (_mode == PlayerMode.Mini)
        {
            var size = Item("S.Size", null);
            foreach (var s in Enum.GetValues<MiniPlayerSize>())
            {
                var si = Item("S.Size." + s, () => { _vm.SetMiniSize(s); extra?.Invoke(); });
                si.IsCheckable = true;
                si.IsChecked = _vm.MiniSize == s;
                size.Items.Add(si);
            }
            menu.Items.Add(size);
        }
        var top = Item("S.AlwaysOnTop", () => _vm.AlwaysOnTop = !_vm.AlwaysOnTop);
        top.IsCheckable = true; top.IsChecked = _vm.AlwaysOnTop;
        menu.Items.Add(top);
        var ghost = Item("S.Ghost", () => _vm.ToggleGhostCommand.Execute(null));
        ghost.IsCheckable = true; ghost.IsChecked = _vm.IsGhost;
        var ghostKey = _vm.HotkeyRows.FirstOrDefault(r => r.Action == HotkeyAction.ToggleGhost)?.Gesture;
        if (!string.IsNullOrEmpty(ghostKey)) ghost.InputGestureText = ghostKey;
        menu.Items.Add(ghost);
        var lyrics = Item("S.LyricsOverlay", () => _vm.LyricsOverlayEnabled = !_vm.LyricsOverlayEnabled);
        lyrics.IsCheckable = true; lyrics.IsChecked = _vm.LyricsOverlayEnabled;
        menu.Items.Add(lyrics);
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("S.Close", () => _vm.CloseFloatingCommand.Execute(null)));
    }

    static MenuItem Item(string key, Action? click)
    {
        var mi = new MenuItem();
        mi.SetResourceReference(HeaderedItemsControl.HeaderProperty, key);
        if (click is not null) mi.Click += (_, _) => click();
        return mi;
    }
}
