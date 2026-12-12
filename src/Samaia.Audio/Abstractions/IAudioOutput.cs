namespace Samaia.Audio.Abstractions;

/// <summary>Pulled by the output's real-time thread. Must never block, allocate, log or touch I/O.</summary>
public interface IAudioRenderSource
{
    /// <summary>Fills the whole buffer with interleaved float samples (silence when nothing is available).</summary>
    void Render(Span<float> buffer);
}

/// <summary>An opened output device stream in a fixed float format.</summary>
public interface IAudioOutput : IDisposable
{
    int SampleRate { get; }
    int Channels { get; }
    void Start();
    /// <summary>Stops the render thread; when it returns, Render is no longer being called.</summary>
    void Stop();
    bool IsRunning { get; }
    /// <summary>Raised when the device stream fails (e.g. device removed). Raised on a non-render thread or the render thread after it exits.</summary>
    event Action<Exception>? Faulted;
}

public interface IAudioOutputFactory
{
    /// <param name="deviceId">Null = follow the Windows default device.</param>
    IAudioOutput Open(string? deviceId, IAudioRenderSource source);
}
