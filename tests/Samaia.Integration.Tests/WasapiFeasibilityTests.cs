using System.IO;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using Samaia.Audio.Decoders;

namespace Samaia.Integration.Tests;

/// <summary>M0 feasibility: WASAPI shared playback, enumeration, notifications, exclusive-mode capability. Plays at session volume 0 (silent).</summary>
public class WasapiFeasibilityTests(ITestOutputHelper output)
{
    [Fact]
    public void Enumerates_devices_and_reports_formats()
    {
        using var en = new MMDeviceEnumerator();
        var devices = en.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active).ToList();
        Assert.NotEmpty(devices);
        foreach (var d in devices)
        {
            using (var client = d.CreateAudioClient()) output.WriteLine($"{d.FriendlyName}: mix {client.MixFormat}");
            d.Dispose();
        }
        using var notifications = en.CreateNotificationClient(false);
        Assert.NotNull(notifications);
    }

    [Fact]
    public async Task Shared_mode_plays_decoded_audio()
    {
        using var en = new MMDeviceEnumerator();
        Assert.True(en.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia), "No default output device");
        var decoder = new AudioDecoderFactory().Open(Path.Combine(AppContext.BaseDirectory, "fixtures", "tone.flac"));
        var provider = new DecoderWaveProvider(decoder);
        using var player = new WasapiPlayerBuilder().WithSharedMode().WithLatency(100).Build();
        Exception? stopError = null;
        player.PlaybackStopped += (_, e) => stopError = e.Exception;
        player.Init(provider);
        player.Volume = 0f; // silent: session volume only, other apps unaffected
        player.Play();
        await Task.Delay(1200, TestContext.Current.CancellationToken);
        long pos = player.GetPosition();
        player.Stop();
        decoder.Dispose();
        double seconds = pos / (double)provider.WaveFormat.AverageBytesPerSecond;
        output.WriteLine($"played {seconds:F3}s, latency {player.CurrentLatency} ms, device {player.DeviceFriendlyName}");
        Assert.Null(stopError);
        Assert.InRange(seconds, 0.8, 1.3);
    }

    [Fact]
    public void Reports_exclusive_mode_capability()
    {
        using var player = new WasapiPlayerBuilder().WithExclusiveMode().Build();
        foreach (var f in new[] { new WaveFormat(44100, 16, 2), new WaveFormat(48000, 16, 2), WaveFormat.CreateIeeeFloatWaveFormat(48000, 2), new WaveFormat(48000, 24, 2) })
            output.WriteLine($"exclusive {f}: {player.IsFormatSupported(f)}");
    }

    sealed class DecoderWaveProvider(Samaia.Core.Audio.IAudioDecoder d) : IWaveProvider
    {
        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(d.SampleRate, d.Channels);
        public int Read(Span<byte> buffer)
        {
            var floats = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(buffer);
            int n = d.Read(floats);
            return n * sizeof(float);
        }
    }
}
