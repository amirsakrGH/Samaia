using Samaia.Core.Audio;

namespace Samaia.Core.Tests;

public class AbLoopTests
{
    [Fact] public void B_must_follow_A_by_minimum() => Assert.Null(AbLoop.Create(1000, 1000 + 4409, null, 44100));
    [Fact] public void B_before_A_is_rejected() => Assert.Null(AbLoop.Create(5000, 100, null, 44100));
    [Fact] public void Clamps_to_track_end() => Assert.Equal(new AbLoop(0, 44100), AbLoop.Create(-5, 99999, 44100, 44100));

    [Fact]
    public void Duration_is_exact()
    {
        var loop = AbLoop.Create(44100, 44100 * 3 + 22050, null, 44100)!.Value;
        Assert.Equal(TimeSpan.FromSeconds(2.5), loop.Duration(44100));
        Assert.Equal(110250, loop.LengthFrames);
    }
}
