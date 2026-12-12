namespace Samaia.Core.Windowing;

/// <summary>Rectangle in physical (device) pixels on the virtual screen; may have negative coordinates.</summary>
public readonly record struct PixelRect(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;
    public int Bottom => Y + Height;

    public long IntersectionArea(PixelRect o)
    {
        long w = Math.Min(Right, o.Right) - Math.Max(X, o.X), h = Math.Min(Bottom, o.Bottom) - Math.Max(Y, o.Y);
        return w > 0 && h > 0 ? w * h : 0;
    }
}

/// <param name="Id">Stable monitor identity (display device path), not an enumeration index.</param>
/// <param name="Scale">DPI scale (1.0 = 96 DPI).</param>
public sealed record MonitorDescriptor(string Id, string Name, PixelRect Bounds, PixelRect WorkArea, double Scale, bool IsPrimary);

public enum DockPosition { BottomRight, BottomLeft, TopRight, TopLeft, TopCenter }

/// <summary>Last known window placement. Size is stored in DIPs so it survives DPI changes.</summary>
public sealed record SavedPlacement(string MonitorId, PixelRect Bounds, double WidthDip, double HeightDip);

/// <summary>Pure placement math (spec 9.3): docking, snapping, validation against connected monitors.</summary>
public static class WindowPlacementCalculator
{
    /// <summary>A restored window must keep at least this fraction of its area on its monitor's work area.</summary>
    public const double MinVisibleFraction = 0.5;

    public static PixelRect Dock(DockPosition dock, MonitorDescriptor monitor, double widthDip, double heightDip, double marginDip)
    {
        var wa = monitor.WorkArea;
        int w = Px(widthDip, monitor), h = Px(heightDip, monitor), m = Px(marginDip, monitor);
        w = Math.Min(w, wa.Width);
        h = Math.Min(h, wa.Height);
        return dock switch
        {
            DockPosition.BottomRight => new(wa.Right - m - w, wa.Bottom - m - h, w, h),
            DockPosition.BottomLeft => new(wa.X + m, wa.Bottom - m - h, w, h),
            DockPosition.TopRight => new(wa.Right - m - w, wa.Y + m, w, h),
            DockPosition.TopLeft => new(wa.X + m, wa.Y + m, w, h),
            _ => new(wa.X + (wa.Width - w) / 2, wa.Y + m, w, h),
        };
    }

    /// <summary>
    /// Restores a saved placement if its monitor is still connected and the window would be mostly visible
    /// (clamped into the work area); otherwise docks it on the primary monitor.
    /// </summary>
    public static (MonitorDescriptor Monitor, PixelRect Bounds) Restore(SavedPlacement? saved, IReadOnlyList<MonitorDescriptor> monitors,
        double widthDip, double heightDip, DockPosition fallback, double marginDip)
    {
        if (monitors.Count == 0) throw new ArgumentException("At least one monitor is required.", nameof(monitors));
        var primary = monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors[0];
        if (saved is not null && monitors.FirstOrDefault(m => m.Id == saved.MonitorId) is { } mon)
        {
            // Re-derive pixel size from DIPs: the monitor's scale may have changed since the save.
            var r = saved.Bounds with { Width = Px(saved.WidthDip, mon), Height = Px(saved.HeightDip, mon) };
            long area = (long)r.Width * r.Height;
            if (area > 0 && r.IntersectionArea(mon.WorkArea) >= area * MinVisibleFraction)
                return (mon, Clamp(r, mon.WorkArea));
        }
        return (primary, Dock(fallback, primary, widthDip, heightDip, marginDip));
    }

    public static PixelRect Clamp(PixelRect r, PixelRect wa)
    {
        int w = Math.Min(r.Width, wa.Width), h = Math.Min(r.Height, wa.Height);
        return new(Math.Clamp(r.X, wa.X, wa.Right - w), Math.Clamp(r.Y, wa.Y, wa.Bottom - h), w, h);
    }

    /// <summary>Magnetic edge snapping while dragging: edges within <paramref name="thresholdPx"/> of the work-area margin snap to it.</summary>
    public static PixelRect Snap(PixelRect r, PixelRect wa, int thresholdPx, int marginPx)
    {
        int x = r.X, y = r.Y;
        if (Math.Abs(r.X - (wa.X + marginPx)) <= thresholdPx) x = wa.X + marginPx;
        else if (Math.Abs(r.Right - (wa.Right - marginPx)) <= thresholdPx) x = wa.Right - marginPx - r.Width;
        if (Math.Abs(r.Y - (wa.Y + marginPx)) <= thresholdPx) y = wa.Y + marginPx;
        else if (Math.Abs(r.Bottom - (wa.Bottom - marginPx)) <= thresholdPx) y = wa.Bottom - marginPx - r.Height;
        return r with { X = x, Y = y };
    }

    /// <summary>The monitor containing most of <paramref name="r"/> (nearest-monitor semantics for drags across displays).</summary>
    public static MonitorDescriptor MonitorFor(PixelRect r, IReadOnlyList<MonitorDescriptor> monitors) =>
        monitors.MaxBy(m => m.Bounds.IntersectionArea(r)) is { } best && best.Bounds.IntersectionArea(r) > 0
            ? best
            : monitors.First(m => m.IsPrimary);

    static int Px(double dip, MonitorDescriptor m) => (int)Math.Round(dip * m.Scale, MidpointRounding.AwayFromZero);
}
