namespace Samaia.Core.Visuals;

public readonly record struct Rgb(byte R, byte G, byte B);

/// <summary>Dominant-accent extraction from cover art (spec 6.4: cached accent colour). Pure and allocation-light.</summary>
public static class AccentColor
{
    const int HueBuckets = 24;

    /// <summary>
    /// Picks the most prominent saturated hue from 32-bit BGRA pixels (any size; callers pass a small thumbnail).
    /// Returns null when the image is essentially grey/black/white, so the theme accent is kept.
    /// </summary>
    public static Rgb? Extract(ReadOnlySpan<byte> bgra)
    {
        Span<double> weight = stackalloc double[HueBuckets];
        Span<double> r = stackalloc double[HueBuckets], g = stackalloc double[HueBuckets], b = stackalloc double[HueBuckets];
        double total = 0;
        int count = bgra.Length / 4;
        for (int i = 0; i < count; i++)
        {
            byte pb = bgra[i * 4], pg = bgra[i * 4 + 1], pr = bgra[i * 4 + 2], pa = bgra[i * 4 + 3];
            if (pa < 128) continue;
            var (h, s, v) = ToHsv(pr, pg, pb);
            double w = s * s * v; // favour vivid, not-dark pixels
            if (s < 0.2 || v < 0.15) continue;
            int bucket = (int)(h / 360.0 * HueBuckets) % HueBuckets;
            weight[bucket] += w; r[bucket] += pr * w; g[bucket] += pg * w; b[bucket] += pb * w;
            total += w;
        }
        if (count == 0 || total / count < 0.01) return null; // too little colour to be meaningful
        int best = 0;
        for (int i = 1; i < HueBuckets; i++) if (weight[i] > weight[best]) best = i;
        double wb = weight[best];
        return new Rgb((byte)Math.Round(r[best] / wb), (byte)Math.Round(g[best] / wb), (byte)Math.Round(b[best] / wb));
    }

    /// <summary>Clamps lightness so the accent stays readable as text/fill on a dark or light surface.</summary>
    public static Rgb ForSurface(Rgb c, bool darkSurface)
    {
        var (h, s, l) = ToHsl(c);
        l = darkSurface ? Math.Clamp(l, 0.58, 0.72) : Math.Clamp(l, 0.32, 0.45);
        s = Math.Clamp(s, 0.35, 0.85);
        return FromHsl(h, s, l);
    }

    static (double H, double S, double V) ToHsv(byte r8, byte g8, byte b8)
    {
        double r = r8 / 255.0, g = g8 / 255.0, b = b8 / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
        double h = d == 0 ? 0 : max == r ? 60 * (((g - b) / d) % 6) : max == g ? 60 * ((b - r) / d + 2) : 60 * ((r - g) / d + 4);
        if (h < 0) h += 360;
        return (h, max == 0 ? 0 : d / max, max);
    }

    static (double H, double S, double L) ToHsl(Rgb c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min, l = (max + min) / 2;
        double h = d == 0 ? 0 : max == r ? 60 * (((g - b) / d) % 6) : max == g ? 60 * ((b - r) / d + 2) : 60 * ((r - g) / d + 4);
        if (h < 0) h += 360;
        double s = d == 0 ? 0 : d / (1 - Math.Abs(2 * l - 1));
        return (h, s, l);
    }

    static Rgb FromHsl(double h, double s, double l)
    {
        double c = (1 - Math.Abs(2 * l - 1)) * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = l - c / 2;
        var (r, g, b) = h switch
        {
            < 60 => (c, x, 0.0), < 120 => (x, c, 0.0), < 180 => (0.0, c, x),
            < 240 => (0.0, x, c), < 300 => (x, 0.0, c), _ => (c, 0.0, x),
        };
        return new Rgb(To8(r + m), To8(g + m), To8(b + m));
    }

    static byte To8(double v) => (byte)Math.Round(Math.Clamp(v, 0, 1) * 255);
}
