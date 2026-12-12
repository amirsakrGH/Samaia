using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.Input;
using H.NotifyIcon;
using Samaia.App.Localization;
using Samaia.App.ViewModels;
using Samaia.Core.Models;
using Samaia.Core.Playback;
using Samaia.Platform.Windows.Media;
using MediaState = Samaia.Platform.Windows.Media.MediaState;
using Serilog;

namespace Samaia.App.Shell;

/// <summary>
/// Windows shell surfaces (spec 10.3/10.4): System Media Transport Controls and the tray icon with
/// minimize-to-tray. The tray icon stays visible while Samaia runs, so hidden playback always has a visible control.
/// All members run on the UI thread.
/// </summary>
public sealed class ShellIntegration : IDisposable
{
    readonly MainWindow _main;
    readonly MainViewModel _vm;
    readonly MediaSession? _media;
    readonly TaskbarIcon _tray;
    bool _trackPending;
    bool _disposed;

    public ShellIntegration(MainWindow main, MainViewModel vm)
    {
        _main = main;
        _vm = vm;
        try
        {
            _media = new MediaSession(new WindowInteropHelper(main).EnsureHandle());
            _media.Command += (_, c) => main.Dispatcher.BeginInvoke(() => OnMediaCommand(c));
        }
        catch (Exception e) { Log.Warning(e, "System media controls unavailable; media keys fall back to global hotkeys"); }

        _tray = new TaskbarIcon
        {
            IconSource = new BitmapImage(new Uri("pack://application:,,,/Samaia;component/Assets/Brand/Samaia.ico")),
            ToolTipText = Loc.Get("AppName"),
            MenuActivation = H.NotifyIcon.Core.PopupActivationMode.RightClick,
            NoLeftClickDelay = true,
            LeftClickCommand = new RelayCommand(ToggleVisible),
            ContextMenu = new ContextMenu(),
        };
        _tray.ContextMenu.Opened += (_, _) => BuildMenu(_tray.ContextMenu);
        _tray.ForceCreate(enablesEfficiencyMode: false); // Efficiency Mode lowers priority: never for an audio app

        vm.PropertyChanged += OnVmChanged;
        main.StateChanged += OnMainStateChanged;
        PublishState();
        QueueTrackUpdate();
    }

    void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MainViewModel.Status): PublishState(); break;
            case nameof(MainViewModel.NowTitle) or nameof(MainViewModel.NowArtist) or nameof(MainViewModel.NowAlbum) or nameof(MainViewModel.Artwork):
                QueueTrackUpdate();
                break;
            case nameof(MainViewModel.FlowDirection): _tray.ToolTipText = TrayTip(); break;
        }
    }

    void PublishState()
    {
        _media?.SetState(_vm.Player.CurrentPath is null ? MediaState.Closed : _vm.Status switch
        {
            PlaybackStatus.Playing => MediaState.Playing,
            PlaybackStatus.Paused => MediaState.Paused,
            PlaybackStatus.Loading => MediaState.Paused,
            _ => MediaState.Stopped,
        });
        _tray.ToolTipText = TrayTip();
    }

    string TrayTip()
    {
        var t = _vm.Player.CurrentPath is null ? Loc.Get("AppName") : $"{Loc.Get("AppName")} — {_vm.NowTitle}";
        return t.Length > 120 ? t[..120] : t; // shell limit is 128 chars
    }

    /// <summary>Title, artist and artwork change in quick succession on a track change: publish once.</summary>
    void QueueTrackUpdate()
    {
        if (_trackPending) return;
        _trackPending = true;
        _main.Dispatcher.BeginInvoke(async () =>
        {
            _trackPending = false;
            if (_disposed) return;
            _tray.ToolTipText = TrayTip();
            if (_media is null) return;
            try
            {
                if (_vm.Player.CurrentPath is null) await _media.SetTrackAsync(null, null, null, null);
                else await _media.SetTrackAsync(_vm.NowTitle, _vm.NowArtist, _vm.NowAlbum, _vm.ArtworkBytes);
            }
            catch (Exception e) { Log.Warning(e, "Publishing track to system media controls failed"); }
        }, System.Windows.Threading.DispatcherPriority.Background);
    }

    void OnMediaCommand(MediaCommand command)
    {
        switch (command)
        {
            case MediaCommand.Play when _vm.Status != PlaybackStatus.Playing:
            case MediaCommand.Pause when _vm.Status == PlaybackStatus.Playing:
                _vm.PlayPauseCommand.Execute(null);
                break;
            case MediaCommand.Stop: _vm.StopCommand.Execute(null); break;
            case MediaCommand.Next: _vm.NextCommand.Execute(null); break;
            case MediaCommand.Previous: _vm.PreviousCommand.Execute(null); break;
        }
    }

    // ---------- tray ----------

    bool PlayerVisible => _vm.Mode != PlayerMode.Full || (_main.IsVisible && _main.WindowState != WindowState.Minimized);

    void ToggleVisible()
    {
        if (PlayerVisible && _vm.Mode == PlayerMode.Full) HideToTray();
        else _main.BringToFront();
    }

    void HideToTray() => _main.Hide();

    void OnMainStateChanged(object? sender, EventArgs e)
    {
        if (_main.WindowState != WindowState.Minimized || !_vm.MinimizeToTray || _vm.Mode != PlayerMode.Full) return;
        // Stays Minimized while hidden (render loop idle); BringToFront restores it after showing.
        _main.Dispatcher.BeginInvoke(_main.Hide);
    }

    void BuildMenu(ContextMenu menu)
    {
        menu.Items.Clear();
        menu.FlowDirection = _vm.FlowDirection;
        menu.Items.Add(Item(PlayerVisible && _vm.Mode == PlayerMode.Full ? "S.TrayHide" : "S.TrayShow", ToggleVisible));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item(_vm.IsPlaying ? "S.Pause" : "S.Play", () => _vm.PlayPauseCommand.Execute(null)));
        menu.Items.Add(Item("S.Next", () => _vm.NextCommand.Execute(null)));
        menu.Items.Add(Item("S.Previous", () => _vm.PreviousCommand.Execute(null)));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("S.MiniPlayer", () => _vm.ShowMiniCommand.Execute(null)));
        menu.Items.Add(Item("S.Pill", () => _vm.ShowPillCommand.Execute(null)));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("S.Exit", () => _main.Close())); // the main window's Closing handler saves and shuts down
    }

    static MenuItem Item(string key, Action action)
    {
        var item = new MenuItem { Header = Loc.Get(key[2..]) };
        item.Click += (_, _) => action();
        return item;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _vm.PropertyChanged -= OnVmChanged;
        _main.StateChanged -= OnMainStateChanged;
        _media?.Dispose();
        _tray.Dispose(); // removes the icon immediately instead of leaving a ghost until hover
    }
}
