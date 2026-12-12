using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Samaia.Platform.Windows.Interop;
using Samaia.Platform.Windows.Windowing;

namespace Samaia.Integration.Tests;

/// <summary>
/// M0 Ghost-mode proof: the OS hit-test (WindowFromPoint, which routes mouse input) must resolve to the window
/// underneath the overlay while click-through is on, and back to the overlay when it is off.
/// </summary>
public class GhostModeFeasibilityTests(ITestOutputHelper output)
{
    [Fact]
    public void Layered_overlay_passes_pointer_through_and_recovers() => StaRunner.Run(() =>
    {
        var (under, overlay) = CreatePair(layered: true);
        var center = Center(overlay);
        try
        {
            Assert.Equal(Hwnd(overlay), NativeMethods.WindowFromPoint(center));
            WindowStyles.SetClickThrough(Hwnd(overlay), true);
            StaRunner.DoEvents();
            Assert.Equal(Hwnd(under), NativeMethods.WindowFromPoint(center));
            WindowStyles.SetClickThrough(Hwnd(overlay), false);
            StaRunner.DoEvents();
            Assert.Equal(Hwnd(overlay), NativeMethods.WindowFromPoint(center));
            output.WriteLine("Layered + WS_EX_TRANSPARENT: pass-through ON/OFF verified without recreating the window.");
        }
        finally { overlay.Close(); under.Close(); }
    });

    [Fact]
    public void Non_layered_overlay_with_ws_ex_transparent_only_is_documented() => StaRunner.Run(() =>
    {
        var (under, overlay) = CreatePair(layered: false);
        var center = Center(overlay);
        try
        {
            long ex = NativeMethods.GetWindowLongPtr(Hwnd(overlay), NativeMethods.GWL_EXSTYLE);
            NativeMethods.SetWindowLongPtr(Hwnd(overlay), NativeMethods.GWL_EXSTYLE, (nint)(ex | NativeMethods.WS_EX_TRANSPARENT));
            StaRunner.DoEvents();
            bool passes = NativeMethods.WindowFromPoint(center) == Hwnd(under);
            output.WriteLine($"Non-layered + WS_EX_TRANSPARENT only: pass-through = {passes}");
        }
        finally { overlay.Close(); under.Close(); }
    });

    static NativeMethods.POINT Center(Window w)
    {
        var p = w.PointToScreen(new Point(w.ActualWidth / 2, w.ActualHeight / 2)); // physical pixels
        return new NativeMethods.POINT { X = (int)p.X, Y = (int)p.Y };
    }

    static nint Hwnd(Window w) => new WindowInteropHelper(w).Handle;

    static (Window under, Window overlay) CreatePair(bool layered)
    {
        var under = new Window { Left = 150, Top = 150, Width = 300, Height = 300, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, Background = Brushes.DarkSlateBlue, ShowActivated = false };
        var overlay = new Window
        {
            Left = 200, Top = 200, Width = 200, Height = 200, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize,
            AllowsTransparency = layered, Background = new SolidColorBrush(Color.FromArgb(layered ? (byte)160 : (byte)255, 20, 20, 30)),
            Topmost = true, ShowActivated = false, ShowInTaskbar = false,
        };
        under.Show();
        overlay.Show();
        WindowStyles.SetNoActivate(Hwnd(overlay), true);
        StaRunner.DoEvents(300);
        return (under, overlay);
    }
}
