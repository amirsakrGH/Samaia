using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Samaia.Core.Updates;
using Samaia.Infrastructure.Updates;
using Serilog;

namespace Samaia.App.ViewModels;

/// <summary>
/// Update notice: one check about 10 s after start and then daily (opt-out in settings). An installed copy downloads the
/// verified installer, runs it silently and closes so it can be replaced; the installer starts Samaia again.
/// A portable copy (no uninstaller next to the exe) opens the release page instead.
/// </summary>
public sealed partial class MainViewModel
{
    static readonly TimeSpan FirstCheckDelay = TimeSpan.FromSeconds(10), CheckInterval = TimeSpan.FromHours(24);
    UpdateService? _updates;
    ReleaseInfo? _release;
    System.Windows.Threading.DispatcherTimer? _updateTimer;

    [ObservableProperty] bool _checkForUpdates;
    /// <summary>Version of the available update; non-null shows the notice.</summary>
    [ObservableProperty] string? _updateVersion;
    [ObservableProperty] string? _updatePercent;
    [ObservableProperty] bool _isUpdating;
    [ObservableProperty] bool _updateFailed;

    /// <summary>Raised once the installer has started: the app must close so its files can be replaced.</summary>
    public event EventHandler? ExitForUpdateRequested;

    public string AppVersion => CurrentVersion.ToString(3);
    public bool IsInstalledCopy { get; } = File.Exists(Path.Combine(AppContext.BaseDirectory, "unins000.exe"));
    static Version CurrentVersion => typeof(MainViewModel).Assembly.GetName().Version ?? new Version(0, 0, 0);

    static string UpdateFolder => Path.Combine(Path.GetTempPath(), "Samaia-update");

    void StartUpdateChecks()
    {
        // The installer of the last update (if any) has finished by now: don't leave ~50 MB behind in %TEMP%.
        try { if (Directory.Exists(UpdateFolder)) Directory.Delete(UpdateFolder, recursive: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Debug(e, "Old update download not removed"); }
        _syncing = true;
        CheckForUpdates = _settings.CheckForUpdates;
        _syncing = false;
        _updateTimer = new System.Windows.Threading.DispatcherTimer { Interval = CheckInterval };
        _updateTimer.Tick += (_, _) => _ = CheckForUpdateAsync();
        _updateTimer.Start();
        _ = Task.Delay(FirstCheckDelay).ContinueWith(_ => Ui(() => _ = CheckForUpdateAsync()), TaskScheduler.Default);
    }

    partial void OnCheckForUpdatesChanged(bool value)
    {
        if (_syncing) return;
        UpdateSettings(s => s with { CheckForUpdates = value });
        if (value) _ = CheckForUpdateAsync();
    }

    async Task CheckForUpdateAsync()
    {
        if (!CheckForUpdates || IsUpdating) return;
        try
        {
            _updates ??= new UpdateService(UpdateService.CreateClient());
            var latest = await _updates.GetLatestAsync(CancellationToken.None);
            if (latest is null || !UpdatePolicy.IsNewer(latest.Version, CurrentVersion)) return;
            _release = latest;
            UpdateFailed = false;
            UpdateVersion = latest.Version.ToString(3);
            Log.Information("Update available: {Latest} (running {Current})", UpdateVersion, AppVersion);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException)
        {
            Log.Debug(e, "Update check skipped");
        }
    }

    [RelayCommand]
    void DismissUpdate()
    {
        if (!IsUpdating) UpdateVersion = null; // until the next daily check or start
    }

    [RelayCommand]
    async Task InstallUpdate()
    {
        if (_release is not { } release || IsUpdating) return;
        if (!IsInstalledCopy || release.Installer is not { Sha256: not null } installer)
        {
            OpenReleasePage();
            UpdateVersion = null;
            return;
        }
        IsUpdating = true;
        UpdateFailed = false;
        UpdatePercent = "0%";
        string path = Path.Combine(UpdateFolder, $"Samaia-Setup-{release.Version.ToString(3)}.exe");
        try
        {
            var progress = new Progress<double>(p => UpdatePercent = $"{(int)(p * 100)}%");
            await _updates!.DownloadAsync(installer, path, progress, CancellationToken.None);
            Log.Information("Starting the installer for {Version}", release.Version.ToString(3));
            // Silent: no wizard, no prompts; the installer closes anything still holding the files and starts Samaia again.
            Process.Start(new ProcessStartInfo(path, "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS") { UseShellExecute = false });
            ExitForUpdateRequested?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or InvalidDataException
                                      or UnauthorizedAccessException or Win32Exception)
        {
            Log.Warning(e, "Update failed");
            IsUpdating = false;
            UpdatePercent = null;
            UpdateFailed = true;
        }
    }

    static void OpenReleasePage()
    {
        try { Process.Start(new ProcessStartInfo(UpdatePolicy.ReleasesPage) { UseShellExecute = true }); }
        catch (Win32Exception e) { Log.Warning(e, "Release page could not be opened"); }
    }
}
