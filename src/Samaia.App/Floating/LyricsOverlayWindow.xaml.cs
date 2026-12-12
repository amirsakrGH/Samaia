using System.ComponentModel;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using Samaia.App.ViewModels;
using Samaia.Core.Windowing;
using Samaia.Platform.Windows.MultiMonitor;
using Samaia.Platform.Windows.Windowing;

namespace Samaia.App.Floating;

public partial class LyricsOverlayWindow : Window
{
    readonly MainViewModel _vm;
    readonly MonitorService _monitors;

    public LyricsOverlayWindow(MainViewModel vm, MonitorService monitors)
    {
        _vm = vm;
        _monitors = monitors;
        DataContext = vm;
        InitializeComponent();
        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            WindowStyles.SetNoActivate(hwnd, true);
            WindowStyles.SetClickThrough(hwnd, true); // an overlay must never intercept the game's / app's input
        };
        vm.PropertyChanged += OnVmChanged;
    }

    void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(MainViewModel.CurrentLyric) || !IsVisible || _vm.ReduceMotion) return;
        Plate.BeginAnimation(OpacityProperty, new DoubleAnimation(0.35, 1, TimeSpan.FromMilliseconds(160)));
    }

    /// <summary>Bottom-centre of the given monitor's work area, 70 % of its width.</summary>
    public void PlaceOn(MonitorDescriptor monitor)
    {
        Width = monitor.WorkArea.Width / monitor.Scale * 0.7;
        new WindowInteropHelper(this).EnsureHandle();
        var hwnd = new WindowInteropHelper(this).Handle;
        int w = (int)Math.Round(Width * monitor.Scale), h = (int)Math.Round(Height * monitor.Scale);
        var wa = monitor.WorkArea;
        WindowBounds.MoveTo(hwnd, wa.X + (wa.Width - w) / 2, wa.Bottom - h - (int)Math.Round(48 * monitor.Scale));
    }
}
