using System.Net;
using System.Security.Cryptography;
using Samaia.Core.Updates;
using Samaia.Infrastructure.Updates;

namespace Samaia.Infrastructure.Tests;

public sealed class UpdateServiceTests : IDisposable
{
    const string Url = "https://github.com/amirsakrGH/Samaia/releases/download/v9.9.9/Samaia-Setup-x64.exe";
    readonly string _dir = Path.Combine(Path.GetTempPath(), "samaia-upd-" + Guid.NewGuid().ToString("N"));
    readonly byte[] _payload = RandomNumberGenerator.GetBytes(200_000);
    CancellationToken Ct => TestContext.Current.CancellationToken;
    string Target => Path.Combine(_dir, "setup.exe");

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    sealed class Fake(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            return Task.FromResult(respond(request));
        }
    }

    UpdateService Service(byte[] body, out Fake fake)
    {
        fake = new Fake(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) });
        return new UpdateService(new HttpClient(fake));
    }

    ReleaseAsset Asset(string? sha = null, string url = Url, long? size = null) =>
        new("Samaia-Setup-x64.exe", url, size ?? _payload.Length, sha ?? Convert.ToHexStringLower(SHA256.HashData(_payload)));

    [Fact]
    public async Task Downloads_the_installer_when_the_checksum_matches()
    {
        var progress = new List<double>();
        await Service(_payload, out _).DownloadAsync(Asset(), Target, new SyncProgress(progress), Ct);
        Assert.Equal(_payload, await File.ReadAllBytesAsync(Target, Ct));
        Assert.Equal(1.0, progress[^1], 3);
    }

    [Fact]
    public async Task A_tampered_download_is_deleted_and_refused()
    {
        var tampered = (byte[])_payload.Clone();
        tampered[1000] ^= 0xFF;
        await Assert.ThrowsAsync<InvalidDataException>(() => Service(tampered, out _).DownloadAsync(Asset(), Target, null, Ct));
        Assert.False(File.Exists(Target));
    }

    [Fact]
    public async Task A_truncated_or_oversized_download_is_refused()
    {
        await Assert.ThrowsAsync<InvalidDataException>(() => Service(_payload[..1000], out _).DownloadAsync(Asset(), Target, null, Ct));
        await Assert.ThrowsAsync<InvalidDataException>(() => Service([.. _payload, 1, 2, 3], out _).DownloadAsync(Asset(), Target, null, Ct));
        Assert.False(File.Exists(Target));
    }

    [Theory]
    [InlineData("https://evil.example/amirsakrGH/Samaia/releases/download/v9/Samaia-Setup-x64.exe")]
    [InlineData("http://github.com/amirsakrGH/Samaia/releases/download/v9/Samaia-Setup-x64.exe")]
    public async Task Untrusted_addresses_are_never_requested(string url)
    {
        var svc = Service(_payload, out var fake);
        await Assert.ThrowsAsync<InvalidDataException>(() => svc.DownloadAsync(Asset(url: url), Target, null, Ct));
        Assert.Equal(0, fake.Calls);
    }

    [Fact]
    public async Task No_published_checksum_means_no_install()
    {
        var svc = Service(_payload, out var fake);
        await Assert.ThrowsAsync<InvalidDataException>(() => svc.DownloadAsync(new ReleaseAsset("Samaia-Setup-x64.exe", Url, _payload.Length, null), Target, null, Ct));
        Assert.Equal(0, fake.Calls);
    }

    [Fact]
    public async Task Latest_release_is_null_when_github_does_not_answer_ok()
    {
        var svc = new UpdateService(new HttpClient(new Fake(_ => new HttpResponseMessage(HttpStatusCode.Forbidden))));
        Assert.Null(await svc.GetLatestAsync(Ct));
    }

    sealed class SyncProgress(List<double> values) : IProgress<double> { public void Report(double v) => values.Add(v); }
}
