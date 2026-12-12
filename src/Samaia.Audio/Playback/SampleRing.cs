namespace Samaia.Audio.Playback;

/// <summary>
/// Single-producer (audio worker) / single-consumer (render thread) float ring buffer with monotonic counters.
/// No locks: counters are published with Volatile. The consumer performs flushes on request (see RenderMixer).
/// </summary>
internal sealed class SampleRing(int capacity)
{
    readonly float[] _buffer = new float[capacity];
    long _written, _read;

    public int Capacity => _buffer.Length;
    public long Written => Volatile.Read(ref _written);
    public long ReadCount => Volatile.Read(ref _read);
    public int Available => (int)(Written - ReadCount);
    public int Free => _buffer.Length - Available;

    /// <summary>Producer: appends up to Free samples; returns how many were written.</summary>
    public int Write(ReadOnlySpan<float> data)
    {
        int n = Math.Min(data.Length, Free);
        long w = _written;
        int start = (int)(w % _buffer.Length), first = Math.Min(n, _buffer.Length - start);
        data[..first].CopyTo(_buffer.AsSpan(start));
        data[first..n].CopyTo(_buffer);
        Volatile.Write(ref _written, w + n);
        return n;
    }

    /// <summary>Consumer: reads up to dest.Length samples; returns how many were read.</summary>
    public int Read(Span<float> dest)
    {
        long r = _read;
        int n = (int)Math.Min(dest.Length, Written - r);
        int start = (int)(r % _buffer.Length), first = Math.Min(n, _buffer.Length - start);
        _buffer.AsSpan(start, first).CopyTo(dest);
        _buffer.AsSpan(0, n - first).CopyTo(dest[first..]);
        Volatile.Write(ref _read, r + n);
        return n;
    }

    /// <summary>Consumer (or producer while the consumer is stopped): drops everything buffered.</summary>
    public void DiscardAll() => Volatile.Write(ref _read, Written);
}
