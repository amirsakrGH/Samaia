using Samaia.Audio.Decoders;
using Samaia.Core.Audio;
using Samaia.Core.Errors;

namespace Samaia.Audio.Tests;

/// <summary>
/// Real-file decoder tests over tests/fixtures (see tools/fixtures). Fixture signal: 6 s with
/// 1 kHz bursts at exactly 1.0, 3.0 and 5.0 s. Timing tolerances are the documented targets.
/// </summary>
public class DecoderMatrixTests(ITestOutputHelper output)
{
    static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "fixtures", name);
    readonly AudioDecoderFactory _factory = new();

    // file, codec, rate, channels, onset tolerance in ms (lossless 0; lossy = codec delay budget)
    public static TheoryData<string, string, int, int, double> Formats => new()
    {
        { "tone_pcm16.wav", "WAV", 44100, 2, 0.05 },
        { "tone_float32.wav", "WAV", 44100, 2, 0.05 },
        { "tone_mono_22k.wav", "WAV", 22050, 1, 0.05 },
        { "wav_named.mp3", "WAV", 44100, 2, 0.05 },
        { "tone.flac", "Flac", 44100, 2, 0.05 },
        { "tone.mp3", "MP3", 44100, 2, 5 },
        { "سورة الفاتحة.mp3", "MP3", 44100, 2, 5 },
        { "tone.m4a", "Mp4", 44100, 2, 5 },
        { "tone.wma", "Asf", 44100, 2, 5 },
        { "tone_vorbis.ogg", "Vorbis", 44100, 2, 5 },
        { "tone.opus", "Opus", 48000, 2, 5 },
        { "opus_named.ogg", "Opus", 48000, 2, 5 },
    };

    [Theory, MemberData(nameof(Formats))]
    public void Decodes_with_accurate_timing_and_seek(string file, string codec, int rate, int channels, double tolMs)
    {
        using var d = _factory.Open(Fixture(file));
        Assert.Equal(codec, d.CodecName);
        Assert.Equal(rate, d.SampleRate);
        Assert.Equal(channels, d.Channels);

        var all = ReadAll(d);
        double seconds = all.Length / (double)channels / rate;
        Assert.InRange(seconds, 5.95, 6.1);
        if (d.LengthFrames is long len) Assert.InRange(len / (double)rate, 5.95, 6.1);

        var onsets = Onsets(all, channels, rate);
        output.WriteLine($"{file}: {seconds:F4}s, onsets ms: {string.Join(", ", onsets.Select(o => (o * 1000).ToString("F2")))}");
        Assert.Equal(3, onsets.Count);
        for (int i = 0; i < 3; i++) Assert.InRange(Math.Abs(onsets[i] - (1 + 2 * i)) * 1000, 0, tolMs);

        // Seek to 2.9 s, the next burst must appear 100 ms later.
        Assert.True(d.CanSeek);
        d.Seek((long)(2.9 * rate));
        Assert.Equal((long)(2.9 * rate), d.PositionFrames);
        var after = ReadSeconds(d, 0.3);
        var o = Onsets(after, channels, rate);
        Assert.NotEmpty(o);
        double errMs = (o[0] - 0.1) * 1000;
        output.WriteLine($"{file}: seek onset error {errMs:F3} ms");
        Assert.InRange(Math.Abs(errMs), 0, tolMs);
    }

    [Theory]
    [InlineData("garbage.mp3", SamaiaErrorKind.CorruptFile)] // random bytes that happen to start with an MPEG sync word
    [InlineData("not_audio.txt", SamaiaErrorKind.UnsupportedFormat)]
    [InlineData("empty.wav", SamaiaErrorKind.CorruptFile)]
    [InlineData("does-not-exist.flac", SamaiaErrorKind.FileNotFound)]
    public void Rejects_bad_files_with_specific_error(string file, SamaiaErrorKind kind)
    {
        var e = Assert.Throws<SamaiaException>(() => _factory.Open(Fixture(file)));
        Assert.Equal(kind, e.Kind);
    }

    [Fact]
    public void Truncated_flac_decodes_partially_or_fails_cleanly()
    {
        try
        {
            using var d = _factory.Open(Fixture("truncated.flac"));
            var all = ReadAll(d);
            Assert.True(all.Length / 2.0 / d.SampleRate < 6.0);
        }
        catch (SamaiaException e)
        {
            Assert.Equal(SamaiaErrorKind.CorruptFile, e.Kind);
        }
    }

    internal static float[] ReadAll(IAudioDecoder d)
    {
        var list = new List<float>();
        var buf = new float[4096 * d.Channels];
        int n;
        while ((n = d.Read(buf)) > 0) list.AddRange(buf.AsSpan(0, n));
        return [.. list];
    }

    static float[] ReadSeconds(IAudioDecoder d, double seconds)
    {
        var buf = new float[(int)(seconds * d.SampleRate) * d.Channels];
        int total = 0, n;
        while (total < buf.Length && (n = d.Read(buf.AsSpan(total))) > 0) total += n;
        return buf[..total];
    }

    /// <summary>Burst onset times in seconds: first sample above 0.3 after ≥100 ms of quiet.</summary>
    internal static List<double> Onsets(float[] pcm, int channels, int rate)
    {
        var result = new List<double>();
        long lastLoud = -rate;
        for (int f = 0; f < pcm.Length / channels; f++)
        {
            if (Math.Abs(pcm[f * channels]) <= 0.3f) continue;
            if (f - lastLoud > rate / 10) result.Add((double)f / rate - BurstPhaseOffset(rate));
            lastLoud = f;
        }
        return result;
    }

    // A 1 kHz sine at 0.8 first exceeds 0.3 after asin(0.375)/(2π·1000) s; subtract it so onsets are exact.
    static double BurstPhaseOffset(int rate) => Math.Ceiling(Math.Asin(0.3 / 0.8) / (2 * Math.PI * 1000) * rate) / rate;
}
