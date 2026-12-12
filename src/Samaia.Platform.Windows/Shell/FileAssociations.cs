using System.Diagnostics;
using Microsoft.Win32;
using Samaia.Platform.Windows.Interop;

namespace Samaia.Platform.Windows.Shell;

/// <summary>
/// Per-user registration as an <em>available</em> handler for audio files (spec 10.5): a ProgID, "Open with" entries
/// and Default Apps capabilities under HKCU. It never writes UserChoice: Windows keeps the user's default, and
/// <see cref="OpenDefaultAppsSettings"/> lets the user pick Samaia explicitly. No administrator rights needed.
/// </summary>
public sealed class FileAssociations(RegistryKey root)
{
    public const string ProgId = "Samaia.AudioFile";
    public const string AppName = "Samaia";
    const string Classes = @"Software\Classes";
    const string Capabilities = @"Software\Clients\Media\Samaia\Capabilities"; // conventional location (VLC, WMP)

    /// <summary>The real per-user hive.</summary>
    public static FileAssociations ForCurrentUser() => new(Registry.CurrentUser);

    static string OpenCommand(string exePath) => $"\"{exePath}\" \"%1\"";
    static string ExeName(string exePath) => System.IO.Path.GetFileName(exePath);

    public void Register(string exePath, IEnumerable<string> extensions, string friendlyTypeName, string description)
    {
        var exts = extensions.ToList();
        using (var prog = root.CreateSubKey($@"{Classes}\{ProgId}"))
        {
            prog.SetValue("", friendlyTypeName);
            prog.SetValue("FriendlyTypeName", friendlyTypeName);
            using (var icon = prog.CreateSubKey("DefaultIcon")) icon.SetValue("", $"{exePath},0");
            using var cmd = prog.CreateSubKey(@"shell\open\command");
            cmd.SetValue("", OpenCommand(exePath));
        }
        using (var app = root.CreateSubKey($@"{Classes}\Applications\{ExeName(exePath)}"))
        {
            app.SetValue("FriendlyAppName", AppName);
            using (var cmd = app.CreateSubKey(@"shell\open\command")) cmd.SetValue("", OpenCommand(exePath));
            using var types = app.CreateSubKey("SupportedTypes");
            foreach (var ext in exts) types.SetValue(ext, "");
        }
        foreach (var ext in exts)
        {
            using var owp = root.CreateSubKey($@"{Classes}\{ext}\OpenWithProgids");
            owp.SetValue(ProgId, ""); // empty REG_SZ, as per-user installers (e.g. VS Code) write it
        }
        using (var caps = root.CreateSubKey(Capabilities))
        {
            caps.SetValue("ApplicationName", AppName);
            caps.SetValue("ApplicationDescription", description);
            caps.SetValue("ApplicationIcon", $"{exePath},0"); // unquoted, like other registered apps
            using var fa = caps.CreateSubKey("FileAssociations");
            foreach (var ext in exts) fa.SetValue(ext, ProgId);
        }
        using (var reg = root.CreateSubKey(@"Software\RegisteredApplications")) reg.SetValue(AppName, Capabilities);
        NotifyShell();
    }

    /// <summary>Removes only what <see cref="Register"/> wrote; other apps' entries for the same extensions stay.</summary>
    public void Unregister(string exePath, IEnumerable<string> extensions)
    {
        root.DeleteSubKeyTree($@"{Classes}\{ProgId}", throwOnMissingSubKey: false);
        root.DeleteSubKeyTree($@"{Classes}\Applications\{ExeName(exePath)}", throwOnMissingSubKey: false);
        foreach (var ext in extensions)
        {
            using var owp = root.OpenSubKey($@"{Classes}\{ext}\OpenWithProgids", writable: true);
            owp?.DeleteValue(ProgId, throwOnMissingValue: false);
        }
        root.DeleteSubKeyTree(@"Software\Clients\Media\Samaia", throwOnMissingSubKey: false);
        using (var reg = root.OpenSubKey(@"Software\RegisteredApplications", writable: true)) reg?.DeleteValue(AppName, throwOnMissingValue: false);
        NotifyShell();
    }

    /// <summary>True when the ProgID opens this exact executable (false after the app was moved).</summary>
    public bool IsRegistered(string exePath)
    {
        using var cmd = root.OpenSubKey($@"{Classes}\{ProgId}\shell\open\command");
        return string.Equals(cmd?.GetValue("") as string, OpenCommand(exePath), StringComparison.OrdinalIgnoreCase);
    }

    void NotifyShell()
    {
        if (ReferenceEquals(root, Registry.CurrentUser))
            NativeMethods.SHChangeNotify(NativeMethods.SHCNE_ASSOCCHANGED, 0, IntPtr.Zero, IntPtr.Zero);
    }

    /// <summary>Opens Settings → Default apps on Samaia's page (falls back to the general page on older builds).</summary>
    public static void OpenDefaultAppsSettings()
    {
        try { Process.Start(new ProcessStartInfo($"ms-settings:defaultapps?registeredAppUser={AppName}") { UseShellExecute = true }); }
        catch (System.ComponentModel.Win32Exception) { Process.Start(new ProcessStartInfo("ms-settings:defaultapps") { UseShellExecute = true }); }
    }
}
