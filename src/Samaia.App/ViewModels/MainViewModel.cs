using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Samaia.Core.Errors;
using Samaia.Core.Library;
using Samaia.Core.Models;
using Samaia.Core.Persistence;
using Samaia.Core.Playback;
using Serilog;

namespace Samaia.App.ViewModels;

public sealed record DeviceChoice(string? Id, string Name);

/// <summary>Minimal M1 player surface: transport, seek, volume, device, library, scan, queue, errors.</summary>
public sealed partial class MainViewModel : ObservableObject, IDisposable
{
    static readonly TimeSpan CheckpointInterval = TimeSpan.FromSeconds(10);

    readonly IAudioPlaybackService _engine;
    readonly IAudioDeviceService _devices;
    readonly ILibraryRepository _library;
    readonly ILibraryScanner _scanner;
    readonly ISettingsRepository _settingsStore;
    readonly DispatcherTimer _timer;
    DateTime _lastCheckpoint = DateTime.UtcNow;
    CancellationTokenSource? _scanCts;
    AppSettings _settings = new();
    bool _syncingFromEngine;

    public PlayerController Player { get; }
    public ObservableCollection<Track> Tracks { get; } = [];
    public ObservableCollection<string> QueueItems { get; } = [];
    public ObservableCollection<DeviceChoice> Devices { get; } = [];

    [ObservableProperty] PlaybackStatus _status;
    [ObservableProperty] string _nowPlaying = "لا يوجد تشغيل";
    [ObservableProperty] double _durationSeconds;
    [ObservableProperty] double _positionSeconds;
    [ObservableProperty] string _positionText = "0:00 / 0:00";
    [ObservableProperty] double _volume = 0.8;
    [ObservableProperty] bool _isMuted;
    [ObservableProperty] DeviceChoice? _selectedDevice;
    [ObservableProperty] int _queueIndex = -1;
    [ObservableProperty] bool _isScanning;
    [ObservableProperty] string _scanStatus = "";
    [ObservableProperty] string? _errorMessage;

    /// <summary>Set by the view while the seek thumb is dragged, so the timer does not fight the user.</summary>
    public bool IsUserSeeking { get; set; }

