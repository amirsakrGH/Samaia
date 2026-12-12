using Samaia.Core.Windowing;

namespace Samaia.Core.Tests;

public class WindowPlacementTests
{
    // Primary 1920x1080 @100% with 40 px taskbar; secondary 2560x1440 @150% to the LEFT (negative coords); portrait 1080x1920 on the right.
    static readonly MonitorDescriptor Primary = new("P", "Primary", new(0, 0, 1920, 1080), new(0, 0, 1920, 1040), 1.0, true);
    static readonly MonitorDescriptor Left = new("L", "Left", new(-2560, -200, 2560, 1440), new(-2560, -200, 2560, 1380), 1.5, false);
    static readonly MonitorDescriptor Portrait = new("R", "Portrait", new(1920, 0, 1080, 1920), new(1920, 0, 1080, 1880), 1.25, false);
    static readonly MonitorDescriptor[] All = [Primary, Left, Portrait];

    [Fact]
    public void Docks_bottom_right_with_margin_in_physical_pixels()
        => Assert.Equal(new PixelRect(1920 - 16 - 340, 1040 - 16 - 170, 340, 170), WindowPlacementCalculator.Dock(DockPosition.BottomRight, Primary, 340, 170, 16));

    [Fact]
    public void Docks_top_center_scaled_on_high_dpi_monitor()
    {
        var r = WindowPlacementCalculator.Dock(DockPosition.TopCenter, Left, 220, 38, 8);
        Assert.Equal(new PixelRect(-2560 + (2560 - 330) / 2, -200 + 12, 330, 57), r);
    }

    [Fact]
    public void Restores_on_saved_monitor_with_negative_coordinates()
    {
        var saved = new SavedPlacement("L", new(-1000, 100, 510, 255), 340, 170);
        var (mon, r) = WindowPlacementCalculator.Restore(saved, All, 340, 170, DockPosition.BottomRight, 16);
        Assert.Equal("L", mon.Id);
        Assert.Equal(new PixelRect(-1000, 100, 510, 255), r);
    }

    [Fact]
    public void Disconnected_monitor_falls_back_to_primary_dock()
    {
        var saved = new SavedPlacement("GONE", new(5000, 100, 340, 170), 340, 170);
        var (mon, r) = WindowPlacementCalculator.Restore(saved, [Primary], 340, 170, DockPosition.BottomRight, 16);
        Assert.Same(Primary, mon);
        Assert.Equal(WindowPlacementCalculator.Dock(DockPosition.BottomRight, Primary, 340, 170, 16), r);
    }

    [Fact]
    public void Mostly_offscreen_after_resolution_change_falls_back()
    {
        var shrunk = Primary with { Bounds = new(0, 0, 1280, 720), WorkArea = new(0, 0, 1280, 680) };
        var saved = new SavedPlacement("P", new(1500, 800, 340, 170), 340, 170);
        var (_, r) = WindowPlacementCalculator.Restore(saved, [shrunk], 340, 170, DockPosition.BottomRight, 16);
        Assert.Equal(new PixelRect(1280 - 16 - 340, 680 - 16 - 170, 340, 170), r);
    }

    [Fact]
    public void Partially_offscreen_is_clamped_into_work_area()
    {
        var saved = new SavedPlacement("P", new(1700, 900, 340, 170), 340, 170); // 220x140 of 340x170 visible (>50%)
        var (_, r) = WindowPlacementCalculator.Restore(saved, All, 340, 170, DockPosition.BottomRight, 16);
        Assert.Equal(new PixelRect(1920 - 340, 1040 - 170, 340, 170), r);
    }

    [Fact]
    public void Dpi_change_rescales_saved_size()
    {
        var saved = new SavedPlacement("R", new(2000, 100, 340, 170), 340, 170); // saved at 100%, monitor now 125%
        var (_, r) = WindowPlacementCalculator.Restore(saved, All, 340, 170, DockPosition.BottomRight, 16);
        Assert.Equal(new PixelRect(2000, 100, 425, 213), r);
    }

    [Fact]
    public void Snaps_to_nearby_edges_only()
    {
        var wa = Primary.WorkArea;
        Assert.Equal(new PixelRect(16, 16, 100, 50), WindowPlacementCalculator.Snap(new(25, 10, 100, 50), wa, 12, 16));
        Assert.Equal(new PixelRect(500, 500, 100, 50), WindowPlacementCalculator.Snap(new(500, 500, 100, 50), wa, 12, 16));
        Assert.Equal(new PixelRect(1920 - 16 - 100, 1040 - 16 - 50, 100, 50), WindowPlacementCalculator.Snap(new(1800, 970, 100, 50), wa, 12, 16));
    }

    [Fact]
    public void MonitorFor_picks_largest_overlap_or_primary()
    {
        Assert.Same(Left, WindowPlacementCalculator.MonitorFor(new(-250, 100, 300, 100), All));
        Assert.Same(Primary, WindowPlacementCalculator.MonitorFor(new(99999, 99999, 10, 10), All));
    }
}
