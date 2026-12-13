using Samaia.Core.Windowing;
using static Samaia.Platform.Windows.Interop.NativeMethods;

namespace Samaia.Platform.Windows.Windowing;

/// <summary>Window position in physical pixels (virtual-screen coordinates), independent of WPF's DIP mapping across monitors.</summary>
public static class WindowBounds
{
    public static PixelRect Get(nint hwnd) =>
        GetWindowRect(hwnd, out var r) ? new PixelRect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top) : default;

    /// <summary>Moves without resizing or activating (WPF keeps the DIP size; a DPI change is handled by WPF itself).</summary>
    public static bool MoveTo(nint hwnd, int x, int y) =>
        SetWindowPos(hwnd, 0, x, y, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);

    /// <summary>Moves and resizes in physical pixels (full-screen presentation and restoring from it).</summary>
    public static bool Set(nint hwnd, PixelRect r) =>
        SetWindowPos(hwnd, 0, r.X, r.Y, r.Width, r.Height, SWP_NOZORDER | SWP_NOACTIVATE);

    public const int MessageDisplayChange = WM_DISPLAYCHANGE, MessageDpiChanged = WM_DPICHANGED, MessageSettingChange = WM_SETTINGCHANGE, WorkAreaChanged = SPI_SETWORKAREA;
}
