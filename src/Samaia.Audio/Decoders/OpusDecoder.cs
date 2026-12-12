using System.Buffers.Binary;
using Concentus;
using Samaia.Core.Audio;

namespace Samaia.Audio.Decoders;

/// <summary>
/// Ogg Opus (RFC 7845) via managed Concentus with our own Ogg reader for sample-accurate seeking,
/// pre-skip and end trimming. Native libopus is disabled: no native dependency. Output is 48 kHz.
/// </summary>
internal sealed class OpusDecoder : IAudioDecoder
{
    const int Rate = 48000;
    const int MaxFrame = 5760;   // 120 ms
    const int SeekPreroll = 3840; // 80 ms, per RFC 7845 §4.6

    readonly FileStream _file;
    readonly OggPacketReader _ogg;
    readonly IOpusDecoder _decoder;
    readonly int _preSkip;
    readonly long _firstAudioPage;
    readonly float[] _pcm;
    List<OggPacketReader.PageInfo>? _index;

    readonly Queue<(byte[] Packet, long Start)> _queue = new();
    int _pcmCount, _pcmOffset;   // interleaved samples decoded into _pcm / already consumed
    long _nextAbs;               // absolute granule where the next decoded packet starts
    long _discardUntilAbs;       // decoded audio before this absolute granule is dropped
    long _positionAbs;
    public OpusDecoder(string path, int channels)
    {
        _file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        _ogg = new OggPacketReader(_file);
        Channels = channels;
        _pcm = new float[MaxFrame * channels];

        if (!_ogg.TryReadPage(out var head, out _, out _) || head.Count == 0 || !head[0].AsSpan().StartsWith("OpusHead"u8) || head[0].Length < 19)
            throw new InvalidDataException("Missing OpusHead.");
        _preSkip = BinaryPrimitives.ReadUInt16LittleEndian(head[0].AsSpan(10));
        short gainQ8 = BinaryPrimitives.ReadInt16LittleEndian(head[0].AsSpan(16));
        if (head[0][18] != 0) throw new InvalidDataException("Multistream Opus is not supported.");

        // OpusTags may span several pages; audio starts on the first page after the one that completes it.
        while (true)
        {
            if (!_ogg.TryReadPage(out var tags, out _, out _)) throw new InvalidDataException("Missing OpusTags.");
            if (tags.Count > 0) break;
        }
        _firstAudioPage = _file.Position;

        OpusCodecFactory.AttemptToUseNativeLibrary = false;
        _decoder = OpusCodecFactory.CreateDecoder(Rate, channels);
        _decoder.Gain = gainQ8;

        long lastGranule = FindLastGranule();
        LengthFrames = lastGranule > _preSkip ? lastGranule - _preSkip : null;
        _positionAbs = _discardUntilAbs = _preSkip;
        _nextAbs = 0;
    }

    public string CodecName => "Opus";
    public int SampleRate => Rate;
    public int Channels { get; }
    public long? LengthFrames { get; }
    public bool CanSeek => true;
    public long PositionFrames => _positionAbs - _preSkip;
    long EndAbs => LengthFrames is long l ? l + _preSkip : long.MaxValue;

    public int Read(Span<float> interleaved)
    {
        int want = interleaved.Length - interleaved.Length % Channels, written = 0;
        while (written < want && _positionAbs < EndAbs)
        {
            if (_pcmOffset >= _pcmCount && !DecodeNext()) break;
            long availFrames = (_pcmCount - _pcmOffset) / Channels;
            long frames = Math.Min(Math.Min(availFrames, (want - written) / Channels), EndAbs - _positionAbs);
            int n = (int)frames * Channels;
            _pcm.AsSpan(_pcmOffset, n).CopyTo(interleaved[written..]);
            _pcmOffset += n;
            written += n;
            _positionAbs += frames;
        }
        return written;
    }

