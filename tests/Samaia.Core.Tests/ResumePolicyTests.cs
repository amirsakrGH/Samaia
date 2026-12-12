using Samaia.Core.Models;
using Samaia.Core.Playback;

namespace Samaia.Core.Tests;

public class ResumePolicyTests
{
    static readonly TimeSpan Hour = TimeSpan.FromHours(1);

    [Fact] public void Applies_only_to_long_files() { Assert.True(ResumePolicy.AppliesTo(TimeSpan.FromMinutes(10), 10)); Assert.False(ResumePolicy.AppliesTo(TimeSpan.FromMinutes(9.9), 10)); }
    [Fact] public void Restores_valid_position() => Assert.Equal(TimeSpan.FromMinutes(30), ResumePolicy.Validate(TimeSpan.FromMinutes(30), Hour, Hour));
    [Fact] public void Ignores_position_past_end_guard() => Assert.Null(ResumePolicy.Validate(Hour - TimeSpan.FromSeconds(10), Hour, Hour));
    [Fact] public void Ignores_when_file_duration_changed() => Assert.Null(ResumePolicy.Validate(TimeSpan.FromMinutes(30), Hour, Hour + TimeSpan.FromSeconds(30)));
    [Fact] public void Ignores_position_beyond_shorter_file() => Assert.Null(ResumePolicy.Validate(TimeSpan.FromMinutes(50), TimeSpan.FromMinutes(51), TimeSpan.FromMinutes(51.5)));
    [Fact] public void Ignores_tiny_positions() => Assert.Null(ResumePolicy.Validate(TimeSpan.FromSeconds(3), Hour, Hour));

    [Fact]
    public void Settings_defaults_match_spec()
    {
        var s = new AppSettings();
        Assert.Equal(10, s.ResumeMinMinutes);
        Assert.False(s.AutoResumePlaybackOnStart);
        Assert.Null(s.OutputDeviceId);
    }
}
