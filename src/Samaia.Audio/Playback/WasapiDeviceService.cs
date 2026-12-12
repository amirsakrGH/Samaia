using NAudio.CoreAudioApi;
using Samaia.Core.Playback;

namespace Samaia.Audio.Playback;

/// <summary>Render-endpoint enumeration with native change notifications (no polling).</summary>
public sealed class WasapiDeviceService : IAudioDeviceService, IDisposable
{
    readonly MMDeviceEnumerator _enumerator = new();
    readonly MMDeviceNotificationClient _notifications;

    public WasapiDeviceService()
    {
        _notifications = _enumerator.CreateNotificationClient(useSynchronizationContext: false);
        _notifications.DefaultDeviceChanged += (_, _) => DevicesChanged?.Invoke(this, EventArgs.Empty);
        _notifications.DeviceAdded += (_, _) => DevicesChanged?.Invoke(this, EventArgs.Empty);
        _notifications.DeviceRemoved += (_, _) => DevicesChanged?.Invoke(this, EventArgs.Empty);
        _notifications.DeviceStateChanged += (_, _) => DevicesChanged?.Invoke(this, EventArgs.Empty);
    }

    public event EventHandler? DevicesChanged;

    public IReadOnlyList<AudioDeviceInfo> GetOutputDevices()
    {
        string? defaultId = null;
        if (_enumerator.TryGetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia, out var def))
            using (def) defaultId = def.ID;
        var list = new List<AudioDeviceInfo>();
        foreach (var d in _enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
            using (d) list.Add(new AudioDeviceInfo(d.ID, d.FriendlyName, d.ID == defaultId));
        return list;
    }

    public void Dispose()
    {
        _notifications.Dispose();
        _enumerator.Dispose();
    }
}
