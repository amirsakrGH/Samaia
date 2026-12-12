namespace Samaia.Core.Audio;

/// <summary>
/// Decodes one file to interleaved 32-bit float PCM at the file's native rate/channel layout.
/// Not thread-safe: owned by a single decode thread.
/// </summary>
public interface IAudioDecoder : IDisposable
{
    string CodecName { get; }
    int SampleRate { get; }
    int Channels { get; }

    /// <summary>Total frames (samples per channel), or null when the container does not report it.</summary>
    long? LengthFrames { get; }

    bool CanSeek { get; }
    long PositionFrames { get; }

    /// <summary>Fills <paramref name="interleaved"/>; returns samples written (multiple of Channels). 0 = end of stream.</summary>
    int Read(Span<float> interleaved);

    void Seek(long frame);
}

public interface IAudioDecoderFactory
{
    /// <exception cref="Errors.SamaiaException">File missing, unreadable, corrupt, unsupported or codec missing.</exception>
    IAudioDecoder Open(string path);
}
