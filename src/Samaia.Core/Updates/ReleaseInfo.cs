using System.Text.Json;

namespace Samaia.Core.Updates;

public sealed record ReleaseAsset(string Name, string DownloadUrl, long Size, string? Sha256);

public sealed record ReleaseInfo(Version Version, string Tag, string PageUrl, IReadOnlyList<ReleaseAsset> Assets)
{
    public ReleaseAsset? Installer => Assets.FirstOrDefault(a => a.Name == UpdatePolicy.InstallerName);
}

/// <summary>Rules for the update check: which release is newer, and which downloads are trusted.</summary>
public static class UpdatePolicy
{
    public const string Owner = "amirsakrGH", Repo = "Samaia";
    public const string InstallerName = "Samaia-Setup-x64.exe";
    public static readonly Uri LatestReleaseApi = new($"https://api.github.com/repos/{Owner}/{Repo}/releases/latest");
    public static readonly string ReleasesPage = $"https://github.com/{Owner}/{Repo}/releases/latest";

    /// <summary>"v1.2.3" or "1.2" → 1.2.3 / 1.2.0. Anything else is rejected.</summary>
    public static bool TryParseTag(string? tag, out Version version)
    {
        version = new Version(0, 0, 0);
        if (string.IsNullOrWhiteSpace(tag)) return false;
        var s = tag.Trim().TrimStart('v', 'V');
        if (!Version.TryParse(s, out var v) || v.Major < 0) return false;
        version = Normalize(v);
        return true;
    }

    /// <summary>Compares major.minor.build only (the revision part is build noise).</summary>
    public static bool IsNewer(Version latest, Version current) => Normalize(latest) > Normalize(current);

    static Version Normalize(Version v) => new(v.Major, Math.Max(0, v.Minor), Math.Max(0, v.Build));

    /// <summary>Only https downloads of this repository's own release assets are accepted.</summary>
    public static bool IsTrustedDownload(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u)
        && u.Scheme == Uri.UriSchemeHttps
        && u.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase)
        && u.AbsolutePath.StartsWith($"/{Owner}/{Repo}/releases/download/", StringComparison.OrdinalIgnoreCase);

    /// <summary>Parses GitHub's "latest release" JSON. Drafts, pre-releases and malformed data give null.</summary>
    public static ReleaseInfo? ParseLatest(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            if (r.ValueKind != JsonValueKind.Object) return null;
            if (Bool(r, "draft") || Bool(r, "prerelease")) return null;
            var tag = Str(r, "tag_name");
            if (!TryParseTag(tag, out var version)) return null;
            var assets = new List<ReleaseAsset>();
            if (r.TryGetProperty("assets", out var arr) && arr.ValueKind == JsonValueKind.Array)
                foreach (var a in arr.EnumerateArray())
                {
                    if (Str(a, "name") is not { } name || Str(a, "browser_download_url") is not { } url) continue;
                    long size = a.TryGetProperty("size", out var sz) && sz.TryGetInt64(out var n) ? n : 0;
                    var digest = Str(a, "digest"); // "sha256:<hex>" on assets uploaded since mid-2025
                    string? sha = digest is not null && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) && digest.Length == 71
                        ? digest[7..].ToLowerInvariant() : null;
                    assets.Add(new ReleaseAsset(name, url, size, sha));
                }
            return new ReleaseInfo(version, tag!, Str(r, "html_url") ?? ReleasesPage, assets);
        }
        catch (JsonException) { return null; }
    }

    static string? Str(JsonElement e, string name) => e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
    static bool Bool(JsonElement e, string name) => e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.True;
}
