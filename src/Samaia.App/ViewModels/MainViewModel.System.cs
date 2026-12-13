using System.IO;
using System.Security;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Samaia.App.Localization;
using Samaia.Core.Library;
using Samaia.Platform.Windows.Shell;
using Serilog;

namespace Samaia.App.ViewModels;

/// <summary>Windows integration settings (M4): file-type registration and the Default Apps link.</summary>
public sealed partial class MainViewModel
{
    // .mp4 is mostly video: offering Samaia in "Open with" for every movie would be noise. It still plays when opened.
    internal static IEnumerable<string> RegisteredExtensions => AudioFormats.Extensions.Where(e => e != ".mp4");
    static string ExePath => Environment.ProcessPath ?? "";

    [ObservableProperty] bool _fileTypesRegistered;

    void RefreshFileTypes()
    {
        try { FileTypesRegistered = FileAssociations.ForCurrentUser().IsRegistered(ExePath); }
        catch (Exception e) when (e is SecurityException or IOException or UnauthorizedAccessException) { FileTypesRegistered = false; }
    }

    [RelayCommand]
    void RegisterFileTypes() => ChangeFileTypes(fa => fa.Register(ExePath, RegisteredExtensions, Loc.Get("FileTypeName"), Loc.Get("AppDescription")));

    [RelayCommand]
    void UnregisterFileTypes() => ChangeFileTypes(fa => fa.Unregister(ExePath, RegisteredExtensions));

    void ChangeFileTypes(Action<FileAssociations> change)
    {
        try { change(FileAssociations.ForCurrentUser()); }
        catch (Exception e) when (e is SecurityException or IOException or UnauthorizedAccessException)
        {
            Log.Error(e, "File type registration failed");
            ErrorMessage = Loc.Get("Msg.FileTypesFailed");
        }
        RefreshFileTypes();
    }

    [RelayCommand]
    void OpenDefaultApps()
    {
        try { FileAssociations.OpenDefaultAppsSettings(); }
        catch (System.ComponentModel.Win32Exception e)
        {
            Log.Warning(e, "Default Apps settings could not be opened");
            ErrorMessage = Loc.Get("Msg.DefaultAppsFailed");
        }
    }
}
