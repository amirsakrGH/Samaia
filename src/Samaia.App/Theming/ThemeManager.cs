using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Samaia.Core.Models;
using Samaia.Core.Visuals;
using Samaia.Platform.Windows.DWM;
using Serilog;

namespace Samaia.App.Theming;

/// <summary>
/// Runtime theme switching (spec 6.1): Fluent light/dark control styles, the app palette dictionary, DWM attributes,
/// and the Glass backdrop with its app-owned tint layer. No restart is needed for any theme.
/// </summary>
public static class ThemeManager
{
    static ResourceDictionary? _palette, _styles;
    static Color? _artAccent;

    public static AppTheme Current { get; private set; } = AppTheme.Dark;
    public static bool IsDark => Current != AppTheme.Light;
    /// <summary>True when the Glass theme is showing the native DWM material (Windows 11 22621+), false for the app-rendered fallback.</summary>
    public static bool NativeBackdropActive { get; private set; }

    public static event EventHandler? Changed;

    public static void Apply(AppTheme theme)
    {
        var app = Application.Current;
        Current = theme;
#pragma warning disable WPF0001 // Fluent ThemeMode is marked experimental in .NET 10; behaviour verified in M3.
        app.ThemeMode = theme == AppTheme.Light ? ThemeMode.Light : ThemeMode.Dark;
#pragma warning restore WPF0001
        var next = new ResourceDictionary { Source = new Uri($"pack://application:,,,/Samaia;component/Theming/Themes/{theme}.xaml") };
        var merged = app.Resources.MergedDictionaries;
        if (_palette is not null) merged.Remove(_palette);
        merged.Add(next);
        _palette = next;
        // Styles derive from the Fluent styles, so they are added once Fluent is in place (first Apply).
        if (_styles is null)
        {
            _styles = new ResourceDictionary { Source = new Uri("pack://application:,,,/Samaia;component/Theming/Styles.xaml") };
            merged.Add(_styles);
        }
        ApplyAccent();
        foreach (Window w in app.Windows) ApplyToWindow(w);
        Changed?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>Accent taken from the current cover art (null = theme accent). Lightness is adapted to the theme surface.</summary>
    public static void SetArtAccent(Color? color)
    {
        _artAccent = color;
        ApplyAccent();
    }

    static void ApplyAccent()
    {
        var res = Application.Current.Resources;
        if (_artAccent is { } c)
        {
            var a = AccentColor.ForSurface(new Rgb(c.R, c.G, c.B), IsDark);
            var accent = Color.FromRgb(a.R, a.G, a.B);
            res["Brush.Accent"] = Frozen(accent);
            res["Brush.AccentSoft"] = Frozen(Color.FromArgb(0x33, a.R, a.G, a.B));
        }
        else
        {
            res.Remove("Brush.Accent"); // fall back to the palette dictionary
            res.Remove("Brush.AccentSoft");
        }
    }

    static SolidColorBrush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    /// <summary>DWM attributes for a native (non-layered) window. Call after SourceInitialized and on every theme change.</summary>
    public static void ApplyToWindow(Window w)
    {
        if (w.AllowsTransparency) return; // layered floating windows render their own glass (ADR-001)
        var hwnd = new WindowInteropHelper(w).Handle;
        if (hwnd == 0) return;
        DwmService.SetDarkMode(hwnd, IsDark);
        DwmService.SetRoundedCorners(hwnd);
        if (w is not IThemedWindow tw) return;
        bool wantGlass = Current == AppTheme.Glass;
        bool native = wantGlass && DwmService.SetBackdrop(hwnd, Backdrop.Acrylic);
        if (!wantGlass && DwmService.IsSystemBackdropSupported) DwmService.SetBackdrop(hwnd, Backdrop.None);
        NativeBackdropActive = native;
        tw.OnBackdropChanged(native);
        if (wantGlass && !native) Log.Information("Glass theme: native backdrop unavailable (build {Build}); using the app-rendered fallback", DwmService.OsBuild);
    }
}

/// <summary>Implemented by windows that draw a glass tint/fallback surface depending on backdrop availability.</summary>
public interface IThemedWindow
{
    void OnBackdropChanged(bool nativeBackdrop);
}
