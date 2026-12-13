using Samaia.Core.Updates;

namespace Samaia.Core.Tests;

public class UpdatePolicyTests
{
    const string Sha = "3f1d0c4e8a5b6c7d8e9f00112233445566778899aabbccddeeff001122334455";

    static string Release(string tag, bool draft = false, bool pre = false, string digest = "sha256:" + Sha) => $$"""
        {"tag_name":"{{tag}}","draft":{{(draft ? "true" : "false")}},"prerelease":{{(pre ? "true" : "false")}},
         "html_url":"https://github.com/amirsakrGH/Samaia/releases/tag/{{tag}}",
         "assets":[
           {"name":"Samaia-Setup-x64.exe","size":1234,"digest":"{{digest}}",
            "browser_download_url":"https://github.com/amirsakrGH/Samaia/releases/download/{{tag}}/Samaia-Setup-x64.exe"},
           {"name":"Samaia-win-x64.zip","size":99,"browser_download_url":"https://github.com/amirsakrGH/Samaia/releases/download/{{tag}}/Samaia-win-x64.zip"}]}
        """;

    [Theory]
    [InlineData("v1.2.3", 1, 2, 3)]
    [InlineData("1.2", 1, 2, 0)]
    [InlineData(" V2.0.1 ", 2, 0, 1)]
    public void Parses_release_tags(string tag, int major, int minor, int build)
    {
        Assert.True(UpdatePolicy.TryParseTag(tag, out var v));
        Assert.Equal(new Version(major, minor, build), v);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("latest")]
    [InlineData("v1")]
    [InlineData("v1.2-beta")]
    public void Rejects_bad_tags(string? tag) => Assert.False(UpdatePolicy.TryParseTag(tag, out _));

    [Fact]
    public void Newer_ignores_the_revision_number()
    {
        Assert.True(UpdatePolicy.IsNewer(new Version(1, 1, 0), new Version(1, 0, 9, 0)));
        Assert.False(UpdatePolicy.IsNewer(new Version(1, 1, 0), new Version(1, 1, 0, 0))); // the app's own 4-part version
        Assert.False(UpdatePolicy.IsNewer(new Version(1, 0, 0), new Version(1, 1, 0, 0)));
        Assert.True(UpdatePolicy.IsNewer(new Version(1, 10, 0), new Version(1, 9, 0)));
    }

    [Fact]
    public void Reads_version_installer_and_its_sha256()
    {
        var r = UpdatePolicy.ParseLatest(Release("v1.2.0"));
        Assert.NotNull(r);
        Assert.Equal(new Version(1, 2, 0), r.Version);
        Assert.Equal(Sha, r.Installer?.Sha256);
        Assert.Equal(1234, r.Installer?.Size);
        Assert.True(UpdatePolicy.IsTrustedDownload(r.Installer?.DownloadUrl));
        Assert.Null(r.Assets.Single(a => a.Name.EndsWith(".zip")).Sha256);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void Ignores_drafts_and_prereleases(bool draft, bool pre) => Assert.Null(UpdatePolicy.ParseLatest(Release("v9.0.0", draft, pre)));

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("""{"tag_name":"nightly"}""")]
    public void Malformed_responses_give_no_release(string json) => Assert.Null(UpdatePolicy.ParseLatest(json));

    [Fact]
    public void A_malformed_digest_is_treated_as_missing()
        => Assert.Null(UpdatePolicy.ParseLatest(Release("v1.2.0", digest: "sha256:abc"))!.Installer!.Sha256);

    [Theory]
    [InlineData("https://github.com/amirsakrGH/Samaia/releases/download/v1.2.0/Samaia-Setup-x64.exe", true)]
    [InlineData("http://github.com/amirsakrGH/Samaia/releases/download/v1.2.0/Samaia-Setup-x64.exe", false)]
    [InlineData("https://github.com/someone-else/Samaia/releases/download/v1.2.0/Samaia-Setup-x64.exe", false)]
    [InlineData("https://evil.example/amirsakrGH/Samaia/releases/download/v1.2.0/Samaia-Setup-x64.exe", false)]
    [InlineData("https://github.com.evil.example/amirsakrGH/Samaia/releases/download/x.exe", false)]
    [InlineData(null, false)]
    public void Only_this_repositorys_release_downloads_are_trusted(string? url, bool trusted)
        => Assert.Equal(trusted, UpdatePolicy.IsTrustedDownload(url));
}
