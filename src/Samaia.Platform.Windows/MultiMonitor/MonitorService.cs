using System.Runtime.InteropServices;
using Samaia.Core.Windowing;
using static Samaia.Platform.Windows.Interop.NativeMethods;

namespace Samaia.Platform.Windows.MultiMonitor;

/// <summary>
/// Enumerates monitors with a stable identity: the display target's device path from QueryDisplayConfig
/// (survives re-enumeration and \\.\DISPLAYn renumbering). Falls back to the GDI device name if unavailable.
/// </summary>
public sealed class MonitorService
{
    public IReadOnlyList<MonitorDescriptor> GetMonitors()
    {
        var paths = DisplayConfig.GdiNameToDevicePath();
        var result = new List<MonitorDescriptor>();
        EnumDisplayMonitors(0, 0, (nint hMon, nint _, ref RECT _, nint _) =>
        {
            var info = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
            if (!GetMonitorInfo(hMon, ref info)) return true;
            double scale = GetDpiForMonitor(hMon, 0 /* MDT_EFFECTIVE_DPI */, out uint dpi, out _) == 0 ? dpi / 96.0 : 1.0;
            paths.TryGetValue(info.szDevice, out var target);
            result.Add(new MonitorDescriptor(
                target?.DevicePath ?? info.szDevice,
                target?.FriendlyName is { Length: > 0 } n ? n : info.szDevice,
                ToRect(info.rcMonitor), ToRect(info.rcWork), scale,
                (info.dwFlags & MONITORINFOF_PRIMARY) != 0));
            return true;
        }, 0);
        return result;
    }

    static PixelRect ToRect(RECT r) => new(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
}

internal static class DisplayConfig
{
    public sealed record Target(string DevicePath, string FriendlyName);

    const uint QDC_ONLY_ACTIVE_PATHS = 2;
    const int GET_SOURCE_NAME = 1, GET_TARGET_NAME = 2;

    [StructLayout(LayoutKind.Sequential)] struct LUID { public uint Low; public int High; }

    [StructLayout(LayoutKind.Sequential)]
    struct PATH_SOURCE_INFO { public LUID adapterId; public uint id; public uint modeInfoIdx; public uint statusFlags; }

    [StructLayout(LayoutKind.Sequential)]
    struct PATH_TARGET_INFO
    {
        public LUID adapterId; public uint id; public uint modeInfoIdx; public uint outputTechnology; public uint rotation;
        public uint scaling; public uint refreshNum; public uint refreshDen; public uint scanLineOrdering;
        [MarshalAs(UnmanagedType.Bool)] public bool targetAvailable; public uint statusFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct PATH_INFO { public PATH_SOURCE_INFO sourceInfo; public PATH_TARGET_INFO targetInfo; public uint flags; }

    [StructLayout(LayoutKind.Sequential, Size = 64)] struct MODE_INFO { }

    [StructLayout(LayoutKind.Sequential)]
    struct HEADER { public int type; public int size; public LUID adapterId; public uint id; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct SOURCE_NAME { public HEADER header; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string viewGdiDeviceName; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct TARGET_NAME
    {
        public HEADER header; public uint flags; public uint outputTechnology; public ushort edidManufactureId; public ushort edidProductCodeId;
        public uint connectorInstance;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string monitorFriendlyDeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string monitorDevicePath;
    }

    [DllImport("user32.dll")] static extern int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);
    [DllImport("user32.dll")] static extern int QueryDisplayConfig(uint flags, ref uint numPaths, [Out] PATH_INFO[] paths, ref uint numModes, [Out] MODE_INFO[] modes, nint topology);
    [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo(ref SOURCE_NAME info);
    [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo(ref TARGET_NAME info);

    /// <summary>Maps \\.\DISPLAYn → target device path. Empty on failure (callers fall back to GDI names).</summary>
    public static Dictionary<string, Target> GdiNameToDevicePath()
    {
        var map = new Dictionary<string, Target>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (GetDisplayConfigBufferSizes(QDC_ONLY_ACTIVE_PATHS, out uint np, out uint nm) != 0) return map;
            var paths = new PATH_INFO[np];
            var modes = new MODE_INFO[nm];
            if (QueryDisplayConfig(QDC_ONLY_ACTIVE_PATHS, ref np, paths, ref nm, modes, 0) != 0) return map;
            foreach (var p in paths.AsSpan(0, (int)np))
            {
                var src = new SOURCE_NAME { header = new HEADER { type = GET_SOURCE_NAME, size = Marshal.SizeOf<SOURCE_NAME>(), adapterId = p.sourceInfo.adapterId, id = p.sourceInfo.id } };
                var tgt = new TARGET_NAME { header = new HEADER { type = GET_TARGET_NAME, size = Marshal.SizeOf<TARGET_NAME>(), adapterId = p.targetInfo.adapterId, id = p.targetInfo.id } };
                if (DisplayConfigGetDeviceInfo(ref src) == 0 && DisplayConfigGetDeviceInfo(ref tgt) == 0 && !string.IsNullOrEmpty(tgt.monitorDevicePath))
                    map.TryAdd(src.viewGdiDeviceName, new Target(tgt.monitorDevicePath, tgt.monitorFriendlyDeviceName));
            }
        }
        catch (EntryPointNotFoundException) { }
        return map;
    }
}
