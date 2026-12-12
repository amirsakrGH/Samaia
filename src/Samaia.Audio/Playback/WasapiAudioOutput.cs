using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using Samaia.Audio.Abstractions;

namespace Samaia.Audio.Playback;

/// <summary>WASAPI shared-mode float output. Default-device mode uses automatic stream routing (follows the Windows default).</summary>
public sealed class WasapiAudioOutput : IAudioOutput
{
    const int LatencyMs = 60;
    readonly WasapiPlayer _player;

    WasapiAudioOutput(WasapiPlayer player, int rate, int channels, IAudioRenderSource source)
    {
        _player = player;
        SampleRate = rate;
        Channels = channels;
        _player.Init(new Provider(source, WaveFormat.CreateIeeeFloatWaveFormat(rate, channels)));
        _player.PlaybackStopped += (_, e) => { if (e.Exception is { } ex) Faulted?.Invoke(ex); };
    }

    public int SampleRate { get; }
    public int Channels { get; }
    public bool IsRunning => _player.PlaybackState == PlaybackState.Playing;
    public event Action<Exception>? Faulted;

    public void Start() => _player.Play();
    public void Stop() { if (_player.PlaybackState != PlaybackState.Stopped) _player.Stop(); }
    public void Dispose() => _player.Dispose();

    public static WasapiAudioOutput Open(string? deviceId, IAudioRenderSource source)
    {
        using var en = new MMDeviceEnumerator();
        using var device = deviceId is null ? en.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia) : en.GetDevice(deviceId);
        int rate, channels;
        using (var client = device.CreateAudioClient())
        {
            rate = client.MixFormat.SampleRate;
            channels = Math.Clamp(client.MixFormat.Channels, 1, 2); // engine renders stereo; Windows upmixes to the endpoint layout
        }
        var builder = new WasapiPlayerBuilder().WithSharedMode().WithLatency(LatencyMs).WithCategory(AudioStreamCategory.Media);
        var player = deviceId is null
            ? builder.WithDefaultDeviceStreamRouting().BuildAsync().GetAwaiter().GetResult() // worker thread has no SynchronizationContext
            : builder.WithDevice(en.GetDevice(deviceId)).Build();
        return new WasapiAudioOutput(player, rate, channels, source);
    }

    sealed class Provider(IAudioRenderSource source, WaveFormat format) : IWaveProvider
    {
        public WaveFormat WaveFormat => format;
        public int Read(Span<byte> buffer)
        {
            source.Render(MemoryMarshal.Cast<byte, float>(buffer));
            return buffer.Length;
        }
    }
}

public sealed class WasapiAudioOutputFactory : IAudioOutputFactory
{
    public IAudioOutput Open(string? deviceId, IAudioRenderSource source) => WasapiAudioOutput.Open(deviceId, source);
}
