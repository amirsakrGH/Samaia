using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Samaia.App.Localization;
using Samaia.App.Theming;
using Samaia.App.ViewModels;
using Samaia.Core.Input;
using Samaia.Core.Lyrics;
using Samaia.Core.Models;
using Track = Samaia.Core.Models.Track;

namespace Samaia.App;

public partial class MainWindow : Window, IThemedWindow
{
    readonly MainViewModel _vm;
    readonly RenderLoop _loop;
    bool _nativeBackdrop;
    double _glow;

    public MainWindow(MainViewModel vm)
    {
        _vm = vm;
        DataContext = vm;
        InitializeComponent();
        _loop = new RenderLoop(this, () => StarsAnimated || GlowActive);
        _loop.Tick += OnFrame;
        vm.PropertyChanged += OnVmChanged;
        ThemeManager.Changed += (_, _) => { UpdateLayers(); UpdateGlowBrush(); };
        SourceInitialized += (_, _) => ThemeManager.ApplyToWindow(this);
        StateChanged += (_, _) => OnStateChanged();
        Loaded += (_, _) => { UpdateLayers(); UpdateGlowBrush(); UpdateLibraryLayout(); PlayLaunchAnimation(); };
        Body.Opacity = 0; // revealed by the launch animation
        Closing += (_, _) => ExitPresentation(animate: false); // the saved window placement must be the normal one
    }

    bool StarsVisible => _vm.StarfieldEnabled && ThemeManager.Current != AppTheme.Light;
    // Stars drift only while audio plays: an idle window must not compose frames (spec 13.1, idle CPU < 0.5 %).
    bool StarsAnimated => StarsVisible && _vm.IsPlaying && !_vm.ReduceMotion;
    bool GlowActive => _vm.AmbientGlowEnabled && _vm.IsPlaying && !_vm.ReduceMotion;

    // ---------- theme layers ----------

    public void OnBackdropChanged(bool nativeBackdrop)
    {
        _nativeBackdrop = nativeBackdrop;
        // With the frame extended (Glass), DWM draws its own caption buttons; use those rather than overlapping them.
        if (System.Windows.Shell.WindowChrome.GetWindowChrome(this) is { } chrome) chrome.UseAeroCaptionButtons = nativeBackdrop;
        CaptionButtons.Visibility = nativeBackdrop ? Visibility.Hidden : Visibility.Visible;
        UpdateLayers();
    }

    void UpdateLayers()
    {
        var theme = ThemeManager.Current;
        bool glass = theme == AppTheme.Glass;
        FallbackLayer.Visibility = glass && !_nativeBackdrop ? Visibility.Visible : Visibility.Collapsed;
        TintLayer.Visibility = glass ? Visibility.Visible : Visibility.Collapsed;
        CoverLayer.Visibility = _vm.CoverBlendEnabled && _vm.Artwork is not null ? Visibility.Visible : Visibility.Collapsed;
        MotifLayer.Visibility = theme == AppTheme.Recitation ? Visibility.Visible : Visibility.Collapsed;
        Stars.Visibility = StarsVisible ? Visibility.Visible : Visibility.Collapsed;
        Stars.Speed = theme == AppTheme.Recitation ? 0.45 : 1.0;
        if (glass) _vm.BackdropInfo = Loc.Get(_nativeBackdrop ? "Msg.BackdropNative" : "Msg.BackdropFallback");
        else _vm.BackdropInfo = null;
        _loop.LowPower = _vm.LowPowerRendering;
        _loop.Refresh();
        if (!GlowActive) ResetGlow();
    }

    void UpdateGlowBrush()
    {
        var accent = (TryFindResource("Brush.Accent") as SolidColorBrush)?.Color ?? Colors.SteelBlue;
        var halo = new RadialGradientBrush(
            [new GradientStop(Color.FromArgb(0xA0, accent.R, accent.G, accent.B), 0.35), new GradientStop(Color.FromArgb(0, accent.R, accent.G, accent.B), 1.0)]);
        halo.Freeze();
        GlowHalo.Fill = halo;
    }

