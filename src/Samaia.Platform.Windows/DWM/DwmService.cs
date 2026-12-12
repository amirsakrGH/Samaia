using Samaia.Platform.Windows.Interop;

namespace Samaia.Platform.Windows.DWM;

public enum Backdrop { None = 1, Mica = 2, Acrylic = 3, Tabbed = 4 }

/// <summary>Documented DWM attributes only. Every call reports success so callers can fall back (spec 6.3).</summary>
public static class DwmService
{
    const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20, DWMWA_WINDOW_CORNER_PREFERENCE = 33, DWMWA_SYSTEMBACKDROP_TYPE = 38;
    const int DWMWCP_ROUND = 2;

    public static int OsBuild => Environment.OSVersion.Version.Build;

    /// <summary>DWMWA_SYSTEMBACKDROP_TYPE is documented from Windows 11 build 22621.</summary>
    public static bool IsSystemBackdropSupported => OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621);

    public static bool SetDarkMode(nint hwnd, bool dark) => Set(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, dark ? 1 : 0);

    public static bool SetRoundedCorners(nint hwnd) => OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000) && Set(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, DWMWCP_ROUND);

    /// <summary>Applies a system backdrop; the client area must be transparent and the frame extended for it to show.</summary>
    public static bool SetBackdrop(nint hwnd, Backdrop backdrop)
    {
        if (!IsSystemBackdropSupported) return false;
        var margins = backdrop == Backdrop.None ? default : new NativeMethods.MARGINS { Left = -1, Right = -1, Top = -1, Bottom = -1 };
        if (NativeMethods.DwmExtendFrameIntoClientArea(hwnd, ref margins) != 0) return false;
        return Set(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, (int)backdrop);
    }

    static bool Set(nint hwnd, int attr, int value) => NativeMethods.DwmSetWindowAttribute(hwnd, attr, ref value, sizeof(int)) == 0;
}
