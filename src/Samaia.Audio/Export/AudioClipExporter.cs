using NAudio.MediaFoundation;
using NAudio.Wave;
using Samaia.Core.Audio;
using Samaia.Core.Errors;

namespace Samaia.Audio.Export;

public sealed class AudioClipExporter(IAudioDecoderFactory decoders) : IAudioClipExporter
{
    const int Mp3Bitrate = 192_000;
    readonly Lazy<bool> _mp3 = new(() =>
    {
        try { MediaFoundationApi.Startup(); return MediaFoundationEncoder.GetOutputMediaTypes(AudioSubtypes.MFAudioFormat_MP3).Length > 0; }
        catch (Exception) { return false; }
    });

    public bool IsMp3EncoderAvailable => _mp3.Value;

    public Task ExportAsync(string sourcePath, AbLoop loop, string outputPath, ClipFormat format,
        IProgress<double>? progress, CancellationToken cancellationToken)
    {
        if (format == ClipFormat.Mp3 && !IsMp3EncoderAvailable)
            throw new SamaiaException(SamaiaErrorKind.UnsupportedFeature, "No MP3 encoder is available on this system. Export as WAV instead.");
        // MF encoders and decoders need an MTA thread; the thread pool is MTA.
        return Task.Run(() => Export(sourcePath, loop, outputPath, format, progress, cancellationToken), cancellationToken);
    }

    public Task ExportAsync(string sourcePath, TimeSpan a, TimeSpan b, string outputPath, ClipFormat format,
        IProgress<double>? progress, CancellationToken cancellationToken) => Task.Run(() =>
    {
        int rate;
        long? length;
        using (var d = decoders.Open(sourcePath)) { rate = d.SampleRate; length = d.LengthFrames; }
        var loop = AbLoop.Create((long)Math.Round(a.TotalSeconds * rate), (long)Math.Round(b.TotalSeconds * rate), length, rate)
            ?? throw new SamaiaException(SamaiaErrorKind.UnsupportedFeature, "The A–B segment is shorter than 100 ms.");
        return ExportAsync(sourcePath, loop, outputPath, format, progress, cancellationToken);
    }, cancellationToken);

    void Export(string sourcePath, AbLoop loop, string outputPath, ClipFormat format, IProgress<double>? progress, CancellationToken ct)
    {
        string dir = Path.GetDirectoryName(Path.GetFullPath(outputPath))!;
        string tempWav = Path.Combine(dir, $".samaia-export-{Guid.NewGuid():N}.wav");
        string tempOut = format == ClipFormat.Wav ? tempWav : Path.Combine(dir, $".samaia-export-{Guid.NewGuid():N}.mp3");
        try
        {
            using (var decoder = decoders.Open(sourcePath))
            {
                decoder.Seek(loop.StartFrame);
                using var writer = new WaveFileWriter(tempWav, new WaveFormat(decoder.SampleRate, 16, decoder.Channels));
                var buffer = new float[16384 - 16384 % decoder.Channels];
                long remaining = loop.LengthFrames * decoder.Channels, total = remaining;
                while (remaining > 0)
                {
                    ct.ThrowIfCancellationRequested();
                    int n = decoder.Read(buffer.AsSpan(0, (int)Math.Min(buffer.Length, remaining)));
                    if (n == 0) break;
                    for (int i = 0; i < n; i++) buffer[i] = Math.Clamp(buffer[i], -1f, 1f);
                    writer.WriteSamples(buffer, 0, n);
                    remaining -= n;
                    progress?.Report((double)(total - remaining) / total * (format == ClipFormat.Wav ? 1.0 : 0.5));
                }
            }
            if (format == ClipFormat.Mp3)
            {
                ct.ThrowIfCancellationRequested();
                using var reader = new WaveFileReader(tempWav);
                try { MediaFoundationEncoder.EncodeToMp3(reader, tempOut, Mp3Bitrate); }
                catch (Exception e) when (e is InvalidOperationException or System.Runtime.InteropServices.COMException or ArgumentException)
                {
                    throw new SamaiaException(SamaiaErrorKind.UnsupportedFeature,
                        $"The MP3 encoder does not support {reader.WaveFormat.SampleRate} Hz / {reader.WaveFormat.Channels} ch. Export as WAV instead.", e);
                }
            }
            File.Move(tempOut, outputPath, overwrite: true);
            progress?.Report(1.0);
        }
        finally
        {
            TryDelete(tempWav);
            TryDelete(tempOut);
        }
    }

    static void TryDelete(string path)
    {
        try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
