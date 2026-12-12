using System.Text;
using Samaia.Core.Lyrics;

namespace Samaia.Core.Tests;

public class LrcTests
{
    static TimeSpan Ms(int ms) => TimeSpan.FromMilliseconds(ms);

    [Fact]
    public void Parses_timestamps_tags_repeats_and_fractions()
    {
        var doc = LrcDocument.Parse("""
            [ti:سورة الفاتحة]
            [ar:Reciter]
            [00:01.50]بِسْمِ اللَّهِ الرَّحْمَٰنِ الرَّحِيمِ
            [00:10.05][01:02.5]Chorus — مقطع
            [00:05.123]third
            [00:07]no fraction
            """);
        Assert.Equal("سورة الفاتحة", doc.Tags["ti"]);
        Assert.Equal([Ms(1500), Ms(5123), Ms(7000), Ms(10050), Ms(62500)], doc.Lines.Select(l => l.Time));
        Assert.Equal("بِسْمِ اللَّهِ الرَّحْمَٰنِ الرَّحِيمِ", doc.Lines[0].Text);
        Assert.Equal("Chorus — مقطع", doc.Lines[3].Text);
        Assert.Equal("Chorus — مقطع", doc.Lines[4].Text);
    }

    [Fact]
    public void Offset_shifts_lines_earlier_and_clamps_at_zero()
    {
        var doc = LrcDocument.Parse("[offset:+500]\n[00:00.20]a\n[00:02.00]b");
        Assert.Equal([TimeSpan.Zero, Ms(1500)], doc.Lines.Select(l => l.Time));
        Assert.Equal(Ms(2300), LrcDocument.Parse("[offset:-300]\n[00:02.00]b").Lines[0].Time);
    }

    [Fact]
    public void Malformed_lines_are_skipped_not_fatal()
    {
        var doc = LrcDocument.Parse("garbage\n[xx:yy]bad\n[00:99.00]bad seconds\n[00:01.00]ok\n[00:02.00]<00:02.10>word <00:02.50>timed");
        Assert.Equal(["ok", "word timed"], doc.Lines.Select(l => l.Text));
        Assert.True(doc.SkippedLines >= 2);
    }

    [Fact]
    public void IndexAt_finds_active_line()
    {
        var doc = LrcDocument.Parse("[00:01.00]a\n[00:02.00]b\n[00:03.00]c");
        Assert.Equal(-1, doc.IndexAt(Ms(500)));
        Assert.Equal(0, doc.IndexAt(Ms(1000)));
        Assert.Equal(1, doc.IndexAt(Ms(2999)));
        Assert.Equal(2, doc.IndexAt(TimeSpan.FromHours(1)));
    }

    [Fact]
    public void Decodes_bom_utf8_and_legacy_arabic_without_corruption()
    {
        const string text = "[00:01.00]الحمد لله";
        Assert.Equal(text, LrcDocument.Decode([0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(text)]));
        Assert.Equal(text, LrcDocument.Decode(Encoding.UTF8.GetBytes(text)));
        Assert.Equal(text, LrcDocument.Decode([0xFF, 0xFE, .. Encoding.Unicode.GetBytes(text)]));
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        Assert.Equal(text, LrcDocument.Decode(Encoding.GetEncoding(1256).GetBytes(text)));
    }

    [Fact]
    public void Finds_sibling_lrc_file()
    {
        var dir = Directory.CreateTempSubdirectory("samaia-lrc").FullName;
        try
        {
            var audio = Path.Combine(dir, "سورة.mp3");
            Assert.Null(LrcDocument.FindFor(audio));
            File.WriteAllText(Path.Combine(dir, "سورة.lrc"), "[00:01.00]x");
            Assert.Equal("x", LrcDocument.Load(LrcDocument.FindFor(audio)!)!.Lines[0].Text);
        }
        finally { Directory.Delete(dir, true); }
    }
}
