using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Samaia.App.Localization;
using Samaia.Core.Audio;
using Samaia.Core.Errors;
using Samaia.Core.Playback;
using Serilog;

namespace Samaia.App.ViewModels;

public sealed partial class EqBand(MainViewModel owner, string label) : ObservableObject
{
    public string Label { get; } = label;
    [ObservableProperty] float _gain;
    partial void OnGainChanged(float value) => owner.OnEqChanged();
}

public sealed partial class MainViewModel
{
    readonly SleepTimer _sleep = new();
    double _sleepFade = 1.0;
    TimeSpan? _loopA;
    CancellationTokenSource? _exportCts;

    public static IReadOnlyList<double> SpeedPresets { get; } = [0.5, 0.75, 1.0, 1.25, 1.5, 1.75, 2.0, 2.5];
    public static IReadOnlyList<int> SleepPresets => SleepTimer.PresetMinutes;
    public ObservableCollection<EqBand> EqBands { get; } = [];

    [ObservableProperty] double _speed = 1.0;
    [ObservableProperty] bool _eqEnabled;
    [ObservableProperty] bool _normalizationEnabled;
    [ObservableProperty] double _crossfadeSeconds;
    [ObservableProperty] bool _recitationMode;
    [ObservableProperty] string? _loopText;
    [ObservableProperty] bool _isLooping;
    [ObservableProperty] bool _isExporting;
    [ObservableProperty] string? _sleepText;
    [ObservableProperty] bool _historyEnabled = true;
    [ObservableProperty] bool _resumeEnabled = true;
    [ObservableProperty] int _resumeMinMinutes = 10;
    [ObservableProperty] bool _autoResumeOnStart;

    void InitEqualizer()
    {
        foreach (var hz in EqualizerSettings.BandHz)
            EqBands.Add(new EqBand(this, hz >= 1000 ? $"{hz / 1000:0.#}k" : $"{hz:0.#}"));
    }

    void ApplyAudioSettings()
    {
        _syncing = true;
        Speed = _settings.PlaybackSpeed;
        EqEnabled = _settings.EqualizerEnabled;
        NormalizationEnabled = _settings.NormalizationEnabled;
        CrossfadeSeconds = _settings.CrossfadeSeconds;
        RecitationMode = _settings.RecitationMode;
        HistoryEnabled = _settings.HistoryEnabled;
        ResumeEnabled = _settings.ResumeEnabled;
        ResumeMinMinutes = _settings.ResumeMinMinutes;
        AutoResumeOnStart = _settings.AutoResumePlaybackOnStart;
        var gains = _settings.EqualizerGainsDb is { Length: 10 } g ? g : new float[10];
        for (int i = 0; i < EqBands.Count; i++) EqBands[i].Gain = gains[i];
        _syncing = false;
        _engine.Tempo = Speed;
        _engine.NormalizationEnabled = NormalizationEnabled;
        _engine.CrossfadeSeconds = _settings.EffectiveCrossfadeSeconds;
        PushEqualizer();
    }

    partial void OnSpeedChanged(double value)
    {
        if (_syncing) return;
        _engine.Tempo = value;
        UpdateSettings(s => s with { PlaybackSpeed = value });
    }

    [RelayCommand] void SetSpeed(double value) => Speed = value;

    internal void OnEqChanged()
    {
        if (_syncing) return;
        PushEqualizer();
        UpdateSettings(s => s with { EqualizerGainsDb = EqBands.Select(b => b.Gain).ToArray() });
    }

    partial void OnEqEnabledChanged(bool value)
    {
        if (_syncing) return;
        PushEqualizer();
        UpdateSettings(s => s with { EqualizerEnabled = value });
    }

    void PushEqualizer() => _engine.Equalizer = new EqualizerSettings(EqBands.Select(b => b.Gain).ToArray(), EqEnabled);

