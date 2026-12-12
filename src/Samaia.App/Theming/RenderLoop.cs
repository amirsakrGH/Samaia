using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace Samaia.App.Theming;

/// <summary>
/// Frame clock for app-owned animation (starfield, glow, mini-wave). Runs only while its window is visible, not minimized,
/// and at least one consumer wants frames (spec 6.7). 60 FPS uses CompositionTarget.Rendering; Low-Power uses a 30 FPS
/// dispatcher timer so WPF is not asked to compose a frame on every vsync.
/// </summary>
public sealed class RenderLoop
{
    readonly Window _window;
    readonly Stopwatch _clock = Stopwatch.StartNew();
    readonly DispatcherTimer _lowPowerTimer;
    readonly Func<bool> _wanted;
    bool _running, _lowPower;
    TimeSpan _lastRenderingTime;

    /// <summary>Elapsed time since the loop was created; consumers derive motion from it (frame-rate independent).</summary>
    public event Action<double>? Tick;

    public RenderLoop(Window window, Func<bool> wanted)
    {
        _window = window;
        _wanted = wanted;
        _lowPowerTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(33), DispatcherPriority.Render, (_, _) => Raise(), window.Dispatcher);
        _lowPowerTimer.Stop();
        window.IsVisibleChanged += (_, _) => Refresh();
        window.StateChanged += (_, _) => Refresh();
        window.Closed += (_, _) => Stop();
    }

    public bool IsRunning => _running;

    public bool LowPower
    {
        get => _lowPower;
        set { if (_lowPower == value) return; _lowPower = value; if (_running) { Stop(); Refresh(); } }
    }

    /// <summary>Re-evaluates whether frames are needed; call when a consumer's enabled state changes.</summary>
    public void Refresh()
    {
        bool run = _window.IsVisible && _window.WindowState != WindowState.Minimized && _wanted();
        if (run == _running) return;
        if (run) Start(); else Stop();
    }

    void Start()
    {
        _running = true;
        if (_lowPower) _lowPowerTimer.Start();
        else CompositionTarget.Rendering += OnRendering;
    }

    void Stop()
    {
        if (!_running) return;
        _running = false;
        _lowPowerTimer.Stop();
        CompositionTarget.Rendering -= OnRendering;
    }

    void OnRendering(object? sender, EventArgs e)
    {
        // Rendering can fire more than once per frame; only advance once per composed frame.
        if (e is RenderingEventArgs r && r.RenderingTime == _lastRenderingTime) return;
        if (e is RenderingEventArgs r2) _lastRenderingTime = r2.RenderingTime;
        Raise();
    }

    void Raise() => Tick?.Invoke(_clock.Elapsed.TotalSeconds);
}
