using System.Runtime.InteropServices;
using NAudio.Wave;
using Samaia.Core.Audio;

namespace Samaia.Audio.Decoders;

/// <summary>
/// Wraps a seekable NAudio WaveStream that already yields IEEE float (MF with RequestFloatOutput)
/// or PCM/float WAV (converted through ToSampleProvider).
/// </summary>
public sealed class NAudioDecoder : IAudioDecoder
{
    readonly WaveStream _stream;
    readonly ISampleProvider _samples;
    readonly int _blockAlign;

    public NAudioDecoder(WaveStream stream, string codecName)
    {
        _stream = stream;
        _samples = stream.ToSampleProvider();
        _blockAlign = stream.WaveFormat.BlockAlign;
        CodecName = codecName;
        SampleRate = stream.WaveFormat.SampleRate;
        Channels = stream.WaveFormat.Channels;
        LengthFrames = stream.Length > 0 ? stream.Length / _blockAlign : null;
    }

    public string CodecName { get; }
    public int SampleRate { get; }
    public int Channels { get; }
    public long? LengthFrames { get; }
    public bool CanSeek => _stream.CanSeek;
    public long PositionFrames => _stream.Position / _blockAlign;

    public int Read(Span<float> interleaved)
    {
        int want = interleaved.Length - interleaved.Length % Channels;
        return _samples.Read(interleaved[..want]);
    }

    public void Seek(long frame)
    {
        long clamped = Math.Clamp(frame, 0, LengthFrames ?? long.MaxValue / _blockAlign);
        _stream.Position = clamped * _blockAlign;
    }

    public void Dispose() => _stream.Dispose();
}
