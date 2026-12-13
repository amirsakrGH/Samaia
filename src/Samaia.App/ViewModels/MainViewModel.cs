using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Samaia.App.Localization;
using Samaia.Audio.DSP;
using Samaia.Core.Audio;
using Samaia.Core.Errors;
using Samaia.Core.Library;
using Samaia.Core.Models;
using Samaia.Core.Persistence;
using Samaia.Core.Playback;
using Serilog;

namespace Samaia.App.ViewModels;

public sealed record DeviceChoice(string? Id, string Name);

/// <summary>Services the main view model needs; grouped so the constructor stays readable.</summary>
public sealed record MainServices(
    IAudioPlaybackService Engine, IAudioDeviceService Devices, ILibraryRepository Library, ILibraryScanner Scanner,
    ISettingsRepository SettingsStore, IHistoryRepository History, IBookmarkRepository Bookmarks, IPlaylistRepository Playlists,
    IMetadataReader Metadata, IAudioClipExporter Exporter, LoudnessNormalizer Loudness, PlayerController Player);

/// <summary>
/// Main player surface. Split by area into partial files (Library, Audio, Lists, NowPlaying).
/// All members run on the UI thread; slow work (DB, tags, artwork, export, loudness) is awaited off it.
/// </summary>
public sealed partial class MainViewModel : ObservableObject, IDisposable
{
    static readonly TimeSpan CheckpointInterval = TimeSpan.FromSeconds(10);

    readonly MainServices _s;
    readonly IAudioPlaybackService _engine;
    readonly DispatcherTimer _timer;
    DateTime _lastCheckpoint = DateTime.UtcNow;
    AppSettings _settings = new();
    bool _syncing; // true while the VM itself updates bound properties (suppresses write-back to the engine)

    public PlayerController Player => _s.Player;
    public ObservableCollection<DeviceChoice> Devices { get; } = [];

