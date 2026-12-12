using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using Samaia.Core.Audio;

namespace Samaia.Audio.Playback;

/// <summary>
/// One track's decode chain on the worker thread: decoder → stereo/channel map → resample to the output rate.
/// Owns the decoder. Not thread-safe.
/// </summary>
internal sealed class TrackPipeline : IDisposable
{
    readonly IAudioDecoder _decoder;
    readonly int _outChannels;
    ISampleProvider _output = null!;
    readonly int _outRate;

    public TrackPipeline(string path, IAudioDecoder decoder, int outRate, int outChannels)
    {
        Path = path;
        _decoder = decoder;
        _outRate = outRate;
        _outChannels = outChannels;
        Duration = decoder.LengthFrames is long l ? TimeSpan.FromSeconds((double)l / decoder.SampleRate) : TimeSpan.Zero;
        Build();
    }

    public string Path { get; }
    public TimeSpan Duration { get; }
    public bool CanSeek => _decoder.CanSeek;
    public int SourceRate => _decoder.SampleRate;
    /// <summary>Source frames consumed per output frame (constant for the life of the pipeline).</summary>
    public double SourcePerOutputFrame => (double)_decoder.SampleRate / _outRate;
    public bool Ended { get; private set; }

    long _seekBase, _outFramesSinceSeek;

    /// <summary>Source position (frames) of the next output sample. Derived from a base, so it never accumulates rounding drift.</summary>
    public long SourcePosition => _seekBase + (long)Math.Round(_outFramesSinceSeek * SourcePerOutputFrame);

    void Build()
    {
        ISampleProvider p = new DecoderSampleProvider(_decoder, _outChannels);
        // Fresh resampler after every seek so no stale filter state leaks across the jump.
        if (_decoder.SampleRate != _outRate) p = new WdlResamplingSampleProvider(p, _outRate);
        _output = p;
    }

    public void Seek(long sourceFrame)
    {
        _decoder.Seek(sourceFrame);
        _seekBase = _decoder.PositionFrames;
        _outFramesSinceSeek = 0;
        Ended = false;
        Build();
    }

    /// <summary>Fills output-format samples; returns count (0 = end of track).</summary>
    public int Read(Span<float> buffer)
    {
        if (Ended) return 0;
        int n = _output.Read(buffer);
        if (n == 0) Ended = true;
        _outFramesSinceSeek += n / _outChannels;
        return n;
    }

    public void Dispose() => _decoder.Dispose();

    /// <summary>Adapts IAudioDecoder to NAudio, mapping any channel count to the output channel count.</summary>
    sealed class DecoderSampleProvider(IAudioDecoder d, int outChannels) : ISampleProvider
    {
        float[] _scratch = [];
        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(d.SampleRate, outChannels);

        public int Read(Span<float> buffer)
        {
            int frames = buffer.Length / outChannels;
            if (d.Channels == outChannels) return d.Read(buffer[..(frames * outChannels)]);
            int need = frames * d.Channels;
            if (_scratch.Length < need) _scratch = new float[need];
            int got = d.Read(_scratch.AsSpan(0, need)) / d.Channels;
            for (int f = 0; f < got; f++)
            {
                var src = _scratch.AsSpan(f * d.Channels, d.Channels);
                var dst = buffer.Slice(f * outChannels, outChannels);
                if (d.Channels == 1) dst.Fill(src[0]);
                else if (outChannels == 1) dst[0] = (src[0] + src[1]) * 0.5f;
                else
                {
                    // Multichannel to stereo: front L/R plus centre at -3 dB; other channels dropped.
                    float c = d.Channels > 2 ? src[2] * 0.7071f : 0f;
                    dst[0] = src[0] + c;
                    dst[1] = src[1] + c;
                    for (int k = 2; k < outChannels; k++) dst[k] = 0f;
                }
            }
            return got * outChannels;
        }
    }
}
