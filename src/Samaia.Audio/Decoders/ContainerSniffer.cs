using System.Buffers.Binary;

namespace Samaia.Audio.Decoders;

public enum AudioContainer
{
    Unknown,
    Wav,
    Flac,
    Mp3,
    AdtsAac,
    Mp4,
    Asf,
    OggVorbis,
    OggOpus,
    OggOther,
}

/// <summary>Identifies container/codec from file content; the extension is never trusted (spec 4.1/4.2).</summary>
public static class ContainerSniffer
{
    public static AudioContainer Detect(Stream s)
    {
        Span<byte> h = stackalloc byte[128];
        long start = 0;
        int n = ReadAt(s, 0, h);
        // ID3v2 prefix (MP3, sometimes FLAC/AAC): skip the tag and look at what follows.
        if (n >= 10 && h[0] == 'I' && h[1] == 'D' && h[2] == '3')
        {
            int size = (h[6] & 0x7F) << 21 | (h[7] & 0x7F) << 14 | (h[8] & 0x7F) << 7 | (h[9] & 0x7F);
            start = 10 + size + ((h[5] & 0x10) != 0 ? 10 : 0);
            n = ReadAt(s, start, h);
        }
        return Detect(h[..n]);
    }

    public static AudioContainer Detect(ReadOnlySpan<byte> h)
    {
        if (h.Length < 12) return AudioContainer.Unknown;
        if ((h.StartsWith("RIFF"u8) || h.StartsWith("RF64"u8)) && h[8..12].SequenceEqual("WAVE"u8)) return AudioContainer.Wav;
        if (h.StartsWith("fLaC"u8)) return AudioContainer.Flac;
        if (h[4..8].SequenceEqual("ftyp"u8)) return AudioContainer.Mp4;
        if (h.StartsWith(AsfHeaderGuid)) return AudioContainer.Asf;
        if (h.StartsWith("OggS"u8)) return DetectOgg(h);
        if (h[0] == 0xFF && (h[1] & 0xE0) == 0xE0)
        {
            int layer = (h[1] >> 1) & 0x3;
            if ((h[1] & 0xF6) == 0xF0) return AudioContainer.AdtsAac; // sync 0xFFF, layer 00
            if (layer != 0 && IsPlausibleMpegHeader(h)) return AudioContainer.Mp3;
        }
        return AudioContainer.Unknown;
    }

    static readonly byte[] AsfHeaderGuid = [0x30, 0x26, 0xB2, 0x75, 0x8E, 0x66, 0xCF, 0x11, 0xA6, 0xD9, 0x00, 0xAA, 0x00, 0x62, 0xCE, 0x6C];

    static AudioContainer DetectOgg(ReadOnlySpan<byte> h)
    {
        if (h.Length < 27) return AudioContainer.OggOther;
        int segments = h[26];
        int payload = 27 + segments;
        if (h.Length < payload + 8) return AudioContainer.OggOther;
        var p = h[payload..];
        if (p[0] == 0x01 && p[1..7].SequenceEqual("vorbis"u8)) return AudioContainer.OggVorbis;
        if (p.StartsWith("OpusHead"u8)) return AudioContainer.OggOpus;
        return AudioContainer.OggOther;
    }

    static bool IsPlausibleMpegHeader(ReadOnlySpan<byte> h)
    {
        int bitrateIndex = h[2] >> 4, rateIndex = (h[2] >> 2) & 0x3;
        return bitrateIndex is not (0 or 15) && rateIndex != 3;
    }

    /// <summary>Reads the OpusHead channel count from the first Ogg page; null if malformed.</summary>
    public static int? ReadOpusChannels(Stream s)
    {
        Span<byte> h = stackalloc byte[300];
        int n = ReadAt(s, 0, h);
        if (n < 28 || !h.StartsWith("OggS"u8)) return null;
        int payload = 27 + h[26];
        if (n < payload + 10 || !h[payload..].StartsWith("OpusHead"u8)) return null;
        int ch = h[payload + 9];
        return ch is >= 1 and <= 2 ? ch : null; // multistream (>2 ch, mapping family 1) unsupported for now
    }

    public static int ReadOpusPreSkip(Stream s)
    {
        Span<byte> h = stackalloc byte[300];
        int n = ReadAt(s, 0, h);
        int payload = 27 + h[26];
        return n >= payload + 12 ? BinaryPrimitives.ReadUInt16LittleEndian(h[(payload + 10)..]) : 0;
    }

    static int ReadAt(Stream s, long pos, Span<byte> buf)
    {
        if (pos >= s.Length) return 0;
        s.Position = pos;
        int total = 0, r;
        while (total < buf.Length && (r = s.Read(buf[total..])) > 0) total += r;
        return total;
    }
}
