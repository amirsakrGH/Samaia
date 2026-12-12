namespace Samaia.Core.Audio;

public enum ClipFormat { Wav, Mp3 }

public interface IAudioClipExporter
{
    /// <summary>Whether a Media Foundation MP3 encoder exists on this machine (checked at runtime, never assumed).</summary>
    bool IsMp3EncoderAvailable { get; }

    /// <summary>
    /// Exports [loop.StartFrame, loop.EndFrame) of <paramref name="sourcePath"/> at the source's sample rate and channel count.
    /// The output file appears only after a successful export (written to a temp file, then moved).
    /// </summary>
    Task ExportAsync(string sourcePath, AbLoop loop, string outputPath, ClipFormat format,
        IProgress<double>? progress, CancellationToken cancellationToken);

    /// <summary>Same as <see cref="ExportAsync"/>, with the segment given in time (converted at the source's own sample rate).</summary>
    Task ExportAsync(string sourcePath, TimeSpan a, TimeSpan b, string outputPath, ClipFormat format,
        IProgress<double>? progress, CancellationToken cancellationToken);
}
