using Samaia.Platform.Windows.Interop;
using static Samaia.Platform.Windows.Interop.NativeMethods;

namespace Samaia.Platform.Windows.Windowing;

public static class WindowStyles
{
    /// <summary>
    /// Ghost Mode. Reliable pass-through to other processes requires a layered window (WPF AllowsTransparency=True)
    /// plus WS_EX_TRANSPARENT; HTTRANSPARENT hit-testing only forwards within the same thread (verified in M0).
    /// </summary>
    public static void SetClickThrough(nint hwnd, bool enabled)
    {
        long ex = GetWindowLongPtr(hwnd, GWL_EXSTYLE);
        ex = enabled ? ex | WS_EX_TRANSPARENT | WS_EX_LAYERED : ex & ~WS_EX_TRANSPARENT;
        Apply(hwnd, ex);
    }

    /// <summary>Overlay behaviour: never takes activation from the game/app in front; hidden from Alt+Tab.</summary>
    public static void SetNoActivate(nint hwnd, bool enabled)
    {
        long ex = GetWindowLongPtr(hwnd, GWL_EXSTYLE);
        ex = enabled ? ex | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW : ex & ~(WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW);
        Apply(hwnd, ex);
    }

    public static bool IsClickThrough(nint hwnd) => (GetWindowLongPtr(hwnd, GWL_EXSTYLE) & WS_EX_TRANSPARENT) != 0;

    static void Apply(nint hwnd, long ex)
    {
        SetWindowLongPtr(hwnd, GWL_EXSTYLE, (nint)ex);
        SetWindowPos(hwnd, 0, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);
    }
}
