using Samaia.Core.Input;
using Samaia.Platform.Windows.Input;

namespace Samaia.Integration.Tests;

public class HotkeyServiceTests
{
    // An unusual chord so the test never collides with the user's own hotkeys.
    static readonly HotkeyGesture Chord = new(HotkeyModifiers.Ctrl | HotkeyModifiers.Alt | HotkeyModifiers.Shift, "F24");

    [Fact]
    public void Registers_reports_conflicts_and_releases_on_dispose() => StaRunner.Run(() =>
    {
        using (var first = new HotkeyService())
        {
            Assert.Equal(HotkeyRegistration.Registered, first.Register(1, Chord));
            using var second = new HotkeyService();
            Assert.Equal(HotkeyRegistration.InUse, second.Register(1, Chord));
            Assert.Equal(HotkeyRegistration.InvalidKey, second.Register(2, Chord with { Key = "NotAKey" }));
        }
        using var third = new HotkeyService();
        Assert.Equal(HotkeyRegistration.Registered, third.Register(1, Chord)); // the first service released it
    });

    [Theory]
    [InlineData("G", 0x47u)]
    [InlineData("Right", 0x27u)]
    [InlineData("F9", 0x78u)]
    [InlineData("Space", 0x20u)]
    public void Key_names_map_to_virtual_keys(string name, uint vk)
    {
        Assert.True(HotkeyService.TryGetVirtualKey(name, out var actual));
        Assert.Equal(vk, actual);
    }
}
