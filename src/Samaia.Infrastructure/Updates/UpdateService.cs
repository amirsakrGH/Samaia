using System.Net.Http.Headers;
using System.Security.Cryptography;
using Samaia.Core.Updates;

namespace Samaia.Infrastructure.Updates;

/// <summary>
/// The app's only network use: asks GitHub for the latest release and downloads its installer.
/// No identifiers are sent (a fixed User-Agent is required by the GitHub API). The installer is accepted only from this
/// repository's release URLs and only when its SHA-256 matches the digest GitHub publishes for the asset.
/// </summary>
public sealed class UpdateService(HttpClient http)
{
    const long MaxInstallerBytes = 400L * 1024 * 1024;

    public static HttpClient CreateClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Samaia-Updater", "1"));
        return http;
    }

    /// <summary>The latest published release, or null when it cannot be read (offline, rate-limited, malformed).</summary>
    public async Task<ReleaseInfo?> GetLatestAsync(CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, UpdatePolicy.LatestReleaseApi);
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        using var res = await http.SendAsync(req, ct).ConfigureAwait(false);
        if (!res.IsSuccessStatusCode) return null;
        return UpdatePolicy.ParseLatest(await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
    }

    /// <summary>Downloads the installer to <paramref name="targetPath"/>; deletes it and throws if it is not the published file.</summary>
    public async Task DownloadAsync(ReleaseAsset asset, string targetPath, IProgress<double>? progress, CancellationToken ct)
    {
        if (!UpdatePolicy.IsTrustedDownload(asset.DownloadUrl)) throw new InvalidDataException("Untrusted download address.");
        if (asset.Sha256 is null) throw new InvalidDataException("The release does not publish a checksum for the installer.");
        if (asset.Size <= 0 || asset.Size > MaxInstallerBytes) throw new InvalidDataException("Unexpected installer size.");

        Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
        try
        {
            using var res = await http.GetAsync(asset.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            res.EnsureSuccessStatusCode();
            await using var src = await res.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (var dst = new FileStream(targetPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                var buf = new byte[81920];
                long total = 0;
                int n;
                while ((n = await src.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
                {
                    total += n;
                    if (total > asset.Size) throw new InvalidDataException("The download is larger than the published installer.");
                    sha.AppendData(buf, 0, n);
                    await dst.WriteAsync(buf.AsMemory(0, n), ct).ConfigureAwait(false);
                    progress?.Report((double)total / asset.Size);
                }
                if (total != asset.Size) throw new InvalidDataException("The download is incomplete.");
            }
            if (!Convert.ToHexStringLower(sha.GetHashAndReset()).Equals(asset.Sha256, StringComparison.Ordinal))
                throw new InvalidDataException("The installer's checksum does not match the published one.");
        }
        catch
        {
            try { File.Delete(targetPath); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            throw;
        }
    }
}