    void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MainViewModel.StarfieldEnabled) or nameof(MainViewModel.CoverBlendEnabled) or nameof(MainViewModel.AmbientGlowEnabled)
                or nameof(MainViewModel.ReduceMotion) or nameof(MainViewModel.LowPowerRendering) or nameof(MainViewModel.Artwork):
                UpdateLayers();
                break;
            case nameof(MainViewModel.LibraryPinned) or nameof(MainViewModel.IsLibraryOpen):
                UpdateLibraryLayout();
                break;
            case nameof(MainViewModel.UpdateVersion) when _vm.UpdateVersion is not null:
                Animate(UpdateToast, OpacityProperty, 1, Ms(260), from: 0);
                Animate(ToastShift, TranslateTransform.YProperty, 0, Ms(320), from: -14);
                break;
            case nameof(MainViewModel.HasLyrics):
                if (InPresentation) UpdateStageLayout();
                break;
            case nameof(MainViewModel.Mode):
                if (_vm.Mode != PlayerMode.Full && InPresentation) ExitPresentation();
                break;
            case nameof(MainViewModel.IsPlaying):
                if (InPresentation) ShowStageBar(); // paused keeps the controls up; playing starts the hide countdown
                AnimatePlayGlyph(_vm.IsPlaying);
                _loop.Refresh();
                if (!GlowActive) ResetGlow();
                break;
            case nameof(MainViewModel.IsQueueOpen):
                AnimateDrawer(_vm.IsQueueOpen);
                break;
            case nameof(MainViewModel.ArtAccent):
                ThemeManager.SetArtAccent(_vm.ArtAccent);
                UpdateGlowBrush();
                break;
        }
    }

    // ---------- frame loop: starfield + audio-reactive glow ----------

    void OnFrame(double seconds)
    {
        if (StarsAnimated) Stars.Advance(seconds);
        if (GlowActive)
        {
            // Fast attack, slow release; the level is a lock-free read of the engine's last-callback RMS.
            double target = Math.Min(1.0, _vm.OutputLevel * 3.2);
            _glow += (target - _glow) * (target > _glow ? 0.35 : 0.06);
            GlowHalo.Opacity = 0.18 + 0.62 * _glow;
            GlowScale.ScaleX = GlowScale.ScaleY = 0.92 + 0.14 * _glow;
            ProgressGlow.Opacity = 0.15 + 0.7 * _glow;
        }
    }

    void ResetGlow()
    {
        _glow = 0;
        GlowHalo.Opacity = 0;
        ProgressGlow.Opacity = 0;
    }

    // ---------- animations (spec 6.6) ----------

    static readonly IEasingFunction EaseOut = new CubicEase { EasingMode = EasingMode.EaseOut };

    TimeSpan Ms(double ms) => TimeSpan.FromMilliseconds(_vm.ReduceMotion ? 0 : ms);

    static void Animate(IAnimatable target, DependencyProperty dp, double to, TimeSpan duration, TimeSpan begin = default, double? from = null)
    {
        var a = new DoubleAnimation { To = to, Duration = duration, BeginTime = begin, EasingFunction = EaseOut };
        if (from is { } f) a.From = f;
        target.BeginAnimation(dp, a);
    }

    /// <summary>Launch: scale 0.92→1, small upward glide and fade (~320 ms), cover art and transport staggered.</summary>
    void PlayLaunchAnimation()
    {
        if (_vm.ReduceMotion) { Body.Opacity = 1; return; }
        Animate(Body, OpacityProperty, 1, Ms(320), from: 0);
        Animate(ContentScale, ScaleTransform.ScaleXProperty, 1, Ms(340), from: 0.92);
        Animate(ContentScale, ScaleTransform.ScaleYProperty, 1, Ms(340), from: 0.92);
        Animate(ContentShift, TranslateTransform.YProperty, 0, Ms(340), from: 14);
        Animate(NowShift, TranslateTransform.YProperty, 0, Ms(360), Ms(70), from: 18);
        Animate(TransportShift, TranslateTransform.YProperty, 0, Ms(360), Ms(130), from: 22);
    }

    /// <summary>Close/hide: short reverse fade-and-shrink. Bounded, so shutdown is never held up.</summary>
    public Task PlayExitAnimationAsync()
    {
        if (_vm.ReduceMotion || !IsVisible || WindowState == WindowState.Minimized) return Task.CompletedTask;
        var tcs = new TaskCompletionSource();
        var fade = new DoubleAnimation(0, Ms(170)) { EasingFunction = EaseOut };
        fade.Completed += (_, _) => tcs.TrySetResult();
        Body.BeginAnimation(OpacityProperty, fade);
        Animate(ContentScale, ScaleTransform.ScaleXProperty, 0.96, Ms(170));
        Animate(ContentScale, ScaleTransform.ScaleYProperty, 0.96, Ms(170));
        return tcs.Task.WaitAsync(TimeSpan.FromMilliseconds(400));
    }

    /// <summary>Restores the content after an exit animation (used when the window is shown again after a mode switch).</summary>
    public void PlayEnterAnimation()
    {
        Body.BeginAnimation(OpacityProperty, null);
        Body.Opacity = 1;
        if (_vm.ReduceMotion) { ContentScale.BeginAnimation(ScaleTransform.ScaleXProperty, null); ContentScale.BeginAnimation(ScaleTransform.ScaleYProperty, null); ContentScale.ScaleX = ContentScale.ScaleY = 1; return; }
        Animate(Body, OpacityProperty, 1, Ms(240), from: 0);
        Animate(ContentScale, ScaleTransform.ScaleXProperty, 1, Ms(260), from: 0.94);
        Animate(ContentScale, ScaleTransform.ScaleYProperty, 1, Ms(260), from: 0.94);
    }

    void AnimatePlayGlyph(bool playing)
    {
        var d = Ms(180);
        Animate(PlayGlyph, OpacityProperty, playing ? 0 : 1, d);
        Animate(PauseGlyph, OpacityProperty, playing ? 1 : 0, d);
        Animate(PlayGlyphScale, ScaleTransform.ScaleXProperty, playing ? 0.6 : 1, d);
        Animate(PlayGlyphScale, ScaleTransform.ScaleYProperty, playing ? 0.6 : 1, d);
        Animate(PauseGlyphScale, ScaleTransform.ScaleXProperty, playing ? 1 : 0.6, d);
        Animate(PauseGlyphScale, ScaleTransform.ScaleYProperty, playing ? 1 : 0.6, d);
    }

    void AnimateDrawer(bool open)
    {
        double hidden = QueueDrawer.Width + 24;
        if (open)
        {
            QueueDrawer.Visibility = Visibility.Visible;
            Animate(DrawerShift, TranslateTransform.XProperty, 0, Ms(260), from: hidden);
            Animate(QueueDrawer, OpacityProperty, 1, Ms(200), from: 0);
            QueueList.Focus();
            return;
        }
        var slide = new DoubleAnimation(hidden, Ms(200)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn } };
        slide.Completed += (_, _) => { if (!_vm.IsQueueOpen) QueueDrawer.Visibility = Visibility.Collapsed; };
        DrawerShift.BeginAnimation(TranslateTransform.XProperty, slide);
        Animate(QueueDrawer, OpacityProperty, 0, Ms(200));
    }

    // ---------- caption buttons / maximize handling ----------

    void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    void Maximize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    void Close_Click(object sender, RoutedEventArgs e) => Close();

    void OnStateChanged()
    {
        // A WindowChrome window overhangs the monitor by its resize frame when maximized; pad it back in.
        double frame = SystemParameters.WindowResizeBorderThickness.Left + 4;
        Frame.Margin = WindowState == WindowState.Maximized ? new Thickness(frame) : new Thickness(0);
        MaxIcon.Data = (Geometry)FindResource(WindowState == WindowState.Maximized ? "Icon.Restore" : "Icon.Maximize");
    }

    // ---------- hotkey capture ----------

    void HotkeyLabel_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is TextBlock t && t.DataContext is HotkeyRow row) t.SetResourceReference(TextBlock.TextProperty, row.LabelKey);
    }

    void HotkeyBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not TextBox { Tag: HotkeyRow row }) return;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.Tab) return; // keep keyboard navigation
        e.Handled = true;
        if (key is Key.Back or Key.Delete) { row.Gesture = ""; return; }
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.Escape) return;
        var mods = HotkeyModifiers.None;
        var m = Keyboard.Modifiers;
        if (m.HasFlag(ModifierKeys.Control)) mods |= HotkeyModifiers.Ctrl;
        if (m.HasFlag(ModifierKeys.Alt)) mods |= HotkeyModifiers.Alt;
        if (m.HasFlag(ModifierKeys.Shift)) mods |= HotkeyModifiers.Shift;
        if (m.HasFlag(ModifierKeys.Windows)) mods |= HotkeyModifiers.Win;
        row.Gesture = new HotkeyGesture(mods, key.ToString()).ToString();
    }

    // ---------- existing interactions ----------

    void LibraryList_MouseDoubleClick(object sender, MouseButtonEventArgs e) => _vm.PlayTrackCommand.Execute(LibraryList.SelectedItem as Track);

    void LibraryList_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        _vm.PlayTrackCommand.Execute(LibraryList.SelectedItem as Track);
        e.Handled = true;
    }

    void QueueList_MouseDoubleClick(object sender, MouseButtonEventArgs e) => _vm.PlayQueueItemCommand.Execute(QueueList.SelectedItem as QueueRow);

    void QueueList_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { _vm.IsQueueOpen = false; e.Handled = true; return; }
        if (QueueList.SelectedItem is not QueueRow row) return;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        bool alt = Keyboard.Modifiers.HasFlag(ModifierKeys.Alt);
        if (key == Key.Enter) _vm.PlayQueueItemCommand.Execute(row);
        else if (key == Key.Delete) _vm.RemoveQueueItemCommand.Execute(row);
        else if (alt && key == Key.Up) _vm.MoveQueueItemUpCommand.Execute(row);
        else if (alt && key == Key.Down) _vm.MoveQueueItemDownCommand.Execute(row);
        else return;
        e.Handled = true;
    }

    void HistoryList_MouseDoubleClick(object sender, MouseButtonEventArgs e) =>
        _vm.PlayHistoryCommand.Execute(HistoryList.SelectedItem as Samaia.Core.Persistence.HistoryEntry);

    void LyricsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (LyricsList.SelectedItem is { } item) LyricsList.ScrollIntoView(item);
    }

    void LyricsList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if ((e.OriginalSource as FrameworkElement)?.DataContext is LyricLine line) _vm.Player.Seek(line.Time);
    }

    void SeekSlider_DragStarted(object sender, DragStartedEventArgs e) => _vm.IsUserSeeking = true;
    void SeekSlider_DragCompleted(object sender, DragCompletedEventArgs e) => _vm.CommitSeek();

    void SpeedText_Reset(object sender, MouseButtonEventArgs e) => _vm.Speed = 1.0;

    GridLength _nowWidth = new(370);

    /// <summary>Pinned/open: library beside now-playing (as designed). Otherwise now-playing takes the middle with a larger cover.</summary>
    void UpdateLibraryLayout()
    {
        bool show = _vm.LibraryPinned || _vm.IsLibraryOpen;
        if (show == (LibraryCard.Visibility == Visibility.Visible)) return;
        LibraryCard.Visibility = LibrarySplitter.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (show)
        {
            LibraryColumn.MinWidth = 440;
            LibraryColumn.Width = new GridLength(1, GridUnitType.Star);
            SplitterColumn.Width = new GridLength(12);
            NowColumn.Width = _nowWidth;
            NowColumn.MinWidth = 280;
            NowPanel.MaxWidth = double.PositiveInfinity;
            CoverBox.LayoutTransform = Transform.Identity;
        }
        else
        {
            _nowWidth = NowColumn.Width; // keeps a width the user dragged with the splitter
            LibraryColumn.MinWidth = 0;
            LibraryColumn.Width = new GridLength(0);
            SplitterColumn.Width = new GridLength(0);
            NowColumn.MinWidth = 0;
            NowColumn.Width = new GridLength(1, GridUnitType.Star);
            NowPanel.MaxWidth = 520;
            CoverBox.LayoutTransform = new ScaleTransform(1.35, 1.35);
        }
    }

    /// <summary>Below this transport width the side groups no longer fit: tool buttons drop their labels (tooltips stay).</summary>
    const double CompactTransportWidth = 1300;

    void TransportCard_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        bool compact = e.NewSize.Width < CompactTransportWidth;
        var label = compact ? Visibility.Collapsed : Visibility.Visible;
        BookmarkLabel.Visibility = EqLabel.Visibility = SleepLabel.Visibility = SpeedLabel.Visibility = label;
        SpeedSlider.Width = compact ? 70 : 90;
        VolumeSlider.Width = compact ? 80 : 100;
    }

    async void Window_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] paths && paths.Length > 0) await _vm.DropAsync(paths);
    }

    /// <summary>Space toggles playback, Ctrl+F focuses search — except while typing in a text field.</summary>
    void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F11 && Keyboard.Modifiers == ModifierKeys.None) { TogglePresentation(); e.Handled = true; return; }
        if (InPresentation)
        {
            if (e.Key == Key.Escape) { ExitPresentation(); e.Handled = true; return; }
            ShowStageBar();
        }
        if (Keyboard.FocusedElement is TextBox) return;
        if (e.Key == Key.Space && Keyboard.Modifiers == ModifierKeys.None) { _vm.PlayPauseCommand.Execute(null); e.Handled = true; }
        else if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control) { SearchBox.Focus(); e.Handled = true; }
    }

    // ---------- presentation mode (F11) ----------

    /// <summary>Full-screen presentation: its bounds must never be remembered as the window's normal placement.</summary>
    public bool InPresentation => Stage.Visibility == Visibility.Visible;
    WindowState _stageRestoreState;
    Samaia.Core.Windowing.PixelRect _stageRestoreBounds;
    readonly System.Windows.Threading.DispatcherTimer _stageIdle = new() { Interval = TimeSpan.FromSeconds(3) };
    Point _lastStageMouse;
    bool _stageBarShown;
    ScrollViewer? _stageScroller;

    void Presentation_Click(object sender, RoutedEventArgs e) => EnterPresentation();
    void ExitPresentation_Click(object sender, RoutedEventArgs e) => ExitPresentation();
    void TogglePresentation() { if (InPresentation) ExitPresentation(); else EnterPresentation(); }

    void EnterPresentation()
    {
        if (InPresentation) return;
        _vm.IsQueueOpen = false;
        SettingsToggle.IsChecked = EqToggle.IsChecked = SleepToggle.IsChecked = false; // popups are separate windows
        // Full screen = the whole monitor, taskbar included (maximized would stop at the work area).
        _stageRestoreState = WindowState;
        if (WindowState != WindowState.Normal) WindowState = WindowState.Normal;
        var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        _stageRestoreBounds = Samaia.Platform.Windows.Windowing.WindowBounds.Get(hwnd);
        var monitor = Samaia.Core.Windowing.WindowPlacementCalculator.MonitorFor(_stageRestoreBounds, new Samaia.Platform.Windows.MultiMonitor.MonitorService().GetMonitors());
        if (System.Windows.Shell.WindowChrome.GetWindowChrome(this) is { } chrome) { chrome.CaptionHeight = 0; chrome.ResizeBorderThickness = new Thickness(0); }
        Samaia.Platform.Windows.Windowing.WindowBounds.Set(hwnd, monitor.Bounds);
        Body.Visibility = Visibility.Collapsed;
        Stage.Visibility = Visibility.Visible;
        Animate(Stage, OpacityProperty, 1, Ms(280), from: 0);
        _stageIdle.Tick -= StageIdle_Tick;
        _stageIdle.Tick += StageIdle_Tick;
        _stageBarShown = false;
        ShowStageBar();
        Stage.Focus();
        Dispatcher.BeginInvoke(() => { UpdateStageLayout(); CenterStageLyric(instant: true); }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    void ExitPresentation() => ExitPresentation(animate: true);

    void ExitPresentation(bool animate)
    {
        if (!InPresentation) return;
        _stageIdle.Stop();
        Stage.Cursor = null;
        Stage.Visibility = Visibility.Collapsed;
        Body.Visibility = Visibility.Visible;
        if (System.Windows.Shell.WindowChrome.GetWindowChrome(this) is { } chrome) { chrome.CaptionHeight = 44; chrome.ResizeBorderThickness = new Thickness(6); }
        Samaia.Platform.Windows.Windowing.WindowBounds.Set(new System.Windows.Interop.WindowInteropHelper(this).Handle, _stageRestoreBounds);
        if (_stageRestoreState == WindowState.Maximized) WindowState = WindowState.Maximized;
        if (animate) PlayEnterAnimation();
    }

    void Stage_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateStageLayout();

    /// <summary>Cover beside the lyrics, or alone in the middle (and larger) when the track has none.</summary>
    void UpdateStageLayout()
    {
        bool lyrics = _vm.HasLyrics;
        StageLyricsColumn.Width = lyrics ? new GridLength(1.2, GridUnitType.Star) : new GridLength(0);
        StageNow.Margin = lyrics ? new Thickness(0, 0, 24, 0) : new Thickness(0);
        double width = Stage.ActualWidth - 112, height = Stage.ActualHeight - 176;
        double side = Math.Clamp(Math.Min(height - 130, lyrics ? width / 2.2 - 24 : width), 180, 560);
        StageCover.Width = StageCover.Height = side;
        // Half a viewport of space before the first and after the last line lets every line reach the middle. It goes on the
        // items inside the scroller: the theme applies ListBox.Padding outside it, which shrank the viewport to one line.
        if (FindChild<ItemsPresenter>(StageLyrics) is { } items)
        {
            double pad = Math.Max(0, StageLyrics.ActualHeight / 2 - 30);
            items.Margin = new Thickness(0, pad, 0, pad);
        }
    }

    void Stage_MouseMove(object sender, MouseEventArgs e)
    {
        var p = e.GetPosition(Stage);
        if (p == _lastStageMouse) return; // WPF repeats MouseMove when content changes under a still cursor
        _lastStageMouse = p;
        ShowStageBar();
    }

    void ShowStageBar()
    {
        Stage.Cursor = null;
        if (!_stageBarShown)
        {
            _stageBarShown = true;
            StageBar.IsHitTestVisible = true;
            Animate(StageBar, OpacityProperty, 1, Ms(180));
        }
        _stageIdle.Stop();
        _stageIdle.Start();
    }

    void StageIdle_Tick(object? sender, EventArgs e)
    {
        // Keep the controls while paused or under the mouse. Keyboard focus does not count (a clicked button keeps it);
        // key presses show the bar again through Window_PreviewKeyDown.
        if (!_vm.IsPlaying || StageBar.IsMouseOver) return;
        _stageIdle.Stop();
        if (StageBar.IsKeyboardFocusWithin) Stage.Focus();
        _stageBarShown = false;
        StageBar.IsHitTestVisible = false;
        Animate(StageBar, OpacityProperty, 0, Ms(450));
        Stage.Cursor = Cursors.None;
    }

    void StageLyrics_SelectionChanged(object sender, SelectionChangedEventArgs e) => CenterStageLyric(instant: false);

    static readonly DependencyProperty StageScrollProperty = DependencyProperty.Register("StageScroll", typeof(double), typeof(MainWindow),
        new PropertyMetadata(0.0, (d, e) => ((MainWindow)d)._stageScroller?.ScrollToVerticalOffset((double)e.NewValue)));

    /// <summary>Glides the current lyric line to the vertical middle of the lyrics column.</summary>
    void CenterStageLyric(bool instant)
    {
        if (!InPresentation || StageLyrics.SelectedIndex < 0) return;
        _stageScroller ??= FindChild<ScrollViewer>(StageLyrics);
        if (_stageScroller is null || StageLyrics.ItemContainerGenerator.ContainerFromIndex(StageLyrics.SelectedIndex) is not FrameworkElement item) return;
        double y = item.TranslatePoint(new Point(0, 0), _stageScroller).Y;
        double target = Math.Max(0, _stageScroller.VerticalOffset + y + item.ActualHeight / 2 - _stageScroller.ViewportHeight / 2);
        Animate(this, StageScrollProperty, target, instant ? TimeSpan.Zero : Ms(450), from: _stageScroller.VerticalOffset);
    }

    static T? FindChild<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T t) return t;
            if (FindChild<T>(child) is { } found) return found;
        }
        return null;
    }

    /// <summary>Brings the window forward when a second instance hands over files.</summary>
    public void BringToFront()
    {
        if (_vm.Mode != PlayerMode.Full) _vm.Mode = PlayerMode.Full;
        Show(); // show before restoring: a state set while hidden is not applied to the native window
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }
}
