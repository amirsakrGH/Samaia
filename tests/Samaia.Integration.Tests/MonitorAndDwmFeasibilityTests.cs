using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using Samaia.Platform.Windows.DWM;
using Samaia.Platform.Windows.MultiMonitor;

namespace Samaia.Integration.Tests;

public class MonitorAndDwmFeasibilityTests(ITestOutputHelper output)
{
    [Fact]
    public void Enumerates_monitors_with_stable_ids()
    {
        var monitors = new MonitorService().GetMonitors();
        Assert.NotEmpty(monitors);
        Assert.Single(monitors, m => m.IsPrimary);
        foreach (var m in monitors) output.WriteLine($"{m.Name} [{m.Id}] bounds {m.Bounds} work {m.WorkArea} scale {m.Scale:P0} primary {m.IsPrimary}");
        Assert.All(monitors, m => Assert.StartsWith(@"\\?\DISPLAY", m.Id, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Applies_dwm_backdrop_dark_mode_and_corners() => StaRunner.Run(() =>
    {
        var w = new Window { Width = 400, Height = 300, Background = Brushes.Transparent, ShowActivated = false, Left = 100, Top = 100, Title = "Samaia DWM probe" };
        WindowChrome.SetWindowChrome(w, new WindowChrome { GlassFrameThickness = new Thickness(-1), CaptionHeight = 32, UseAeroCaptionButtons = false });
        w.SourceInitialized += (_, _) => HwndSource.FromHwnd(new WindowInteropHelper(w).Handle)!.CompositionTarget!.BackgroundColor = Colors.Transparent;
        w.Show();
        StaRunner.DoEvents(200);
        var hwnd = new WindowInteropHelper(w).Handle;
        bool dark = DwmService.SetDarkMode(hwnd, true), corners = DwmService.SetRoundedCorners(hwnd);
        bool mica = DwmService.SetBackdrop(hwnd, Backdrop.Mica), acrylic = DwmService.SetBackdrop(hwnd, Backdrop.Acrylic);
        output.WriteLine($"build {DwmService.OsBuild}, backdrop supported {DwmService.IsSystemBackdropSupported}; dark={dark} corners={corners} mica={mica} acrylic={acrylic}; render tier {RenderCapability.Tier >> 16}");
        StaRunner.DoEvents(300);
        w.Close();
        Assert.True(dark);
        if (DwmService.IsSystemBackdropSupported) Assert.True(mica && acrylic);
    });
}
