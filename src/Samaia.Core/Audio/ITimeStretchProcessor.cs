namespace Samaia.Core.Audio;

/// <summary>Pitch-preserving tempo change on interleaved float PCM. Used from the decode thread only.</summary>
public interface ITimeStretchProcessor
{
    const double MinTempo = 0.5, MaxTempo = 2.5;

    void Configure(int sampleRate, int channels);

    /// <summary>Playback speed multiplier, clamped to [MinTempo, MaxTempo].</summary>
    double Tempo { get; set; }

    void Put(ReadOnlySpan<float> interleaved);

    /// <summary>Returns samples written (multiple of channel count).</summary>
    int Receive(Span<float> interleaved);

    /// <summary>Pushes out remaining buffered audio at end of input.</summary>
    void Flush();

    /// <summary>Drops all buffered audio (seek / track change).</summary>
    void Clear();
}
