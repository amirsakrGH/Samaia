using System.Text;
using Samaia.Core.Ipc;

namespace Samaia.Core.Tests;

public class IpcMessageTests
{
    static IpcMessage? ParseJson(string json) => IpcMessage.Parse(Encoding.UTF8.GetBytes(json));

    [Fact]
    public async Task Round_trips_through_a_stream_with_arabic_paths()
    {
        var msg = new IpcMessage(IpcCommand.Open, [@"C:\القرآن\001 الفاتحة.mp3", @"\\server\share\lecture.opus"]);
        using var ms = new MemoryStream(msg.Serialize());
        var back = await IpcMessage.ReadAsync(ms, TestContext.Current.CancellationToken);
        Assert.NotNull(back);
        Assert.Equal(IpcCommand.Open, back.Command);
        Assert.Equal(msg.Paths, back.Paths);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{not json")]
    [InlineData("""{"v":2,"cmd":"open","paths":[]}""")]
    [InlineData("""{"v":1,"cmd":"exec","paths":["calc.exe"]}""")]
    [InlineData("""{"v":1,"paths":[]}""")]
    [InlineData("""{"v":1,"cmd":"open","paths":[1,2]}""")]
    public void Rejects_malformed_or_unknown_messages(string json) => Assert.Null(ParseJson(json));

    [Fact]
    public void Drops_invalid_paths_but_keeps_valid_ones()
    {
        var m = ParseJson("""{"v":1,"cmd":"open","paths":["C:\\ok.mp3","relative.mp3","\\\\.\\PhysicalDrive0","\\\\?\\C:\\x.mp3","C:\\evil.exe","C:\\a\\..\\b.flac",null]}""");
        Assert.NotNull(m);
        Assert.Equal([@"C:\ok.mp3", @"C:\b.flac"], m.Paths);
    }

    [Fact]
    public async Task Rejects_oversized_length_prefix_without_allocating_it()
    {
        var bytes = new byte[] { 0xFF, 0xFF, 0xFF, 0x7F, (byte)'{' };
        using var ms = new MemoryStream(bytes);
        Assert.Null(await IpcMessage.ReadAsync(ms, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Many_long_arabic_paths_are_split_into_messages_that_all_serialize()
    {
        var paths = Enumerable.Range(0, 1200).Select(i => $@"C:\المكتبة\القرآن الكريم كاملا\الشيخ عبد الباسط عبد الصمد\سورة رقم {i}.mp3").ToList();
        var batches = IpcMessage.Batches(paths).ToList();
        Assert.True(batches.Count > 1);
        Assert.All(batches, b => { Assert.Equal(IpcCommand.Open, b.Command); Assert.True(b.Paths.Count <= IpcMessage.MaxPaths); b.Serialize(); });
        Assert.Equal(paths, batches.SelectMany(b => b.Paths));
    }

    [Fact]
    public void No_paths_is_a_single_activate()
        => Assert.Equal(IpcCommand.Activate, Assert.Single(IpcMessage.Batches([])).Command);

    [Fact]
    public void Caps_path_count()
    {
        var paths = Enumerable.Range(0, 2000).Select(i => $"\"C:\\\\{i}.mp3\"");
        var m = ParseJson($$"""{"v":1,"cmd":"open","paths":[{{string.Join(",", paths)}}]}""");
        Assert.NotNull(m);
        Assert.Equal(IpcMessage.MaxPaths, m.Paths.Count);
    }
}