    public void Seek(long frame)
    {
        long targetAbs = Math.Clamp(frame, 0, LengthFrames ?? long.MaxValue) + _preSkip;
        _index ??= _ogg.BuildIndex();
        // Resume on the page after the last page ending at or before (target - preroll); decode and drop up to target.
        long startOffset = _firstAudioPage, startAbs = 0;
        for (int i = 0; i + 1 < _index.Count; i++)
        {
            var p = _index[i];
            if (p.Offset < _firstAudioPage || p.Granule < 0) continue;
            if (p.Granule > targetAbs - SeekPreroll) break;
            startOffset = _index[i + 1].Offset;
            startAbs = p.Granule;
        }
        _ogg.SeekToPage(startOffset);
        _decoder.ResetState();
        _queue.Clear();
        _pcmCount = _pcmOffset = 0;
        _nextAbs = startAbs;
        _discardUntilAbs = targetAbs;
        _positionAbs = targetAbs;
    }

    /// <summary>Decodes one packet into _pcm, dropping audio before _discardUntilAbs. Returns false at end of stream.</summary>
    bool DecodeNext()
    {
        while (true)
        {
            if (_queue.Count == 0 && !FillQueue()) return false;
            var (packet, start) = _queue.Dequeue();
            int frames;
            try { frames = _decoder.Decode(packet, _pcm, MaxFrame, false); }
            catch (Exception e) when (e is OpusException or ArgumentException or IndexOutOfRangeException)
            {
                frames = Math.Min(PacketFrames(packet), MaxFrame); // corrupt frame: substitute silence of equal length
                _pcm.AsSpan(0, frames * Channels).Clear();
            }
            long bufStart = start >= 0 ? start : _nextAbs;
            _nextAbs = bufStart + frames;
            _pcmCount = frames * Channels;
            _pcmOffset = bufStart < _discardUntilAbs ? (int)Math.Min(_discardUntilAbs - bufStart, frames) * Channels : 0;
            if (_pcmOffset < _pcmCount) return true;
        }
    }

    /// <summary>Reads pages until at least one packet is queued; assigns absolute start positions from the page granule.</summary>
    bool FillQueue()
    {
        try
        {
            while (_ogg.TryReadPage(out var packets, out long granule, out _))
            {
                if (packets.Count == 0) continue;
                long[] durations = new long[packets.Count];
                for (int i = 0; i < packets.Count; i++) durations[i] = PacketFrames(packets[i]);
                long end = granule;
                var starts = new long[packets.Count];
                for (int i = packets.Count - 1; i >= 0; i--) { end -= durations[i]; starts[i] = granule >= 0 ? end : -1; }
                for (int i = 0; i < packets.Count; i++) _queue.Enqueue((packets[i], starts[i]));
                return true;
            }
        }
        catch (Exception e) when (e is EndOfStreamException or InvalidDataException) { } // truncated/corrupt tail: stop cleanly
        return false;
    }

    /// <summary>Opus packet duration in 48 kHz frames from the TOC byte (RFC 6716 §3.1).</summary>
    internal static int PacketFrames(ReadOnlySpan<byte> packet)
    {
        if (packet.Length == 0) return 0;
        int toc = packet[0], config = toc >> 3;
        int frameSize = config switch
        {
            < 12 => (config % 4) switch { 0 => 480, 1 => 960, 2 => 1920, _ => 2880 },
            < 16 => config % 2 == 0 ? 480 : 960,
            _ => (config % 4) switch { 0 => 120, 1 => 240, 2 => 480, _ => 960 },
        };
        int count = (toc & 3) switch { 0 => 1, 1 or 2 => 2, _ => packet.Length > 1 ? packet[1] & 0x3F : 0 };
        return frameSize * count;
    }

    long FindLastGranule()
    {
        long len = _file.Length, from = Math.Max(0, len - 65536);
        var tail = new byte[len - from];
        _file.Position = from;
        _file.ReadExactly(tail);
        _file.Position = _firstAudioPage;
        for (int i = tail.Length - 27; i >= 0; i--)
        {
            if (tail[i] == 'O' && tail.AsSpan(i, 4).SequenceEqual("OggS"u8))
            {
                long g = BinaryPrimitives.ReadInt64LittleEndian(tail.AsSpan(i + 6));
                if (g >= 0) return g;
            }
        }
        return -1;
    }

    public void Dispose() => _file.Dispose();
}
