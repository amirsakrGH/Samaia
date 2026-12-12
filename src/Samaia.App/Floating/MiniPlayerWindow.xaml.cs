using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Samaia.App.Theming;
using Samaia.App.ViewModels;
using Samaia.Core.Models;
using Samaia.Platform.Windows.MultiMonitor;

namespace Samaia.App.Floating;

public partial class MiniPlayerWindow : Window
{
    readonly MainViewModel _vm;
    readonly RenderLoop _loop;
    readonly DispatcherTimer _osdTimer;

    public FloatingController Controller { get; }

    public MiniPlayerWindow(MainViewModel vm, MonitorService monitors)
    {
        _vm = vm;
        DataContext = vm;
        InitializeComponent();
        Controller = new FloatingController(this, vm, PlayerMode.Mini, monitors);
        ContextMenu = Controller.BuildMenu(ApplySize);
        _loop = new RenderLoop(this, () => _vm.StarfieldEnabled && _vm.IsPlaying && !_vm.ReduceMotion); // idle: no frames
        _loop.Tick += t => Stars.Advance(t);
        _osdTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(900), DispatcherPriority.Background, (_, _) => HideOsd(), Dispatcher);
        _osdTimer.Stop();
        vm.PropertyChanged += OnVmChanged;
        ApplySize();
        UpdateStars();
    }

    void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainViewModel.StarfieldEnabled) or nameof(MainViewModel.ReduceMotion) or nameof(MainViewModel.LowPowerRendering) or nameof(MainViewModel.IsPlaying)) UpdateStars();
        else if (e.PropertyName == nameof(MainViewModel.IsGhost)) Opacity = _vm.IsGhost ? 0.6 : 1.0;
    }

    void UpdateStars()
    {
        Stars.Visibility = _vm.StarfieldEnabled ? Visibility.Visible : Visibility.Collapsed;
        _loop.LowPower = _vm.LowPowerRendering;
        _loop.Refresh();
    }

    /// <summary>Compact / Medium / Large presets (spec 9.1 default ≈ 340×170 DIP).</summary>
    void ApplySize()
    {
        (Width, Height) = _vm.MiniSize switch
        {
            MiniPlayerSize.Compact => (280d, 140d),
            MiniPlayerSize.Large => (420d, 210d),
            _ => (340d, 170d),
        };
        if (IsVisible) Dispatcher.BeginInvoke(Controller.EnsureVisible, DispatcherPriority.Background);
    }

    static readonly IEasingFunction Ease = new CubicEase { EasingMode = EasingMode.EaseOut };

    void Fade(UIElement e, double to, double ms) =>
        e.BeginAnimation(OpacityProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(_vm.ReduceMotion ? 0 : ms)) { EasingFunction = Ease });

    void Card_MouseEnter(object sender, MouseEventArgs e)
    {
        HoverLayer.IsHitTestVisible = true;
        Fade(HoverLayer, 1, 160);
    }

    void Card_MouseLeave(object sender, MouseEventArgs e)
    {
        HoverLayer.IsHitTestVisible = false;
        Fade(HoverLayer, 0, 220);
    }

    void Card_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2) { _vm.Mode = PlayerMode.Full; return; }
        try { DragMove(); } catch (InvalidOperationException) { return; } // button released before the drag began
        Controller.SnapAndSave();
    }

    void Card_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (!_vm.WheelAdjustsVolume) return;
        _vm.ChangeVolumeBy(e.Delta > 0 ? 0.05 : -0.05);
        Osd.BeginAnimation(OpacityProperty, null);
        Osd.Opacity = 1;
        _osdTimer.Stop();
        _osdTimer.Start();
        e.Handled = true;
    }

    void HideOsd()
    {
        _osdTimer.Stop();
        Fade(Osd, 0, 300);
    }

    void MonitorButton_Click(object sender, RoutedEventArgs e)
    {
        ContextMenu.PlacementTarget = MonitorButton;
        ContextMenu.IsOpen = true;
    }

    /// <summary>Morph-in used by mode switches: grow from 0.9 and fade (shortened by Reduce Motion).</summary>
    public void AnimateIn()
    {
        var d = TimeSpan.FromMilliseconds(_vm.ReduceMotion ? 0 : 240);
        Card.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, d) { EasingFunction = Ease });
        var grow = new DoubleAnimation(0.9, 1, d) { EasingFunction = Ease };
        CardScale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
        CardScale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
    }
}
