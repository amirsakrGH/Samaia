using Samaia.Core.Input;
using Samaia.Core.Visuals;

namespace Samaia.Core.Tests;

public class VisualsAndInputTests
{
    static byte[] Image(int n, Func<int, (byte R, byte G, byte B)> pixel)
    {
        var px = new byte[n * 4];
        for (int i = 0; i < n; i++)
        {
            var (r, g, b) = pixel(i);
            px[i * 4] = b; px[i * 4 + 1] = g; px[i * 4 + 2] = r; px[i * 4 + 3] = 255;
        }
        return px;
    }

    [Fact]
    public void Accent_picks_the_dominant_vivid_hue()
    {
        // 70 % deep red, 20 % blue, 10 % grey → red wins.
        var img = Image(1000, i => i < 700 ? ((byte)200, (byte)30, (byte)40) : i < 900 ? ((byte)30, (byte)60, (byte)220) : ((byte)128, (byte)128, (byte)128));
        var c = AccentColor.Extract(img)!.Value;
        Assert.True(c.R > 150 && c.G < 80 && c.B < 80, c.ToString());
    }

    [Fact]
    public void Accent_is_null_for_greyscale_art()
    {
        Assert.Null(AccentColor.Extract(Image(500, i => ((byte)(i % 256), (byte)(i % 256), (byte)(i % 256)))));
        Assert.Null(AccentColor.Extract([]));
    }

    [Fact]
    public void Accent_lightness_is_clamped_for_the_surface()
    {
        var dark = AccentColor.ForSurface(new Rgb(20, 10, 60), darkSurface: true);   // too dark for a dark UI → lifted
        var light = AccentColor.ForSurface(new Rgb(250, 240, 255), darkSurface: false); // too light for a light UI → lowered
        Assert.True((dark.R + dark.G + dark.B) / 3 > 110, dark.ToString());
        Assert.True((light.R + light.G + light.B) / 3 < 130, light.ToString());
    }

    [Theory]
    [InlineData("Ctrl+Alt+G", HotkeyModifiers.Ctrl | HotkeyModifiers.Alt, "G")]
    [InlineData(" alt + shift + Right ", HotkeyModifiers.Alt | HotkeyModifiers.Shift, "Right")]
    [InlineData("Win+F9", HotkeyModifiers.Win, "F9")]
    public void Hotkey_parses_and_round_trips(string text, HotkeyModifiers mods, string key)
    {
        Assert.True(HotkeyGesture.TryParse(text, out var g));
        Assert.Equal(mods, g.Modifiers);
        Assert.Equal(key, g.Key);
        Assert.True(HotkeyGesture.TryParse(g.ToString(), out var again));
        Assert.Equal(g, again);
    }

    [Theory]
    [InlineData("")]
    [InlineData("G")]            // no modifier
    [InlineData("Shift+G")]      // Shift alone would swallow typing
    [InlineData("Ctrl+Alt")]     // no key
    [InlineData("Ctrl+A+B")]     // two keys
    public void Hotkey_rejects_unsafe_or_malformed_gestures(string text) => Assert.False(HotkeyGesture.TryParse(text, out _));
}
