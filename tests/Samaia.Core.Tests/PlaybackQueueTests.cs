using Samaia.Core.Playback;

namespace Samaia.Core.Tests;

public class PlaybackQueueTests
{
    static PlaybackQueue<string> Make(params string[] items)
    {
        var q = new PlaybackQueue<string>(new Random(42));
        q.Add(items);
        return q;
    }

    [Fact]
    public void Plays_in_order_and_stops_at_end_without_repeat()
    {
        var q = Make("a", "b", "c");
        q.PlayAt(0);
        Assert.True(q.TryNext(false, out var x)); Assert.Equal("b", x);
        Assert.True(q.TryNext(false, out x)); Assert.Equal("c", x);
        Assert.False(q.TryNext(false, out _));
        Assert.Equal("c", q.Current);
    }

    [Fact]
    public void Repeat_all_wraps_both_ways()
    {
        var q = Make("a", "b");
        q.Repeat = RepeatMode.All;
        q.PlayAt(1);
        Assert.True(q.TryNext(false, out var x)); Assert.Equal("a", x);
        Assert.True(q.TryPrevious(out x)); Assert.Equal("b", x);
    }

    [Fact]
    public void Repeat_one_repeats_on_auto_advance_but_next_button_moves()
    {
        var q = Make("a", "b");
        q.Repeat = RepeatMode.One;
        q.PlayAt(0);
        Assert.True(q.TryNext(false, out var x)); Assert.Equal("a", x);
        Assert.True(q.TryNext(true, out x)); Assert.Equal("b", x);
    }

    [Fact]
    public void Removing_current_continues_with_following_item()
    {
        var q = Make("a", "b", "c");
        q.PlayAt(1);
        q.RemoveAt(1);
        Assert.True(q.TryNext(false, out var x)); Assert.Equal("c", x);
    }

    [Fact]
    public void Removing_before_current_keeps_current()
    {
        var q = Make("a", "b", "c");
        q.PlayAt(2);
        q.RemoveAt(0);
        Assert.Equal("c", q.Current);
        Assert.Equal(1, q.CurrentIndex);
    }

    [Fact]
    public void Move_keeps_current_item()
    {
        var q = Make("a", "b", "c", "d");
        q.PlayAt(1);
        q.Move(1, 3);
        Assert.Equal(["a", "c", "d", "b"], q.Items);
        Assert.Equal("b", q.Current);
        q.Move(0, 2);
        Assert.Equal(["c", "d", "a", "b"], q.Items);
        Assert.Equal("b", q.Current);
        Assert.False(q.TryNext(false, out _));
    }

    [Fact]
    public void Shuffle_visits_every_item_once_starting_from_current()
    {
        var q = Make(Enumerable.Range(0, 20).Select(i => i.ToString()).ToArray());
        q.PlayAt(5);
        q.SetShuffle(true);
        Assert.Equal("5", q.Current);
        var seen = new HashSet<string> { q.Current! };
        while (q.TryNext(false, out var x)) Assert.True(seen.Add(x!));
        Assert.Equal(20, seen.Count);
        q.SetShuffle(false);
        Assert.Equal(seen.Last(), q.Current);
    }

    [Fact]
    public void Previous_at_start_without_repeat_stays_on_first()
    {
        var q = Make("a", "b");
        q.PlayAt(0);
        Assert.True(q.TryPrevious(out var x));
        Assert.Equal("a", x);
    }

    [Fact]
    public void Empty_queue_has_no_next()
    {
        var q = Make();
        Assert.False(q.TryNext(true, out _));
        Assert.Null(q.Current);
    }
}
