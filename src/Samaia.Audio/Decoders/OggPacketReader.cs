using System.Buffers.Binary;

namespace Samaia.Audio.Decoders;

/// <summary>
/// Minimal Ogg page/packet reader for a single logical stream (RFC 3533).
/// Yields whole pages so callers know which packets end on a page with a given granule position.
/// </summary>
internal sealed class OggPacketReader(Stream stream)
{
    public readonly record struct PageInfo(long Offset, long Granule);

    readonly byte[] _header = new byte[27 + 255];
    readonly List<byte[]> _packets = [];
    readonly MemoryStream _partial = new();
    bool _skipContinuation;

    public Stream Stream => stream;

    /// <summary>Reads the next page. Packets completed on it are returned; Granule is -1 when no packet ends on the page.</summary>
    public bool TryReadPage(out IReadOnlyList<byte[]> packets, out long granule, out bool endOfStream)
    {
        packets = _packets;
        _packets.Clear();
        granule = -1;
        endOfStream = false;
        if (!TryReadHeader(out int segCount, out var flags, out granule)) return false;
        endOfStream = (flags & 0x04) != 0;
        bool continued = (flags & 0x01) != 0;

        var segs = _header.AsSpan(27, segCount);
        int bodyLen = 0;
        foreach (var s in segs) bodyLen += s;
        var body = new byte[bodyLen];
        stream.ReadExactly(body);

        if (!continued) _partial.SetLength(0);
        bool dropping = continued && _skipContinuation;
        int pos = 0;
        foreach (var s in segs)
        {
            if (!dropping) _partial.Write(body, pos, s);
            pos += s;
            if (s < 255)
            {
                if (!dropping) _packets.Add(_partial.ToArray());
                _partial.SetLength(0);
                dropping = false;
            }
        }
        _skipContinuation = false;
        return true;
    }

    /// <summary>Repositions to a page boundary; a packet continued from the previous page is discarded.</summary>
    public void SeekToPage(long offset)
    {
        stream.Position = offset;
        _partial.SetLength(0);
        _skipContinuation = true;
    }

    /// <summary>Scans page headers only (bodies skipped) to build a seek index.</summary>
    public List<PageInfo> BuildIndex()
    {
        var index = new List<PageInfo>();
        long saved = stream.Position;
        stream.Position = 0;
        while (true)
        {
            long offset = stream.Position;
            if (!TryReadHeader(out int segCount, out _, out long granule)) break;
            int bodyLen = 0;
            for (int i = 0; i < segCount; i++) bodyLen += _header[27 + i];
            if (stream.Position + bodyLen > stream.Length) break;
            stream.Position += bodyLen;
            index.Add(new PageInfo(offset, granule));
        }
        stream.Position = saved;
        return index;
    }

    bool TryReadHeader(out int segCount, out byte flags, out long granule)
    {
        segCount = 0; flags = 0; granule = -1;
        if (stream.ReadAtLeast(_header.AsSpan(0, 27), 27, throwOnEndOfStream: false) < 27) return false;
        if (!_header.AsSpan(0, 4).SequenceEqual("OggS"u8)) throw new InvalidDataException("Lost Ogg page sync.");
        flags = _header[5];
        granule = BinaryPrimitives.ReadInt64LittleEndian(_header.AsSpan(6));
        segCount = _header[26];
        if (stream.ReadAtLeast(_header.AsSpan(27, segCount), segCount, throwOnEndOfStream: false) < segCount) return false;
        return true;
    }
}
