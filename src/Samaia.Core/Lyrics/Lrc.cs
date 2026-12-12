using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Samaia.Core.Lyrics;

public sealed record LyricLine(TimeSpan Time, string Text);

/// <summary>Parsed synced lyrics. Lines are sorted by time (stable for equal times).</summary>
public sealed partial class LrcDocument
{
    public IReadOnlyList<LyricLine> Lines { get; }
    public IReadOnlyDictionary<string, string> Tags { get; }
    /// <summary>Lines that could not be parsed (kept for diagnostics, never fatal).</summary>
    public int SkippedLines { get; }

    LrcDocument(IReadOnlyList<LyricLine> lines, IReadOnlyDictionary<string, string> tags, int skipped)
    {
        Lines = lines;
        Tags = tags;
        SkippedLines = skipped;
    }

    [GeneratedRegex(@"^\[(\d{1,3}):(\d{1,2})(?:[.:](\d{1,3}))?\]")]
    private static partial Regex TimeTag();
    [GeneratedRegex(@"^\[([a-zA-Z#]+):(.*)\]\s*$")]
    private static partial Regex MetaTag();
    [GeneratedRegex(@"<\d{1,3}:\d{1,2}(?:[.:]\d{1,3})?>")]
    private static partial Regex WordTime(); // enhanced-LRC word timings: dropped, the line timing is kept

    public static LrcDocument Parse(string text)
    {
        var lines = new List<(TimeSpan Time, int Order, string Text)>();
        var tags = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        int skipped = 0, order = 0;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r').Trim();
            if (line.Length == 0) continue;
            var stamps = new List<TimeSpan>();
            Match m;
            while ((m = TimeTag().Match(line)).Success)
            {
                if (TryTime(m, out var t)) stamps.Add(t);
                line = line[m.Length..].TrimStart();
            }
            if (stamps.Count > 0)
            {
                string body = WordTime().Replace(line, "").Trim();
                foreach (var t in stamps) lines.Add((t, order++, body));
                continue;
            }
            if ((m = MetaTag().Match(line)).Success) { tags[m.Groups[1].Value.ToLowerInvariant()] = m.Groups[2].Value.Trim(); continue; }
            skipped++;
        }
        // [offset:+N] (ms): positive values make lyrics appear sooner.
        var offset = tags.TryGetValue("offset", out var o) && int.TryParse(o.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var ms)
            ? TimeSpan.FromMilliseconds(ms) : TimeSpan.Zero;
        var result = lines
            .OrderBy(l => l.Time).ThenBy(l => l.Order)
            .Select(l => new LyricLine(l.Time - offset < TimeSpan.Zero ? TimeSpan.Zero : l.Time - offset, l.Text))
            .ToList();
        return new LrcDocument(result, tags, skipped);
    }

    static bool TryTime(Match m, out TimeSpan t)
    {
        t = default;
        int min = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), sec = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
        if (sec >= 60) return false;
        double frac = 0;
        if (m.Groups[3].Success)
        {
            var f = m.Groups[3].Value;
            frac = int.Parse(f, CultureInfo.InvariantCulture) / Math.Pow(10, f.Length); // .5 = 500 ms, .05 = 50 ms, .005 = 5 ms
        }
        t = TimeSpan.FromSeconds(min * 60 + sec + frac);
        return true;
    }

    /// <summary>Index of the line active at <paramref name="position"/>, or -1 before the first line. O(log n).</summary>
    public int IndexAt(TimeSpan position)
    {
        int lo = 0, hi = Lines.Count - 1, found = -1;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;
            if (Lines[mid].Time <= position) { found = mid; lo = mid + 1; }
            else hi = mid - 1;
        }
        return found;
    }

    /// <summary>Decodes LRC bytes: BOM (UTF-8/16), then strict UTF-8, then Windows-1256 (Arabic) as the legacy fallback.</summary>
    public static string Decode(ReadOnlySpan<byte> bytes)
    {
        if (bytes.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF])) return Encoding.UTF8.GetString(bytes[3..]);
        if (bytes.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE])) return Encoding.Unicode.GetString(bytes[2..]);
        if (bytes.StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF])) return Encoding.BigEndianUnicode.GetString(bytes[2..]);
        try { return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes); }
        catch (DecoderFallbackException) { }
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding(1256).GetString(bytes);
    }

    /// <summary>The .lrc next to an audio file (same name), or null. Never touches the network.</summary>
    public static string? FindFor(string audioPath)
    {
        var lrc = Path.ChangeExtension(audioPath, ".lrc");
        return File.Exists(lrc) ? lrc : null;
    }

    public const int MaxFileBytes = 2 * 1024 * 1024;

    public static LrcDocument? Load(string lrcPath)
    {
        var info = new FileInfo(lrcPath);
        if (!info.Exists || info.Length > MaxFileBytes) return null;
        return Parse(Decode(File.ReadAllBytes(lrcPath)));
    }
}
