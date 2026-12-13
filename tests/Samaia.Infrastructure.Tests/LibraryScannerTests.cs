using System.Diagnostics;
using Microsoft.Data.Sqlite;
using Samaia.Infrastructure.Database;
using Samaia.Infrastructure.Library;
using Samaia.Infrastructure.Metadata;
using Samaia.Infrastructure.Persistence;

namespace Samaia.Infrastructure.Tests;

public sealed class LibraryScannerTests : IDisposable
{
    readonly string _root = Path.Combine(Path.GetTempPath(), "samaia-scan-" + Guid.NewGuid().ToString("N"));
    readonly string _media;
    readonly SqliteLibraryRepository _repo;
    readonly LibraryScanner _scanner;
    CancellationToken Ct => TestContext.Current.CancellationToken;
    static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "fixtures", name);

    public LibraryScannerTests()
    {
        _media = Path.Combine(_root, "media");
        Directory.CreateDirectory(Path.Combine(_media, "القرآن الكريم", "nested"));
        File.Copy(Fixture("سورة الفاتحة.mp3"), Path.Combine(_media, "القرآن الكريم", "001.mp3"));
        File.Copy(Fixture("tone.flac"), Path.Combine(_media, "القرآن الكريم", "nested", "lesson.flac"));
        File.Copy(Fixture("tone.opus"), Path.Combine(_media, "talk.opus"));
        File.Copy(Fixture("garbage.mp3"), Path.Combine(_media, "broken.mp3"));
        File.WriteAllText(Path.Combine(_media, "notes.txt"), "not audio");
        // Junction back to the root: must not be followed (loop protection).
        RunCmd($"mklink /J \"{Path.Combine(_media, "loop")}\" \"{_media}\"");
        var db = new SamaiaDatabase(Path.Combine(_root, "samaia.db"));
        db.Initialize();
        _repo = new SqliteLibraryRepository(db);
        _scanner = new LibraryScanner(_repo, new TagLibMetadataReader());
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        RunCmd($"rmdir \"{Path.Combine(_media, "loop")}\"");
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }

    static void RunCmd(string args)
    {
        using var p = Process.Start(new ProcessStartInfo("cmd.exe", "/c " + args) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true })!;
        p.WaitForExit();
    }

    [Fact]
    public async Task Indexes_audio_reads_arabic_tags_and_skips_links()
    {
        var folder = await _repo.AddFolderAsync(_media, Ct);
        var result = await _scanner.ScanAsync(folder, false, null, Ct);
        Assert.Equal(4, result.Added); // 001.mp3, lesson.flac, talk.opus, broken.mp3 — nothing via the junction
        var tracks = await _repo.GetTracksAsync(Ct);
        var fatiha = tracks.Single(t => t.Path.EndsWith("001.mp3"));
        Assert.Equal("سُورَةُ الفَاتِحَة", fatiha.Title);
        Assert.Equal("مشاري راشد العفاسي", fatiha.Artist);
        Assert.InRange(fatiha.Duration.TotalSeconds, 5.9, 6.1);
        Assert.Equal("broken", tracks.Single(t => t.Path.EndsWith("broken.mp3")).Title); // filename fallback
        Assert.All(tracks, t => Assert.False(string.IsNullOrEmpty(t.FileKey)));
        Assert.DoesNotContain(tracks, t => t.Path.Contains(@"\loop\"));
    }

    [Fact]
    public async Task Rescan_is_incremental_and_marks_missing_files_unavailable()
    {
        var folder = await _repo.AddFolderAsync(_media, Ct);
        await _scanner.ScanAsync(folder, false, null, Ct);

        var again = await _scanner.ScanAsync(folder, false, null, Ct);
        Assert.Equal((0, 0, 4), (again.Added, again.Updated, again.Unchanged));

        File.SetLastWriteTimeUtc(Path.Combine(_media, "talk.opus"), DateTime.UtcNow.AddMinutes(-1));
        File.Delete(Path.Combine(_media, "broken.mp3"));
        var third = await _scanner.ScanAsync(folder, false, null, Ct);
        Assert.Equal((0, 1, 2, 1), (third.Added, third.Updated, third.Unchanged, third.MarkedUnavailable));
        var tracks = await _repo.GetTracksAsync(Ct);
        Assert.Equal(4, tracks.Count); // record kept
        Assert.False(tracks.Single(t => t.Path.EndsWith("broken.mp3")).IsAvailable);

        var full = await _scanner.ScanAsync(folder, true, null, Ct);
        Assert.Equal(3, full.Updated);
    }

    [Fact]
    public async Task Nested_folders_merge_so_rescans_stay_incremental()
    {
        string quran = Path.Combine(_media, "القرآن الكريم");
        var child = await _repo.AddFolderAsync(quran, Ct);
        await _scanner.ScanAsync(child, false, null, Ct);

        var parent = await _repo.AddFolderAsync(_media + Path.DirectorySeparatorChar, Ct); // absorbs the child, keeps its tracks
        Assert.Equal(_media, parent.Path);
        Assert.Equal(parent.Id, Assert.Single(await _repo.GetFoldersAsync(Ct)).Id);
        var first = await _scanner.ScanAsync(parent, false, null, Ct);
        Assert.Equal((2, 2), (first.Added, first.Unchanged)); // the child's two files are not re-read

        var inside = await _repo.AddFolderAsync(Path.Combine(quran, "nested"), Ct); // inside an existing folder: same folder
        Assert.Equal(parent.Id, inside.Id);
        var again = await _scanner.ScanAsync(inside, false, null, Ct);
        Assert.Equal((0, 0, 4), (again.Added, again.Updated, again.Unchanged));
    }

    [Fact]
    public async Task Missing_folder_keeps_records_and_flags_unavailable()
    {
        var folder = await _repo.AddFolderAsync(_media, Ct);
        await _scanner.ScanAsync(folder, false, null, Ct);
        string moved = _media + "-away";
        RunCmd($"rmdir \"{Path.Combine(_media, "loop")}\"");
        Directory.Move(_media, moved);
        try
        {
            var r = await _scanner.ScanAsync(folder, false, null, Ct);
            Assert.False(r.FolderAvailable);
            var tracks = await _repo.GetTracksAsync(Ct);
            Assert.Equal(4, tracks.Count);
            Assert.All(tracks, t => Assert.False(t.IsAvailable));
            Assert.False((await _repo.GetFoldersAsync(Ct)).Single().IsAvailable);
        }
        finally { Directory.Move(moved, _media); }
    }

    [Fact]
    public async Task Scan_can_be_cancelled()
    {
        var folder = await _repo.AddFolderAsync(_media, Ct);
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _scanner.ScanAsync(folder, false, null, cts.Token));
    }

    [Fact]
    public void Fingerprint_is_stable_across_copies_and_differs_by_content()
    {
        string a = Path.Combine(_root, "a.flac"), b = Path.Combine(_root, "b.flac");
        File.Copy(Fixture("tone.flac"), a);
        File.Copy(Fixture("tone.flac"), b);
        Assert.Equal(FileFingerprint.Compute(a), FileFingerprint.Compute(b));
        Assert.NotEqual(FileFingerprint.Compute(a), FileFingerprint.Compute(Fixture("tone.opus")));
    }
}
