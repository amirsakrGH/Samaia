using NVorbis;
using Samaia.Core.Audio;

namespace Samaia.Audio.Decoders;

internal sealed class VorbisDecoder(string path) : IAudioDecoder
{
    readonly VorbisReader _reader = new(path);

    public string CodecName => "Vorbis";
    public int SampleRate => _reader.SampleRate;
    public int Channels => _reader.Channels;
    public long? LengthFrames => _reader.TotalSamples > 0 ? _reader.TotalSamples : null;
    public bool CanSeek => true;
    public long PositionFrames => _reader.SamplePosition;

    public int Read(Span<float> interleaved)
    {
        int want = interleaved.Length - interleaved.Length % Channels;
        return want == 0 ? 0 : _reader.ReadSamples(interleaved[..want]);
    }

    public void Seek(long frame) => _reader.SeekTo(Math.Clamp(frame, 0, LengthFrames ?? long.MaxValue), SeekOrigin.Begin);

    public void Dispose() => _reader.Dispose();
}
