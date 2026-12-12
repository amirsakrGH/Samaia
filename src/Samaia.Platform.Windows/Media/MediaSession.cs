using Windows.Media;
using Windows.Storage.Streams;

namespace Samaia.Platform.Windows.Media;

public enum MediaCommand { Play, Pause, Stop, Next, Previous }

public enum MediaState { Closed, Stopped, Playing, Paused }

/// <summary>
/// Windows System Media Transport Controls for a desktop window: media keys, the volume flyout / Quick Settings
/// media card and the lock screen. Commands arrive on a thread-pool thread; callers marshal them.
/// </summary>
public sealed class MediaSession : IDisposable
{
    readonly SystemMediaTransportControls _smtc;
    int _artVersion;
    bool _disposed;

    public event EventHandler<MediaCommand>? Command;

    public MediaSession(IntPtr hwnd)
    {
        _smtc = SystemMediaTransportControlsInterop.GetForWindow(hwnd);
        _smtc.IsPlayEnabled = _smtc.IsPauseEnabled = _smtc.IsStopEnabled = true;
        _smtc.IsNextEnabled = _smtc.IsPreviousEnabled = true;
        _smtc.IsEnabled = true;
        _smtc.PlaybackStatus = MediaPlaybackStatus.Closed;
        _smtc.ButtonPressed += OnButtonPressed;
    }

    void OnButtonPressed(SystemMediaTransportControls sender, SystemMediaTransportControlsButtonPressedEventArgs args)
    {
        MediaCommand? cmd = args.Button switch
        {
            SystemMediaTransportControlsButton.Play => MediaCommand.Play,
            SystemMediaTransportControlsButton.Pause => MediaCommand.Pause,
            SystemMediaTransportControlsButton.Stop => MediaCommand.Stop,
            SystemMediaTransportControlsButton.Next => MediaCommand.Next,
            SystemMediaTransportControlsButton.Previous => MediaCommand.Previous,
            _ => null,
        };
        if (cmd is { } c) Command?.Invoke(this, c);
    }

    public void SetState(MediaState state)
    {
        if (_disposed) return;
        _smtc.PlaybackStatus = state switch
        {
            MediaState.Playing => MediaPlaybackStatus.Playing,
            MediaState.Paused => MediaPlaybackStatus.Paused,
            MediaState.Stopped => MediaPlaybackStatus.Stopped,
            _ => MediaPlaybackStatus.Closed,
        };
    }

    /// <summary>Publishes track details. <paramref name="artwork"/> is the encoded image (JPEG/PNG) or null.</summary>
    public async Task SetTrackAsync(string? title, string? artist, string? album, byte[]? artwork)
    {
        if (_disposed) return;
        int version = ++_artVersion;
        var updater = _smtc.DisplayUpdater;
        if (title is null)
        {
            updater.ClearAll();
            updater.Update();
            return;
        }
        updater.Type = MediaPlaybackType.Music;
        updater.MusicProperties.Title = title;
        updater.MusicProperties.Artist = artist ?? "";
        updater.MusicProperties.AlbumTitle = album ?? "";
        RandomAccessStreamReference? thumb = null;
        if (artwork is { Length: > 0 })
        {
            var stream = new InMemoryRandomAccessStream();
            using (var writer = new DataWriter(stream.GetOutputStreamAt(0)))
            {
                writer.WriteBytes(artwork);
                await writer.StoreAsync();
                await writer.FlushAsync();
                writer.DetachStream();
            }
            thumb = RandomAccessStreamReference.CreateFromStream(stream);
        }
        if (_disposed || version != _artVersion) return; // a newer track arrived while the image was copied
        updater.Thumbnail = thumb;
        updater.Update();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _smtc.ButtonPressed -= OnButtonPressed;
        try
        {
            _smtc.DisplayUpdater.ClearAll();
            _smtc.DisplayUpdater.Update();
            _smtc.PlaybackStatus = MediaPlaybackStatus.Closed;
            _smtc.IsEnabled = false;
        }
        catch (Exception) { /* shell already gone during logoff; nothing to clean */ }
    }
}
