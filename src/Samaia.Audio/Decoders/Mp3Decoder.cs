using NAudio.Wave;
using Samaia.Core.Audio;

namespace Samaia.Audio.Decoders;

/// <summary>
/// Frame-indexed MP3 decoder (Windows ACM MP3 codec) with sample-accurate seeking and gapless trimming.
/// Media Foundation's MP3 source was measured to land 15–90 ms off after seeks, which is unacceptable
/// for A–B loops of recitations, so MP3 is decoded frame by frame here.
/// </summary>
internal sealed class Mp3Decoder : IAudioDecoder
{
    const int DecoderDelay = 529;   // MPEG layer III synthesis delay
    const int SeekPrerollFrames = 12; // measured: ACM output converges bit-exactly 9 frames after a restart

    readonly Stream _file;
    readonly List<long> _frameOffsets = [];
    readonly int _samplesPerFrame;
    readonly IMp3FrameDecompressor _decompressor;
    readonly long _leading;      // output samples to drop at start (encoder delay + decoder delay)
    readonly long _endOutput;    // output-timeline end (exclusive)
    readonly byte[] _pcm16;
    readonly float[] _pcm;
    int _pcmCount, _pcmOffset;
    int _nextFrame;
    long _nextOutput;            // output-timeline sample index of the next decoded frame
    long _discardUntil;
    long _position;              // output-timeline index of the next sample returned

    public Mp3Decoder(string path, Mp3Header header)
    {
        _file = new BoundedStream(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete), header.AudioEnd);
        try
        {
            Mp3Frame? first = null;
            long total = 0, expectedOffset = -1;
            bool skipInfo = header.HasInfoFrame;
            _file.Position = header.AudioStart; // ID3v2 payloads can contain false sync words
            while (Mp3Frame.LoadFromStream(_file, readData: false) is { } f)
            {
                if (skipInfo) { skipInfo = false; continue; } // Xing/Info frame carries no audio
                // Real MP3 frames are contiguous at the start; random data that merely contains a sync word is not.
                if (_frameOffsets.Count == 1 && f.FileOffset != expectedOffset) throw new InvalidDataException("Not a valid MPEG audio stream.");
                first ??= f;
                if (f.SampleRate != first.SampleRate) break; // stop at garbage/format change
                _frameOffsets.Add(f.FileOffset);
                expectedOffset = f.FileOffset + f.FrameLength;
                total += f.SampleCount;
            }
            if (first is null) throw new InvalidDataException("No MPEG audio frames.");
            _samplesPerFrame = first.SampleCount;
            SampleRate = first.SampleRate;
            Channels = first.ChannelMode == ChannelMode.Mono ? 1 : 2;
            _decompressor = new AcmMp3FrameDecompressor(new Mp3WaveFormat(SampleRate, Channels, first.FrameLength, first.BitRate));
            _pcm16 = new byte[_samplesPerFrame * Channels * 2 * 2];
            _pcm = new float[_samplesPerFrame * Channels * 2];

            _leading = header.Delay + DecoderDelay;
            _endOutput = header.Delay == 0 && header.Padding == 0 ? total : Math.Max(_leading, total + DecoderDelay - header.Padding);
            LengthFrames = _endOutput - _leading;
            _position = _discardUntil = _leading;
        }
        catch
        {
            _file.Dispose();
            throw;
        }
    }

    public string CodecName => "MP3";
    public int SampleRate { get; }
    public int Channels { get; }
    public long? LengthFrames { get; }
    public bool CanSeek => true;
    public long PositionFrames => _position - _leading;

    public int Read(Span<float> interleaved)
    {
        int want = interleaved.Length - interleaved.Length % Channels, written = 0;
        while (written < want && _position < _endOutput)
        {
            if (_pcmOffset >= _pcmCount && !DecodeNext()) break;
            long frames = Math.Min(Math.Min((_pcmCount - _pcmOffset) / Channels, (want - written) / Channels), _endOutput - _position);
            int n = (int)frames * Channels;
            _pcm.AsSpan(_pcmOffset, n).CopyTo(interleaved[written..]);
            _pcmOffset += n;
            written += n;
            _position += frames;
        }
        return written;
    }

    public void Seek(long frame)
    {
        long target = Math.Clamp(frame + _leading, _leading, _endOutput);
        int k = (int)Math.Max(0, target / _samplesPerFrame - SeekPrerollFrames);
        _decompressor.Reset();
        _nextFrame = k;
        _nextOutput = (long)k * _samplesPerFrame;
        _pcmCount = _pcmOffset = 0;
        _discardUntil = target;
        _position = target;
    }

    bool DecodeNext()
    {
        while (_nextFrame < _frameOffsets.Count)
        {
            _file.Position = _frameOffsets[_nextFrame++];
            var frame = Mp3Frame.LoadFromStream(_file);
            if (frame is null) return false;
            int bytes = _decompressor.DecompressFrame(frame, _pcm16, 0);
            int count = bytes / 2;
            for (int i = 0; i < count; i++) _pcm[i] = (short)(_pcm16[2 * i] | _pcm16[2 * i + 1] << 8) / 32768f;
            long start = _nextOutput;
            _nextOutput += count / Channels;
            _pcmCount = count - count % Channels;
            long skip = Math.Clamp(_discardUntil - start, 0, _pcmCount / Channels);
            _pcmOffset = (int)skip * Channels;
            if (_pcmOffset < _pcmCount) return true;
        }
        return false;
    }

    public void Dispose()
    {
        _decompressor.Dispose();
        _file.Dispose();
    }
}

/// <summary>Read-only view of a stream truncated at <paramref name="length"/>.</summary>
internal sealed class BoundedStream(Stream inner, long length) : Stream
{
    public override bool CanRead => true;
    public override bool CanSeek => true;
    public override bool CanWrite => false;
    public override long Length => length;
    public override long Position { get => inner.Position; set => inner.Position = value; }
    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
    public override int Read(Span<byte> buffer)
    {
        long left = length - inner.Position;
        return left <= 0 ? 0 : inner.Read(buffer[..(int)Math.Min(buffer.Length, left)]);
    }
    public override long Seek(long offset, SeekOrigin origin) => Position = origin switch
    {
        SeekOrigin.Begin => offset,
        SeekOrigin.Current => Position + offset,
        _ => length + offset,
    };
    public override void Flush() { }
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    protected override void Dispose(bool disposing) { if (disposing) inner.Dispose(); base.Dispose(disposing); }
}
