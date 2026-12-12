namespace Samaia.Core.Audio;

/// <summary>10-band graphic EQ (octave bands). Immutable; gains in dB, clamped to ±12.</summary>
public sealed record EqualizerSettings
{
    public const float MaxGainDb = 12f;
    public static readonly IReadOnlyList<double> BandHz = [31.25, 62.5, 125, 250, 500, 1000, 2000, 4000, 8000, 16000];

    public IReadOnlyList<float> GainsDb { get; }
    public bool Enabled { get; }

    public EqualizerSettings(IReadOnlyList<float> gainsDb, bool enabled = true)
    {
        if (gainsDb.Count != BandHz.Count) throw new ArgumentException($"Expected {BandHz.Count} bands.", nameof(gainsDb));
        GainsDb = gainsDb.Select(g => float.IsFinite(g) ? Math.Clamp(g, -MaxGainDb, MaxGainDb) : 0f).ToArray();
        Enabled = enabled;
    }

    public bool IsFlat => !Enabled || GainsDb.All(g => Math.Abs(g) < 0.05f);

    /// <summary>Negative pre-gain equal to the largest boost, so boosted bands cannot push a full-scale signal into clipping.</summary>
    public float PreampDb => IsFlat ? 0f : -Math.Max(0f, GainsDb.Max());

    public static EqualizerSettings Flat { get; } = new(new float[10]);

    public static IReadOnlyDictionary<string, EqualizerSettings> Presets { get; } = new Dictionary<string, EqualizerSettings>
    {
        ["flat"] = Flat,
        ["bass"] = new([6, 5, 4, 2, 0, 0, 0, 0, 0, 0]),
        ["treble"] = new([0, 0, 0, 0, 0, 1, 2, 4, 5, 6]),
        ["voice"] = new([-6, -4, -2, 0, 2, 3, 3, 2, 0, -2]),   // speech / recitation clarity
        ["loudness"] = new([5, 4, 1, 0, -1, 0, 0, 1, 3, 4]),
    };
}

/// <summary>Per-track loudness normalization gain. Lookups must be fast (cache); never block on file I/O.</summary>
public interface ITrackGainProvider
{
    /// <summary>Gain in dB to reach the reference loudness, or null when not measured yet.</summary>
    double? GetGainDb(string path);
}