    [ObservableProperty] PlaybackStatus _status;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(SeekMaximum))] double _durationSeconds;
    // Slider with Maximum == Minimum draws its thumb at the far end; keep a non-zero range when idle.
    public double SeekMaximum => DurationSeconds > 0 ? DurationSeconds : 1;
    [ObservableProperty] double _positionSeconds;
    [ObservableProperty] string _positionText = "0:00";
    [ObservableProperty] string _durationText = "0:00";
    [ObservableProperty] double _volume = 0.8;
    [ObservableProperty] bool _isMuted;
    [ObservableProperty] DeviceChoice? _selectedDevice;
    [ObservableProperty] string? _errorMessage;
    [ObservableProperty] string? _statusMessage;
    [ObservableProperty] FlowDirection _flowDirection = FlowDirection.RightToLeft;

    /// <summary>Set by the view while the seek thumb is dragged, so the timer does not fight the user.</summary>
    public bool IsUserSeeking { get; set; }
    public AppSettings Settings => _settings;

    /// <summary>Raised once saved settings are applied to the view model (theme, mode, hotkeys can be set up).</summary>
    public event EventHandler? SettingsLoaded;

    public MainViewModel(MainServices services)
    {
        _s = services;
        _engine = services.Engine;
        _engine.StatusChanged += (_, s) => Ui(() => Status = s);
        _s.Devices.DevicesChanged += (_, _) => Ui(RefreshDevices);
        Player.CurrentChanged += (_, _) => OnCurrentChanged();
        Player.Error += (_, e) => ShowError(e.Kind, e.Path, e.Message);
        Player.BackgroundFault += (_, e) => Log.Warning(e, "Background persistence failed");
        Player.Queue.Changed += (_, _) => RefreshQueue();
        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(100), DispatcherPriority.Background, (_, _) => Tick(), Dispatcher.CurrentDispatcher);
        InitEqualizer();
    }

    public async Task InitializeAsync(IReadOnlyList<string> startupFiles)
    {
        _settings = await _s.SettingsStore.LoadAsync();
        ApplyLanguage(_settings.Language);
        _syncing = true;
        Volume = _settings.Volume;
        IsMuted = _settings.IsMuted;
        _syncing = false;
        _engine.Volume = (float)Volume;
        _engine.IsMuted = IsMuted;
        ApplyAudioSettings();
        ApplyVisualSettings();
        RefreshFileTypes();
        SettingsLoaded?.Invoke(this, EventArgs.Empty);
        RefreshDevices();
        await LoadLibraryAsync();
        _ = LoadListsAsync();
        if (startupFiles.Count > 0) await Player.OpenAsync(startupFiles, playNow: true);
        else await Player.RestoreSessionAsync();
        _timer.Start();
        StartUpdateChecks();
    }

    /// <summary>Files handed over by Explorer / a second instance / drag and drop.</summary>
    public Task OpenFilesAsync(IReadOnlyList<string> paths) => Player.OpenAsync(paths, playNow: true);

    public async Task ShutdownAsync()
    {
        _timer.Stop();
        _scanCts?.Cancel();
        _exportCts?.Cancel();
        await Player.SaveSessionAsync();
        await CheckpointHistoryAsync();
        await SaveSettingsAsync();
    }

    Task SaveSettingsAsync()
    {
        _settings = _settings with { Volume = Volume, IsMuted = IsMuted, OutputDeviceId = SelectedDevice?.Id };
        return _s.SettingsStore.SaveAsync(_settings);
    }

    void UpdateSettings(Func<AppSettings, AppSettings> change)
    {
        _settings = change(_settings);
        _ = Guard(SaveSettingsAsync(), "Saving settings");
    }

    void Tick()
    {
        var pos = _engine.Position;
        var dur = Player.CurrentDuration;
        if (!IsUserSeeking)
        {
            _syncing = true;
            PositionSeconds = pos.TotalSeconds;
            _syncing = false;
        }
        PositionText = Format(pos);
        DurationText = Format(dur);
        UpdateLyrics(pos);
        UpdateSleepTimer();
        if (Status == PlaybackStatus.Playing && DateTime.UtcNow - _lastCheckpoint > CheckpointInterval)
        {
            _lastCheckpoint = DateTime.UtcNow;
            _ = Player.SaveSessionAsync();
            _ = CheckpointHistoryAsync();
        }
    }

    public static string Format(TimeSpan t) => t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");

    partial void OnPositionSecondsChanged(double value)
    {
        if (!_syncing && !IsUserSeeking) Player.Seek(TimeSpan.FromSeconds(value));
    }

    /// <summary>Called by the view when the user releases the seek thumb.</summary>
    public void CommitSeek()
    {
        IsUserSeeking = false;
        Player.Seek(TimeSpan.FromSeconds(PositionSeconds));
    }

    partial void OnVolumeChanged(double value) { if (!_syncing) ApplyVolume(); }
    partial void OnIsMutedChanged(bool value) { if (!_syncing) _engine.IsMuted = value; }

    void ApplyVolume() => _engine.Volume = (float)(Volume * _sleepFade);

    partial void OnSelectedDeviceChanged(DeviceChoice? value)
    {
        if (_syncing || value is null) return;
        _engine.OutputDeviceId = value.Id;
        UpdateSettings(s => s with { OutputDeviceId = value.Id });
    }

    void RefreshDevices()
    {
        IReadOnlyList<AudioDeviceInfo> list;
        try { list = _s.Devices.GetOutputDevices(); }
        catch (Exception e) { Log.Warning(e, "Device enumeration failed"); list = []; }
        _syncing = true;
        Devices.Clear();
        Devices.Add(new DeviceChoice(null, Loc.Get("DefaultDevice")));
        foreach (var d in list) Devices.Add(new DeviceChoice(d.Id, d.Name));
        // A saved device that is gone falls back to the Windows default (device-change recovery).
        var match = Devices.FirstOrDefault(d => d.Id == _settings.OutputDeviceId) ?? Devices[0];
        SelectedDevice = match;
        _syncing = false;
        if (_engine.OutputDeviceId != match.Id) _engine.OutputDeviceId = match.Id;
    }

    [RelayCommand]
    void ToggleLanguage()
    {
        var lang = _settings.Language == AppLanguage.Arabic ? AppLanguage.English : AppLanguage.Arabic;
        ApplyLanguage(lang);
        UpdateSettings(s => s with { Language = lang });
        RefreshDevices(); // the "default device" label is localized
        RefreshBrowseKeys();
        RefreshLoopText();
    }

    void ApplyLanguage(AppLanguage lang)
    {
        Loc.Apply(lang);
        FlowDirection = Loc.FlowDirection;
        if (Player.CurrentPath is null) NowTitle = Loc.Get("NothingPlaying");
    }

    [RelayCommand] void PlayPause() => Player.PlayPause();
    [RelayCommand] Task Stop() => Player.StopAsync();
    [RelayCommand] Task Next() => Player.NextAsync();
    [RelayCommand] Task Previous() => Player.PreviousAsync();
    [RelayCommand] void ToggleMute() => IsMuted = !IsMuted;
    [RelayCommand] void SkipBack() => SkipBy(-10);
    [RelayCommand] void SkipForward() => SkipBy(10);

    void SkipBy(double seconds)
    {
        if (Player.CurrentPath is null) return;
        var target = _engine.Position + TimeSpan.FromSeconds(seconds);
        if (target < TimeSpan.Zero) target = TimeSpan.Zero;
        if (Player.CurrentDuration > TimeSpan.Zero && target > Player.CurrentDuration) target = Player.CurrentDuration;
        Player.Seek(target);
    }

    void ShowError(SamaiaErrorKind kind, string? path, string detail)
    {
        string what = Loc.Get("Err." + (Enum.IsDefined(kind) ? kind.ToString() : "Generic"));
        ErrorMessage = path is null ? what : $"{what}: {Path.GetFileName(path)}";
        Log.Warning("Playback error {Kind} for {Path}: {Detail}", kind, path, detail);
    }

    [RelayCommand] void DismissError() => ErrorMessage = null;

    async Task Guard(Task task, string what)
    {
        try { await task; }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            Log.Error(e, "{What} failed", what);
            ErrorMessage = $"{Loc.Get("Err.Generic")}: {e.Message}";
        }
    }

    static void Ui(Action a) => Application.Current?.Dispatcher.BeginInvoke(a);

    public void Dispose()
    {
        _timer.Stop();
        Player.Dispose();
    }
}
