using Samaia.Audio.Decoders;
using Samaia.Audio.Export;
using Samaia.Core.Audio;

namespace Samaia.Audio.Tests;

public class ClipExportTests(ITestOutputHelper output)
{
    static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "fixtures", name);
    readonly AudioDecoderFactory _factory = new();

    [Theory]
    [InlineData("tone.flac", ClipFormat.Wav)]
    [InlineData("tone.mp3", ClipFormat.Wav)]
    [InlineData("tone.opus", ClipFormat.Wav)]
    [InlineData("tone_pcm16.wav", ClipFormat.Mp3)]
    public async Task Exports_exact_segment(string file, ClipFormat format)
    {
        var exporter = new AudioClipExporter(_factory);
        Assert.True(exporter.IsMp3EncoderAvailable, "This machine is expected to have the MF MP3 encoder");
        int rate; using (var d = _factory.Open(Fixture(file))) rate = d.SampleRate;
        var loop = AbLoop.Create((long)(2.9 * rate), (long)(3.4 * rate), null, rate)!.Value;
        string outPath = Path.Combine(Path.GetTempPath(), $"samaia-test-{Guid.NewGuid():N}.{(format == ClipFormat.Wav ? "wav" : "mp3")}");
        try
        {
            double last = 0;
            await exporter.ExportAsync(Fixture(file), loop, outPath, format, new Progress<double>(p => last = p), TestContext.Current.CancellationToken);
            using var clip = _factory.Open(outPath);
            var pcm = DecoderMatrixTests.ReadAll(clip);
            long frames = pcm.Length / clip.Channels;
            var onsets = DecoderMatrixTests.Onsets(pcm, clip.Channels, clip.SampleRate);
            output.WriteLine($"{file}->{format}: {frames} frames (expected {loop.LengthFrames}), onset {onsets.FirstOrDefault() * 1000:F2} ms");
            if (format == ClipFormat.Wav)
            {
                Assert.Equal(loop.LengthFrames, frames);
                Assert.InRange(onsets[0] * 1000, 99.9, 100.3);
            }
            else
            {
                // Documented limitation: the MF MP3 encoder writes no LAME gapless header, so the clip carries its
                // encoder delay (measured ~672 samples ≈ 15 ms) and up to one frame of padding.
                Assert.InRange(frames, loop.LengthFrames, loop.LengthFrames + 2 * 1152);
                Assert.InRange(onsets[0] * 1000, 99.9, 120);
            }
        }
        finally { File.Delete(outPath); }
    }

    [Fact]
    public async Task Cancellation_leaves_no_output_file()
    {
        var exporter = new AudioClipExporter(_factory);
        string outPath = Path.Combine(Path.GetTempPath(), $"samaia-test-{Guid.NewGuid():N}.wav");
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            exporter.ExportAsync(Fixture("tone.flac"), new AbLoop(0, 44100), outPath, ClipFormat.Wav, null, cts.Token));
        Assert.False(File.Exists(outPath));
    }
}
