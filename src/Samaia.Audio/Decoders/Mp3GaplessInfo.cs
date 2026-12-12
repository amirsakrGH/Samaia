using System.Buffers.Binary;

namespace Samaia.Audio.Decoders;

/// <param name="AudioStart">Byte offset of the first MPEG frame (after any ID3v2 tag).</param>
/// <param name="HasInfoFrame">First frame is a Xing/Info metadata frame with no audio.</param>
/// <param name="AudioEnd">Byte offset where trailing ID3v1/APEv2 tags begin (or file length).</param>
internal readonly record struct Mp3Header(long AudioStart, bool HasInfoFrame, int Delay, int Padding, long AudioEnd);

/// <summary>Reads encoder delay/padding from a LAME/Xing "Info" header so MP3 playback is gapless and sample-aligned.</summary>
internal static class Mp3GaplessInfo
{
    public static Mp3Header Read(Stream s) => ReadStart(s) with { AudioEnd = FindAudioEnd(s) };

    /// <summary>Trailing tags must be excluded: NAudio rejects the last frames when non-frame bytes follow them.</summary>
    static long FindAudioEnd(Stream s)
    {
        long end = s.Length;
        Span<byte> b = stackalloc byte[32];
        if (end >= 128)
        {
            s.Position = end - 128;
            if (s.ReadAtLeast(b[..3], 3, false) == 3 && b[..3].SequenceEqual("TAG"u8)) end -= 128;
        }
        if (end >= 32)
        {
            s.Position = end - 32;
            if (s.ReadAtLeast(b, 32, false) == 32 && b.StartsWith("APETAGEX"u8))
            {
                long size = BinaryPrimitives.ReadInt32LittleEndian(b[12..]); // footer-inclusive tag size
                bool hasHeader = (b[23] & 0x80) != 0;
                end = Math.Max(0, end - size - (hasHeader ? 32 : 0));
            }
        }
        return end;
    }

    static Mp3Header ReadStart(Stream s)
    {
        Span<byte> h = stackalloc byte[10];
        s.Position = 0;
        if (s.ReadAtLeast(h, 10, false) < 10) return default;
        long frameStart = 0;
        if (h[0] == 'I' && h[1] == 'D' && h[2] == '3')
            frameStart = 10 + ((h[6] & 0x7F) << 21 | (h[7] & 0x7F) << 14 | (h[8] & 0x7F) << 7 | (h[9] & 0x7F)) + ((h[5] & 0x10) != 0 ? 10 : 0);

        Span<byte> f = stackalloc byte[200];
        s.Position = frameStart;
        int n = s.ReadAtLeast(f, f.Length, false);
        var none = new Mp3Header(frameStart, false, 0, 0, 0);
        if (n < 4 || f[0] != 0xFF || (f[1] & 0xE0) != 0xE0) return none;
        bool mpeg1 = (f[1] & 0x18) == 0x18;
        bool mono = (f[3] & 0xC0) == 0xC0;
        int xing = 4 + (mpeg1 ? (mono ? 17 : 32) : (mono ? 9 : 17));
        if (n < xing + 8) return none;
        var tag = f[xing..];
        if (!tag.StartsWith("Xing"u8) && !tag.StartsWith("Info"u8)) return none;
        int flags = BinaryPrimitives.ReadInt32BigEndian(tag[4..]);
        int lame = 8 + ((flags & 1) != 0 ? 4 : 0) + ((flags & 2) != 0 ? 4 : 0) + ((flags & 4) != 0 ? 100 : 0) + ((flags & 8) != 0 ? 4 : 0);
        if (tag.Length < lame + 24 || !(tag[lame..].StartsWith("LAME"u8) || tag[lame..].StartsWith("Lavf"u8) || tag[lame..].StartsWith("Lavc"u8)))
            return none with { HasInfoFrame = true };
        var d = tag[(lame + 21)..];
        return new Mp3Header(frameStart, true, (d[0] << 4) | (d[1] >> 4), ((d[1] & 0x0F) << 8) | d[2], 0);
    }
}
