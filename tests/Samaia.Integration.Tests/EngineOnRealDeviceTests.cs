using System.IO;
using Samaia.Audio.Decoders;
using Samaia.Audio.Playback;
using Samaia.Core.Playback;

namespace Samaia.Integration.Tests;

/// <summary>Full engine on the real default WASAPI device, muted (no audible output).</summary>
public class EngineOnRealDeviceTests(ITestOutputHelper output)
{
    [Fact]
    public async Task Plays_pauses_seeks_on_default_device()
    {
        using var engine = new PlaybackEngine(new AudioDecoderFactory(), new WasapiAudioOutputFactory()) { IsMuted = true };
        var errors = new List<string>();
        engine.Error += (_, e) => errors.Add(e.Message);
        engine.Load(Path.Combine(AppContext.BaseDirectory, "fixtures", "tone.mp3"), TimeSpan.Zero, autoPlay: true);
        var ct = TestContext.Current.CancellationToken;
        await Task.Delay(1000, ct);
        var p1 = engine.Position;
        engine.Pause();
        await Task.Delay(300, ct);
        var p2 = engine.Position;
        await Task.Delay(300, ct);
        Assert.Equal(p2, engine.Position); // paused: position holds
        engine.Seek(TimeSpan.FromSeconds(4));
        engine.Play();
        await Task.Delay(500, ct);
        var p3 = engine.Position;
        output.WriteLine($"after 1s: {p1.TotalSeconds:F3}s, paused at {p2.TotalSeconds:F3}s, after seek+0.5s: {p3.TotalSeconds:F3}s, underruns {engine.Underruns}");
        Assert.Empty(errors);
        Assert.InRange(p1.TotalSeconds, 0.8, 1.1);
        Assert.InRange(p3.TotalSeconds, 4.3, 4.6);
        Assert.Equal(0, engine.Underruns);
    }
}
