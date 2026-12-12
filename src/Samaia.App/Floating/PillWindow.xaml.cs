using System.ComponentModel;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using Samaia.App.Theming;
using Samaia.App.ViewModels;
using Samaia.Core.Models;
using Samaia.Core.Windowing;
using Samaia.Platform.Windows.MultiMonitor;

namespace Samaia.App.Floating;

public partial class PillWindow : Window
{
    const double CollapsedW = 220, CollapsedH = 38, ExpandedW = 360, ExpandedH = 78;

    readonly MainViewModel _vm;
    readonly RenderLoop _loop;
    readonly DispatcherTimer _collapse;
    readonly ScaleTransform[] _bars;
    readonly double[] _barLevel = new double[4];
    bool _expanded;

    public FloatingController Controller { get; }

    public PillWindow(MainViewModel vm, MonitorService monitors)
    {
        _vm = vm;
        DataContext = vm;
        InitializeComponent();
        Controller = new FloatingController(this, vm, PlayerMode.Pill, monitors);
        ContextMenu = Controller.BuildMenu(() => ApplyDock(vm.GetDock(PlayerMode.Pill)));
        _bars = new[] { Bar0, Bar1, Bar2, Bar3 }.Select(b => (ScaleTransform)b.RenderTransform).ToArray();
        _loop = new RenderLoop(this, () => _vm.IsPlaying && !_vm.ReduceMotion);
        _loop.Tick += OnFrame;
        _collapse = new DispatcherTimer(DispatcherPriority.Background, Dispatcher);
        _collapse.Tick += (_, _) => { _collapse.Stop(); SetExpanded(false); };
        vm.PropertyChanged += OnVmChanged;
        ApplyDock(vm.GetDock(PlayerMode.Pill));
    }

    void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MainViewModel.IsPlaying) or nameof(MainViewModel.ReduceMotion) or nameof(MainViewModel.LowPowerRendering):
                _loop.LowPower = _vm.LowPowerRendering;
                _loop.Refresh();
                if (!_loop.IsRunning) foreach (var b in _bars) b.ScaleY = 0.25;
                break;
            case nameof(MainViewModel.IsGhost):
                Opacity = _vm.IsGhost ? 0.6 : 1.0;
                if (_vm.IsGhost) SetExpanded(false);
                break;
            case nameof(MainViewModel.NowTitle):
                Dispatcher.BeginInvoke(UpdateMarquee, DispatcherPriority.Loaded);
                break;
        }
    }

    /// <summary>The pill hugs the docked edge so expansion grows away from it.</summary>
    public void ApplyDock(DockPosition dock)
    {
        Pill.VerticalAlignment = dock is DockPosition.BottomLeft or DockPosition.BottomRight ? VerticalAlignment.Bottom : VerticalAlignment.Top;
        Pill.HorizontalAlignment = dock switch
        {
            DockPosition.TopLeft or DockPosition.BottomLeft => HorizontalAlignment.Left,
            DockPosition.TopRight or DockPosition.BottomRight => HorizontalAlignment.Right,
            _ => HorizontalAlignment.Center,
        };
        Pill.Margin = new Thickness(4);
    }

    void OnFrame(double t)
    {
        double level = Math.Min(1.0, _vm.OutputLevel * 3.0);
        for (int i = 0; i < _bars.Length; i++)
        {
            // Each bar wobbles at its own rate around the shared level; smoothed to avoid jitter.
            double target = 0.2 + 0.8 * level * (0.65 + 0.35 * Math.Sin(t * (5.0 + i * 1.7) + i));
            _barLevel[i] += (target - _barLevel[i]) * 0.3;
            _bars[i].ScaleY = _barLevel[i];
        }
    }

    // ---------- hover expand / collapse ----------

    static readonly IEasingFunction Ease = new CubicEase { EasingMode = EasingMode.EaseOut };

    void Pill_MouseEnter(object sender, MouseEventArgs e)
    {
        _collapse.Stop();
        if (!_vm.IsGhost) SetExpanded(true);
    }

    void Pill_MouseLeave(object sender, MouseEventArgs e)
    {
        if (Mouse.LeftButton == MouseButtonState.Pressed) return; // scrubbing / dragging
        _collapse.Interval = TimeSpan.FromMilliseconds(Math.Max(0, _vm.PillCollapseDelayMs));
        _collapse.Stop();
        _collapse.Start();
    }

    void SetExpanded(bool expanded)
    {
        if (_expanded == expanded) return;
        _expanded = expanded;
        var d = TimeSpan.FromMilliseconds(_vm.ReduceMotion ? 0 : expanded ? 220 : 180);
        Pill.BeginAnimation(WidthProperty, new DoubleAnimation(expanded ? ExpandedW : CollapsedW, d) { EasingFunction = Ease });
        Pill.BeginAnimation(HeightProperty, new DoubleAnimation(expanded ? ExpandedH : CollapsedH, d) { EasingFunction = Ease });
        Controls.BeginAnimation(OpacityProperty, new DoubleAnimation(expanded ? 1 : 0, d) { EasingFunction = Ease });
        Controls.IsHitTestVisible = expanded;
        Pill.CornerRadius = new CornerRadius(expanded ? 18 : 19);
    }

    void Pill_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2) { _vm.Mode = PlayerMode.Full; return; }
        try { DragMove(); } catch (InvalidOperationException) { return; }
        Controller.SnapAndSave();
    }

    void Pill_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (!_vm.WheelAdjustsVolume) return;
        _vm.ChangeVolumeBy(e.Delta > 0 ? 0.05 : -0.05);
        e.Handled = true;
    }

    void Scrub_DragStarted(object sender, DragStartedEventArgs e) => _vm.IsUserSeeking = true;
    void Scrub_DragCompleted(object sender, DragCompletedEventArgs e) => _vm.CommitSeek();

    // ---------- marquee title ----------

    void TitleClip_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateMarquee();

    void UpdateMarquee()
    {
        Marquee.BeginAnimation(TranslateTransform.XProperty, null);
        Marquee.X = 0;
        double overflow = TitleText.ActualWidth - TitleClip.ActualWidth;
        if (overflow <= 2 || _vm.ReduceMotion) return;
        // Pause, glide to the end, pause, glide back — slow enough to read, forever while visible.
        double travel = overflow / 30.0; // 30 DIP/s
        var a = new DoubleAnimationUsingKeyFrames { RepeatBehavior = RepeatBehavior.Forever };
        a.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(1.5))));
        a.KeyFrames.Add(new LinearDoubleKeyFrame(-overflow, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(1.5 + travel))));
        a.KeyFrames.Add(new LinearDoubleKeyFrame(-overflow, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(3.0 + travel))));
        a.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(3.0 + 2 * travel))));
        Marquee.BeginAnimation(TranslateTransform.XProperty, a);
    }

    public void AnimateIn()
    {
        var d = TimeSpan.FromMilliseconds(_vm.ReduceMotion ? 0 : 240);
        Pill.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, d) { EasingFunction = Ease });
        var grow = new DoubleAnimation(0.85, 1, d) { EasingFunction = Ease };
        PillScale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
        PillScale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
        UpdateMarquee();
    }
}
