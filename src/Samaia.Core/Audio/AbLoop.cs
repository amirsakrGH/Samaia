namespace Samaia.Core.Audio;

/// <summary>An A–B segment in decoder frames (sample-accurate, independent of UI timers).</summary>
public readonly record struct AbLoop(long StartFrame, long EndFrame)
{
    /// <summary>Shortest allowed segment: 100 ms (shorter loops are inaudible stutter, not useful repetition).</summary>
    public static long MinLengthFrames(int sampleRate) => sampleRate / 10;

    public long LengthFrames => EndFrame - StartFrame;

    public TimeSpan Duration(int sampleRate) => TimeSpan.FromSeconds((double)LengthFrames / sampleRate);

    /// <summary>Validates and clamps to the track. Returns null when B is not after A by at least the minimum length.</summary>
    public static AbLoop? Create(long a, long b, long? trackLengthFrames, int sampleRate)
    {
        if (a < 0) a = 0;
        if (trackLengthFrames is long len) b = Math.Min(b, len);
        if (b - a < MinLengthFrames(sampleRate)) return null;
        return new AbLoop(a, b);
    }
}