    [RelayCommand]
    void ApplyEqPreset(string? name)
    {
        if (name is null || !EqualizerSettings.Presets.TryGetValue(name, out var preset)) return;
        _syncing = true;
        for (int i = 0; i < EqBands.Count; i++) EqBands[i].Gain = preset.GainsDb[i];
        EqEnabled = name != "flat";
        _syncing = false;
        OnEqChanged();
        UpdateSettings(s => s with { EqualizerEnabled = EqEnabled });
    }

    partial void OnNormalizationEnabledChanged(bool value)
    {
        if (_syncing) return;
        _engine.NormalizationEnabled = value;
        UpdateSettings(s => s with { NormalizationEnabled = value });
        if (value) EnsureLoudness();
    }

    /// <summary>Measures (once, in the background) the current and the next file, then tells the engine.</summary>
    void EnsureLoudness()
    {
        if (!NormalizationEnabled) return;
        foreach (var p in new[] { Player.CurrentPath, Player.Queue.TryPeekNext(out var n) ? n : null })
            if (p is not null) _ = Guard(_s.Loudness.EnsureAsync(p, ready => _engine.RefreshTrackGain(ready)), "Loudness analysis");
    }

    partial void OnCrossfadeSecondsChanged(double value)
    {
        if (_syncing) return;
        UpdateSettings(s => s with { CrossfadeSeconds = Math.Round(value) });
        _engine.CrossfadeSeconds = _settings.EffectiveCrossfadeSeconds;
    }

    partial void OnRecitationModeChanged(bool value)
    {
        if (_syncing) return;
        UpdateSettings(s => s with { RecitationMode = value });
        _engine.CrossfadeSeconds = _settings.EffectiveCrossfadeSeconds; // recitation: never overlap
    }

    partial void OnHistoryEnabledChanged(bool value) { if (!_syncing) UpdateSettings(s => s with { HistoryEnabled = value }); }
    partial void OnResumeEnabledChanged(bool value) { if (!_syncing) UpdateSettings(s => s with { ResumeEnabled = value }); }
    partial void OnResumeMinMinutesChanged(int value) { if (!_syncing) UpdateSettings(s => s with { ResumeMinMinutes = Math.Clamp(value, 1, 600) }); }
    partial void OnAutoResumeOnStartChanged(bool value) { if (!_syncing) UpdateSettings(s => s with { AutoResumePlaybackOnStart = value }); }

    // ---- A–B loop ----

    [RelayCommand]
    void SetLoopA()
    {
        if (Player.CurrentPath is null) return;
        _loopA = _engine.Position;
        _engine.ClearLoop();
        IsLooping = false;
        LoopText = Loc.Format("Msg.LoopA", Format(_loopA.Value));
    }

    [RelayCommand]
    void SetLoopB()
    {
        if (Player.CurrentPath is null || _loopA is not { } a) return;
        var b = _engine.Position;
        if (b < a) (a, b) = (b, a);
        if (b - a < TimeSpan.FromMilliseconds(100)) { LoopText = Loc.Get("Msg.LoopTooShort"); return; }
        _engine.SetLoop(a, b);
        _loopA = a;
        _loopB = b;
        IsLooping = true;
        LoopText = Loc.Format("Msg.Loop", Format(a), Format(b));
    }

    TimeSpan? _loopB;

    /// <summary>Re-renders the loop status in the current language.</summary>
    void RefreshLoopText()
    {
        if (_loopA is { } a && _loopB is { } b) LoopText = Loc.Format("Msg.Loop", Format(a), Format(b));
        else if (_loopA is { } only) LoopText = Loc.Format("Msg.LoopA", Format(only));
    }

    [RelayCommand]
    void ClearLoop()
    {
        _engine.ClearLoop();
        _loopA = _loopB = null;
        IsLooping = false;
        LoopText = null;
    }

    /// <summary>The engine ends the loop on track change or when the user seeks outside it; mirror that.</summary>
    void SyncLoopState()
    {
        if (IsLooping && _engine.Loop is null) ClearLoop();
    }

