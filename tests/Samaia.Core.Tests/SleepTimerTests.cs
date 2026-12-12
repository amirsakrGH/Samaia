using Samaia.Core.Playback;

namespace Samaia.Core.Tests;

public class SleepTimerTests
{
    static readonly DateTime T0 = new(2026, 1, 1, 22, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Timed_fades_over_the_last_ten_seconds_then_expires_once()
    {
        var t = new SleepTimer();
        t.StartTimed(TimeSpan.FromMinutes(15), T0);
        Assert.Equal(TimeSpan.FromMinutes(15), t.Remaining(T0));
        Assert.Equal((1f, false), t.Evaluate(T0.AddMinutes(14)));
        var (v, expired) = t.Evaluate(T0.AddMinutes(15).AddSeconds(-5));
        Assert.False(expired);
        Assert.Equal(0.5f, v, 3);
        Assert.Equal((0f, true), t.Evaluate(T0.AddMinutes(15)));
        Assert.Equal(SleepMode.Off, t.Mode);
        Assert.Equal((1f, false), t.Evaluate(T0.AddMinutes(16))); // fires once
    }

    [Fact]
    public void Cancel_and_end_of_track_have_no_deadline()
    {
        var t = new SleepTimer();
        t.StartTimed(TimeSpan.FromMinutes(30), T0);
        t.Cancel();
        Assert.Null(t.Remaining(T0));
        t.StartEndOfTrack();
        Assert.Equal(SleepMode.EndOfTrack, t.Mode);
        Assert.Equal((1f, false), t.Evaluate(T0.AddHours(5)));
    }
}
