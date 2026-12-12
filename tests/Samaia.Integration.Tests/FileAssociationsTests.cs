using Microsoft.Win32;
using Samaia.Platform.Windows.Shell;

namespace Samaia.Integration.Tests;

/// <summary>Runs against a throw-away HKCU subkey, never the user's real file associations.</summary>
public sealed class FileAssociationsTests : IDisposable
{
    readonly string _rootPath = $@"Software\SamaiaTests\{Guid.NewGuid():N}";
    readonly RegistryKey _root;
    const string Exe = @"C:\Apps\Samaia\Samaia.exe";
    static readonly string[] Exts = [".mp3", ".flac"];

    public FileAssociationsTests() => _root = Registry.CurrentUser.CreateSubKey(_rootPath);

    public void Dispose()
    {
        _root.Dispose();
        Registry.CurrentUser.DeleteSubKeyTree(_rootPath, throwOnMissingSubKey: false);
        bool empty;
        using (var parent = Registry.CurrentUser.OpenSubKey(@"Software\SamaiaTests")) empty = parent is { SubKeyCount: 0, ValueCount: 0 };
        if (empty) Registry.CurrentUser.DeleteSubKey(@"Software\SamaiaTests", throwOnMissingSubKey: false);
    }

    [Fact]
    public void Register_writes_available_handler_without_taking_the_default()
    {
        // Another app already owns .mp3 and offers itself in "Open with".
        using (var mp3 = _root.CreateSubKey(@"Software\Classes\.mp3"))
        {
            mp3.SetValue("", "OtherPlayer.mp3");
            using var owp = mp3.CreateSubKey("OpenWithProgids");
            owp.SetValue("OtherPlayer.mp3", Array.Empty<byte>(), RegistryValueKind.None);
        }
        var fa = new FileAssociations(_root);
        Assert.False(fa.IsRegistered(Exe));

        fa.Register(Exe, Exts, "Audio file", "Offline audio player");

        Assert.True(fa.IsRegistered(Exe));
        Assert.False(fa.IsRegistered(@"D:\Moved\Samaia.exe"));
        Assert.Equal("\"C:\\Apps\\Samaia\\Samaia.exe\" \"%1\"",
            _root.OpenSubKey($@"Software\Classes\{FileAssociations.ProgId}\shell\open\command")!.GetValue(""));
        using var mp3Key = _root.OpenSubKey(@"Software\Classes\.mp3")!;
        Assert.Equal("OtherPlayer.mp3", mp3Key.GetValue("")); // default untouched
        Assert.Contains(FileAssociations.ProgId, mp3Key.OpenSubKey("OpenWithProgids")!.GetValueNames());
        Assert.Equal(FileAssociations.ProgId, _root.OpenSubKey(@"Software\Clients\Media\Samaia\Capabilities\FileAssociations")!.GetValue(".flac"));
        Assert.Equal(@"Software\Clients\Media\Samaia\Capabilities", _root.OpenSubKey(@"Software\RegisteredApplications")!.GetValue("Samaia"));

        fa.Unregister(Exe, Exts);

        Assert.False(fa.IsRegistered(Exe));
        Assert.Null(_root.OpenSubKey($@"Software\Classes\{FileAssociations.ProgId}"));
        Assert.Null(_root.OpenSubKey(@"Software\Clients\Media\Samaia\Capabilities"));
        Assert.Null(_root.OpenSubKey(@"Software\RegisteredApplications")!.GetValue("Samaia"));
        using var after = _root.OpenSubKey(@"Software\Classes\.mp3\OpenWithProgids")!;
        Assert.Equal(["OtherPlayer.mp3"], after.GetValueNames()); // the other app's entry survives
    }
}