    [RelayCommand]
    async Task ExportClip()
    {
        if (Player.CurrentPath is not { } source || _loopA is not { } a || _loopB is not { } b) return;
        bool mp3 = _s.Exporter.IsMp3EncoderAvailable;
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            FileName = $"{Path.GetFileNameWithoutExtension(source)} {Format(a).Replace(':', '.')}-{Format(b).Replace(':', '.')}",
            Filter = Loc.Get("Msg.WavFilter") + (mp3 ? "|" + Loc.Get("Msg.Mp3Filter") : ""),
            AddExtension = true,
        };
        if (dialog.ShowDialog() != true) return;
        var format = dialog.FilterIndex == 2 && mp3 ? ClipFormat.Mp3 : ClipFormat.Wav;
        string output = Path.ChangeExtension(dialog.FileName, format == ClipFormat.Mp3 ? ".mp3" : ".wav");
        if (!mp3 && dialog.FileName.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase)) StatusMessage = Loc.Get("Msg.NoMp3");

        IsExporting = true;
        _exportCts = new CancellationTokenSource();
        var progress = new Progress<double>(p => StatusMessage = Loc.Format("Msg.Exporting", p));
        try
        {
            await _s.Exporter.ExportAsync(source, a, b, output, format, progress, _exportCts.Token);
            StatusMessage = Loc.Format("Msg.Exported", Path.GetFileName(output));
        }
        catch (OperationCanceledException) { StatusMessage = Loc.Get("Msg.ExportCancelled"); }
        catch (SamaiaException e) { ShowError(e.Kind, source, e.Message); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Warning(e, "Export failed");
            ShowError(SamaiaErrorKind.PermissionDenied, output, e.Message);
        }
        finally
        {
            IsExporting = false;
            _exportCts.Dispose();
            _exportCts = null;
        }
    }

    [RelayCommand] void CancelExport() => _exportCts?.Cancel();

    // ---- Sleep timer (not persisted: off after restart) ----

    [RelayCommand]
    void StartSleep(int minutes)
    {
        _sleep.StartTimed(TimeSpan.FromMinutes(minutes), DateTime.UtcNow);
        Player.StopAfterCurrent = false;
        UpdateSleepTimer();
    }

    [RelayCommand]
    void SleepAtEndOfTrack()
    {
        _sleep.StartEndOfTrack();
        Player.StopAfterCurrent = true;
        SleepText = Loc.Get("Msg.SleepEnd");
        ResetSleepFade();
    }

    [RelayCommand]
    void CancelSleep()
    {
        _sleep.Cancel();
        Player.StopAfterCurrent = false;
        SleepText = null;
        ResetSleepFade();
    }

    void UpdateSleepTimer()
    {
        if (_sleep.Mode == SleepMode.EndOfTrack)
        {
            if (!Player.StopAfterCurrent) CancelSleep(); // the controller cleared it: the track ended
            return;
        }
        if (_sleep.Mode != SleepMode.Timed) return;
        var now = DateTime.UtcNow;
        var (factor, expired) = _sleep.Evaluate(now);
        if (expired)
        {
            Log.Information("Sleep timer expired; pausing");
            if (_engine.Status == PlaybackStatus.Playing) Player.PlayPause(); // never resume a player the user already paused
            SleepText = null;
            // Restore the user's volume after the pause fade has completed (the engine ramps it).
            _ = Task.Delay(300).ContinueWith(_ => Ui(ResetSleepFade), TaskScheduler.Default);
            return;
        }
        if (Math.Abs(factor - _sleepFade) > 0.001) { _sleepFade = factor; ApplyVolume(); }
        SleepText = Loc.Format("Msg.SleepIn", Format(_sleep.Remaining(now) ?? TimeSpan.Zero));
    }

    void ResetSleepFade()
    {
        _sleepFade = 1.0;
        ApplyVolume();
    }
}
