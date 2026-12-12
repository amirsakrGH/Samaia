using Microsoft.Data.Sqlite;
using Samaia.Core.Library;
using Samaia.Core.Models;
using Samaia.Core.Persistence;
using Samaia.Infrastructure.Database;
using Samaia.Infrastructure.Persistence;

namespace Samaia.Infrastructure.Tests;

public sealed class UserDataTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "samaia-ud-" + Guid.NewGuid().ToString("N"));
    string DbPath => Path.Combine(_dir, "samaia.db");
    CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    SamaiaDatabase Create()
    {
        var db = new SamaiaDatabase(DbPath);
        db.Initialize();
        return db;
    }

    static Track T(string path, string title, string? artist = null) => new()
    {
        Path = path, FileSize = 1, LastWriteUtc = DateTime.UtcNow, Title = title, Artist = artist, Duration = TimeSpan.FromMinutes(3),
    };

    [Fact]
    public void Normalizer_folds_arabic_variants_and_latin_accents()
    {
        Assert.Equal(SearchText.Normalize("سورة الفاتحه"), SearchText.Normalize("سُورَةُ الفَاتِحَة"));
        Assert.Equal(SearchText.Normalize("احمد"), SearchText.Normalize("أحمـــد"));
        Assert.Equal(SearchText.Normalize("مصطفي"), SearchText.Normalize("مصطفى"));
        Assert.Equal("beyonce", SearchText.Normalize("Beyoncé"));
        Assert.Null(SearchText.ToFtsQuery("  \" * ) "));
        Assert.Equal("\"abc\"* \"de\"*", SearchText.ToFtsQuery("ab\"c DE"));
    }

    [Fact]
    public async Task Search_is_diacritic_insensitive_prefix_and_tracks_updates()
    {
        var repo = new SqliteLibraryRepository(Create());
        await repo.UpsertTracksAsync([
            T(@"C:\q\001.mp3", "سُورَةُ الفَاتِحَة", "مشاري راشد العفاسي"),
            T(@"C:\q\002.mp3", "سورة البقرة", "عبد الباسط"),
            T(@"C:\m\song.flac", "Beyoncé — Halo", "Beyoncé"),
        ], Ct);

        Assert.Equal(["سُورَةُ الفَاتِحَة"], (await repo.SearchAsync("سورة الفاتحه", ct: Ct)).Select(t => t.Title));
        Assert.Equal(2, (await repo.SearchAsync("سور", ct: Ct)).Count);           // prefix
        Assert.Single(await repo.SearchAsync("العفاس", ct: Ct));                    // artist
        Assert.Single(await repo.SearchAsync("beyonce halo", ct: Ct));              // accents + AND
        Assert.Single(await repo.SearchAsync("song", ct: Ct));                      // file name
        Assert.Empty(await repo.SearchAsync("\"; DROP TABLE tracks; --", ct: Ct)); // hostile input is just text
        Assert.Equal(3, (await repo.SearchAsync("", ct: Ct)).Count);                // empty = everything

        await repo.UpsertTracksAsync([T(@"C:\q\002.mp3", "Al-Baqarah")], Ct);       // update re-indexes
        Assert.Single(await repo.SearchAsync("baqarah", ct: Ct));
        Assert.Single(await repo.SearchAsync("سورة", ct: Ct));
        var removed = (await repo.GetTrackByPathAsync(@"C:\m\song.flac", Ct))!;
        await repo.RemoveTrackAsync(removed.Id, Ct);
        Assert.Empty(await repo.SearchAsync("halo", ct: Ct));
    }

    [Fact]
    public async Task Upgrading_a_v1_database_indexes_existing_tracks()
    {
        Directory.CreateDirectory(_dir);
        using (var c = new SqliteConnection($"Data Source={DbPath}"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE library_folders(id INTEGER PRIMARY KEY, path TEXT NOT NULL UNIQUE COLLATE NOCASE, added_utc TEXT NOT NULL, last_scan_utc TEXT, is_available INTEGER NOT NULL DEFAULT 1);
                CREATE TABLE tracks(id INTEGER PRIMARY KEY, folder_id INTEGER REFERENCES library_folders(id) ON DELETE CASCADE, path TEXT NOT NULL UNIQUE COLLATE NOCASE,
                  file_size INTEGER NOT NULL, last_write_utc INTEGER NOT NULL, file_key TEXT, title TEXT NOT NULL, artist TEXT, album TEXT, album_artist TEXT,
                  track_no INTEGER, disc_no INTEGER, year INTEGER, genre TEXT, duration_ms INTEGER NOT NULL, has_artwork INTEGER NOT NULL, is_available INTEGER NOT NULL DEFAULT 1, added_utc TEXT NOT NULL);
                CREATE TABLE resume_positions(file_key TEXT PRIMARY KEY, path TEXT NOT NULL, position_ms INTEGER NOT NULL, duration_ms INTEGER NOT NULL, updated_utc TEXT NOT NULL);
                CREATE TABLE settings(key TEXT PRIMARY KEY, value TEXT NOT NULL);
                CREATE TABLE queue_items(position INTEGER PRIMARY KEY, path TEXT NOT NULL);
                INSERT INTO tracks(path, file_size, last_write_utc, title, duration_ms, has_artwork, added_utc) VALUES('C:\x\a.mp3', 1, 0, 'سُورَةُ يس', 1000, 0, '2025-01-01');
                PRAGMA user_version = 1;
                """;
            cmd.ExecuteNonQuery();
        }
        SqliteConnection.ClearAllPools();
        var db = Create();
        Assert.Equal(2, db.SchemaVersion);
        Assert.True(File.Exists(DbPath + ".bak-v1"));
        Assert.Single(await new SqliteLibraryRepository(db).SearchAsync("يس", ct: Ct));
    }

    [Fact]
    public async Task History_bookmarks_playlists_and_loudness_round_trip()
    {
        var db = Create();
        var history = new SqliteHistoryRepository(db);
        long id = await history.AddAsync("k1", @"C:\a.mp3", "الفاتحة", TimeSpan.FromMinutes(5), Ct);
        await history.UpdatePositionAsync(id, TimeSpan.FromSeconds(42), Ct);
        var h = Assert.Single(await history.GetRecentAsync(ct: Ct));
        Assert.Equal(TimeSpan.FromSeconds(42), h.Position);
        await history.ClearAsync(Ct);
        Assert.Empty(await history.GetRecentAsync(ct: Ct));

        var bookmarks = new SqliteBookmarkRepository(db);
        var b2 = await bookmarks.AddAsync("k1", @"C:\a.mp3", TimeSpan.FromSeconds(90), "آية الكرسي", Ct);
        await bookmarks.AddAsync("k1", @"C:\a.mp3", TimeSpan.FromSeconds(10), "start", Ct);
        await bookmarks.AddAsync("k2", @"C:\b.mp3", TimeSpan.FromSeconds(1), "other", Ct);
        await bookmarks.RenameAsync(b2.Id, "ملاحظة", Ct);
        Assert.Equal(["start", "ملاحظة"], (await bookmarks.GetForFileAsync("k1", Ct)).Select(b => b.Note));
        await bookmarks.DeleteAsync(b2.Id, Ct);
        Assert.Equal(2, (await bookmarks.GetAllAsync(Ct)).Count);

        var playlists = new SqlitePlaylistRepository(db);
        var p = await playlists.CreateAsync("قائمتي", [@"C:\a.mp3", @"C:\b.mp3"], Ct);
        await playlists.SetItemsAsync(p.Id, [@"C:\b.mp3", @"C:\c.mp3", @"C:\a.mp3"], Ct);
        await playlists.RenameAsync(p.Id, "renamed", Ct);
        var all = Assert.Single(await playlists.GetAllAsync(Ct));
        Assert.Equal(("renamed", 3), (all.Name, all.Count));
        Assert.Equal([@"C:\b.mp3", @"C:\c.mp3", @"C:\a.mp3"], await playlists.GetItemsAsync(p.Id, Ct));
        await playlists.DeleteAsync(p.Id, Ct);
        Assert.Empty(await playlists.GetAllAsync(Ct));

        var loud = new SqliteLoudnessRepository(db);
        Assert.Null(await loud.GetAsync("k1", Ct));
        await loud.SaveAsync("k1", new LoudnessInfo(-14.2, 0.9), Ct);
        Assert.Equal(new LoudnessInfo(-14.2, 0.9), await loud.GetAsync("k1", Ct));
    }
}