    public MainViewModel(IAudioPlaybackService engine, IAudioDeviceService devices, ILibraryRepository library,
        ILibraryScanner scanner, ISettingsRepository settingsStore, PlayerController player)
    {
        _engine = engine;
        _devices = devices;
        _library = library;
        _scanner = scanner;
        _settingsStore = settingsStore;
        Player = player;

        _engine.StatusChanged += (_, s) => Ui(() => Status = s);
        _devices.DevicesChanged += (_, _) => Ui(RefreshDevices);
        Player.CurrentChanged += (_, _) => OnCurrentChanged();
        Player.Error += (_, e) => ShowError(e.Kind, e.Path, e.Message);
        Player.BackgroundFault += (_, e) => Log.Warning(e, "Background persistence failed");
        Player.Queue.Changed += (_, _) => RefreshQueue();

        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Background, (_, _) => Tick(), Dispatcher.CurrentDispatcher);
    }

    public AppSettings Settings => _settings;

    public async Task InitializeAsync(IReadOnlyList<string> startupFiles)
    {
        _settings = await _settingsStore.LoadAsync();
        _syncingFromEngine = true;
        Volume = _settings.Volume;
        IsMuted = _settings.IsMuted;
        _syncingFromEngine = false;
        _engine.Volume = (float)Volume;
        _engine.IsMuted = IsMuted;
        RefreshDevices();
        await LoadTracksAsync();
        if (startupFiles.Count > 0) await Player.OpenAsync(startupFiles, playNow: true);
        else await Player.RestoreSessionAsync();
        _timer.Start();
    }

    /// <summary>Files handed over by Explorer / a second instance.</summary>
    public Task OpenFilesAsync(IReadOnlyList<string> paths) => Player.OpenAsync(paths, playNow: true);

    public async Task ShutdownAsync()
    {
        _timer.Stop();
        _scanCts?.Cancel();
        await Player.SaveSessionAsync();
        _settings = _settings with { Volume = Volume, IsMuted = IsMuted, OutputDeviceId = SelectedDevice?.Id };
        await _settingsStore.SaveAsync(_settings);
    }

    void Tick()
    {
        var pos = _engine.Position;
        var dur = Player.CurrentDuration;
        if (!IsUserSeeking)
        {
            _syncingFromEngine = true;
            PositionSeconds = pos.TotalSeconds;
            _syncingFromEngine = false;
        }
        PositionText = $"{Format(pos)} / {Format(dur)}";
        if (Status == PlaybackStatus.Playing && DateTime.UtcNow - _lastCheckpoint > CheckpointInterval)
        {
            _lastCheckpoint = DateTime.UtcNow;
            _ = Player.SaveSessionAsync();
        }
    }

    public static string Format(TimeSpan t) => t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");

    partial void OnPositionSecondsChanged(double value)
    {
        if (!_syncingFromEngine && !IsUserSeeking) Player.Seek(TimeSpan.FromSeconds(value));
    }

    /// <summary>Called by the view when the user releases the seek thumb.</summary>
    public void CommitSeek()
    {
        IsUserSeeking = false;
        Player.Seek(TimeSpan.FromSeconds(PositionSeconds));
    }

    partial void OnVolumeChanged(double value) { if (!_syncingFromEngine) _engine.Volume = (float)value; }
    partial void OnIsMutedChanged(bool value) { if (!_syncingFromEngine) _engine.IsMuted = value; }

    partial void OnSelectedDeviceChanged(DeviceChoice? value)
    {
        if (_syncingFromEngine || value is null) return;
        _engine.OutputDeviceId = value.Id;
        _settings = _settings with { OutputDeviceId = value.Id };
        _ = _settingsStore.SaveAsync(_settings);
    }

    void RefreshDevices()
    {
        IReadOnlyList<AudioDeviceInfo> list;
        try { list = _devices.GetOutputDevices(); }
        catch (Exception e) { Log.Warning(e, "Device enumeration failed"); list = []; }
        _syncingFromEngine = true;
        Devices.Clear();
        Devices.Add(new DeviceChoice(null, "الجهاز الافتراضي لويندوز"));
        foreach (var d in list) Devices.Add(new DeviceChoice(d.Id, d.Name));
        // A saved device that is gone falls back to the Windows default (spec: device-change recovery).
        string? wanted = _settings.OutputDeviceId;
        var match = Devices.FirstOrDefault(d => d.Id == wanted) ?? Devices[0];
        SelectedDevice = match;
        _syncingFromEngine = false;
        if (_engine.OutputDeviceId != match.Id) _engine.OutputDeviceId = match.Id;
    }

    void OnCurrentChanged()
    {
        var path = Player.CurrentPath;
        DurationSeconds = Player.CurrentDuration.TotalSeconds;
        NowPlaying = path is null ? "لا يوجد تشغيل" : Tracks.FirstOrDefault(t => string.Equals(t.Path, path, StringComparison.OrdinalIgnoreCase))?.Title ?? Path.GetFileNameWithoutExtension(path);
        if (path is not null) ErrorMessage = null;
    }

    void RefreshQueue()
    {
        QueueItems.Clear();
        foreach (var p in Player.Queue.Items) QueueItems.Add(Path.GetFileName(p));
        QueueIndex = -1; // Clear() dropped the selection; force a change notification even when the index is the same
        QueueIndex = Player.Queue.CurrentIndex;
    }

    async Task LoadTracksAsync()
    {
        var tracks = await _library.GetTracksAsync();
        Tracks.Clear();
        foreach (var t in tracks) Tracks.Add(t);
    }

    [RelayCommand] void PlayPause() => Player.PlayPause();
    [RelayCommand] Task Stop() => Player.StopAsync();
    [RelayCommand] Task Next() => Player.NextAsync();
    [RelayCommand] Task Previous() => Player.PreviousAsync();
    [RelayCommand] void ToggleMute() => IsMuted = !IsMuted;

    /// <summary>Plays a library track with the visible library order as the queue.</summary>
    [RelayCommand]
    Task PlayTrack(Track? track)
    {
        if (track is null) return Task.CompletedTask;
        var paths = Tracks.Where(t => t.IsAvailable).Select(t => t.Path).ToList();
        int index = paths.FindIndex(p => p == track.Path);
        return index < 0 ? Task.CompletedTask : Player.ReplaceQueueAsync(paths, index);
    }

    [RelayCommand] Task PlayQueueItem(int index) => index >= 0 && index < Player.Queue.Items.Count ? Player.PlayAtAsync(index) : Task.CompletedTask;

    [RelayCommand]
    async Task OpenFiles()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Multiselect = true,
            Title = "فتح ملفات صوتية",
            Filter = "ملفات صوتية|" + string.Join(';', AudioFormats.Extensions.Select(e => "*" + e)) + "|كل الملفات|*.*",
        };
        if (dialog.ShowDialog() == true) await Player.OpenAsync(dialog.FileNames, playNow: true);
    }

    [RelayCommand]
    async Task AddFolder()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "إضافة مجلد إلى المكتبة" };
        if (dialog.ShowDialog() != true) return;
        try
        {
            var folder = await _library.AddFolderAsync(dialog.FolderName);
            await ScanAsync([folder]);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Log.Error(e, "Adding folder failed");
            ShowError(SamaiaErrorKind.DatabaseError, dialog.FolderName, e.Message);
        }
    }

    [RelayCommand]
    async Task Rescan()
    {
        try { await ScanAsync(await _library.GetFoldersAsync()); }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Log.Error(e, "Rescan failed");
            ShowError(SamaiaErrorKind.DatabaseError, null, e.Message);
        }
    }

    [RelayCommand] void CancelScan() => _scanCts?.Cancel();

    async Task ScanAsync(IReadOnlyList<LibraryFolder> folders)
    {
        if (IsScanning) return;
        IsScanning = true;
        _scanCts = new CancellationTokenSource();
        var progress = new Progress<ScanProgress>(p => ScanStatus = $"جارٍ الفحص… {p.FilesSeen} ملف، قُرئ {p.FilesRead}");
        int added = 0, updated = 0, missing = 0, unreadable = 0;
        try
        {
            foreach (var f in folders)
            {
                var r = await _scanner.ScanAsync(f, fullRescan: false, progress, _scanCts.Token);
                added += r.Added; updated += r.Updated; missing += r.MarkedUnavailable; unreadable += r.Unreadable;
            }
            ScanStatus = $"اكتمل الفحص: {added} جديد، {updated} محدَّث، {missing} غير متاح، {unreadable} تعذّرت قراءته";
        }
        catch (OperationCanceledException) { ScanStatus = "أُلغي الفحص"; }
        finally
        {
            IsScanning = false;
            _scanCts.Dispose();
            _scanCts = null;
        }
        await LoadTracksAsync();
    }

    void ShowError(SamaiaErrorKind kind, string? path, string detail)
    {
        string what = kind switch
        {
            SamaiaErrorKind.FileNotFound => "الملف غير موجود",
            SamaiaErrorKind.PermissionDenied => "لا توجد صلاحية لقراءة الملف",
            SamaiaErrorKind.CorruptFile => "الملف تالف أو لا يمكن قراءته",
            SamaiaErrorKind.UnsupportedFormat => "صيغة الملف غير مدعومة",
            SamaiaErrorKind.MissingCodec => "برنامج فك الترميز اللازم غير مثبت في ويندوز",
            SamaiaErrorKind.DeviceUnavailable => "جهاز الصوت غير متاح",
            SamaiaErrorKind.DatabaseError => "تعذّر حفظ البيانات",
            _ => "خطأ",
        };
        ErrorMessage = path is null ? what : $"{what}: {Path.GetFileName(path)}";
        Log.Warning("Playback error {Kind} for {Path}: {Detail}", kind, path, detail);
    }

    static void Ui(Action a) => System.Windows.Application.Current?.Dispatcher.BeginInvoke(a);

    public void Dispose()
    {
        _timer.Stop();
        Player.Dispose();
    }
}
