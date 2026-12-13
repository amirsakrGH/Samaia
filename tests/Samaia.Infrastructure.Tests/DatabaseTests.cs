using Microsoft.Data.Sqlite;
using Samaia.Core.Models;
using Samaia.Core.Persistence;
using Samaia.Infrastructure.Database;
using Samaia.Infrastructure.Persistence;

namespace Samaia.Infrastructure.Tests;

public sealed class DatabaseTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "samaia-db-" + Guid.NewGuid().ToString("N"));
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

    static Track MakeTrack(string path, long? folder = null, string title = "t") => new()
    {
        Path = path, FolderId = folder, FileSize = 123, LastWriteUtc = new DateTime(2025, 1, 2, 3, 4, 5, DateTimeKind.Utc),
        FileKey = "k-" + path, Title = title, Artist = "مشاري العفاسي", Duration = TimeSpan.FromMinutes(12), TrackNumber = 1,
    };

    [Fact]
    public void Creates_schema_with_wal_and_current_version()
    {
        var db = Create();
        Assert.Equal(2, db.SchemaVersion);
        using var c = db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "PRAGMA journal_mode;";
        Assert.Equal("wal", cmd.ExecuteScalar());
    }

    [Fact]
    public async Task Data_survives_reopen_with_arabic_text()
    {
        var repo = new SqliteLibraryRepository(Create());
        var folder = await repo.AddFolderAsync(Path.Combine(_dir, "القرآن"), Ct);
        await repo.UpsertTracksAsync([MakeTrack(Path.Combine(_dir, "القرآن", "001 الفاتحة.mp3"), folder.Id, "سُورَةُ الفَاتِحَة")], Ct);
        SqliteConnection.ClearAllPools();

        var reopened = new SqliteLibraryRepository(Create());
        var tracks = await reopened.GetTracksAsync(Ct);
        var t = Assert.Single(tracks);
        Assert.Equal("سُورَةُ الفَاتِحَة", t.Title);
        Assert.Equal("مشاري العفاسي", t.Artist);
        Assert.Equal(new DateTime(2025, 1, 2, 3, 4, 5, DateTimeKind.Utc), t.LastWriteUtc);
        Assert.Equal(TimeSpan.FromMinutes(12), t.Duration);
    }

    [Fact]
    public async Task Upsert_updates_by_path_and_hostile_strings_are_stored_literally()
    {
        var repo = new SqliteLibraryRepository(Create());
        string evil = "x'); DROP TABLE tracks; --";
        await repo.UpsertTracksAsync([MakeTrack(@"C:\a.mp3", title: evil)], Ct);
        await repo.UpsertTracksAsync([MakeTrack(@"c:\A.MP3", title: "renamed")], Ct); // same path, case-insensitive
        var t = Assert.Single(await repo.GetTracksAsync(Ct));
        Assert.Equal("renamed", t.Title);
        await repo.UpsertTracksAsync([MakeTrack(@"C:\b.mp3", title: evil)], Ct);
        Assert.Contains(await repo.GetTracksAsync(Ct), x => x.Title == evil);
    }

    [Fact]
    public async Task Removing_folder_removes_only_library_rows()
    {
        var repo = new SqliteLibraryRepository(Create());
        var f = await repo.AddFolderAsync(_dir, Ct);
        string file = Path.Combine(_dir, "keep.mp3");
        File.WriteAllText(file, "x");
        await repo.UpsertTracksAsync([MakeTrack(file, f.Id)], Ct);
        await repo.RemoveFolderAsync(f.Id, Ct);
        Assert.Empty(await repo.GetTracksAsync(Ct));
        Assert.True(File.Exists(file));
    }

    [Fact]
    public async Task Availability_and_index_round_trip()
    {
        var repo = new SqliteLibraryRepository(Create());
        var f = await repo.AddFolderAsync(_dir, Ct);
        await repo.UpsertTracksAsync([MakeTrack(@"C:\x\1.mp3", f.Id), MakeTrack(@"C:\x\2.mp3", f.Id)], Ct);
        var index = await repo.GetFolderIndexAsync(f.Id, Ct);
        Assert.Equal(2, index.Count);
        await repo.SetAvailabilityAsync([index[@"C:\x\1.mp3"].Id], false, Ct);
        var tracks = await repo.GetTracksAsync(Ct);
        Assert.False(tracks.Single(t => t.Path.EndsWith("1.mp3")).IsAvailable);
        Assert.True(tracks.Single(t => t.Path.EndsWith("2.mp3")).IsAvailable);
    }

    [Fact]
    public async Task Resume_and_queue_round_trip()
    {
        var repo = new SqlitePlaybackRepository(Create());
        var p = new ResumePoint("key1", @"C:\lecture.mp3", TimeSpan.FromMinutes(33), TimeSpan.FromMinutes(90), DateTime.UtcNow);
        await repo.SaveResumeAsync(p, Ct);
        await repo.SaveResumeAsync(p with { Position = TimeSpan.FromMinutes(34) }, Ct);
        Assert.Equal(TimeSpan.FromMinutes(34), (await repo.GetResumeAsync("key1", Ct))!.Position);
        await repo.ClearResumeAsync("key1", Ct);
        Assert.Null(await repo.GetResumeAsync("key1", Ct));

        await repo.SaveQueueAsync([@"C:\1.mp3", @"C:\2.mp3"], 1, TimeSpan.FromSeconds(42), Ct);
        var (paths, idx, pos) = await repo.LoadQueueAsync(Ct);
        Assert.Equal([@"C:\1.mp3", @"C:\2.mp3"], paths);
        Assert.Equal(1, idx);
        Assert.Equal(TimeSpan.FromSeconds(42), pos);
    }

    // Record equality compares collections by reference, so compare them separately.
    static void AssertSettings(AppSettings expected, AppSettings actual)
    {
        Assert.Equal(expected.EqualizerGainsDb, actual.EqualizerGainsDb);
        Assert.Equal(expected.Hotkeys, actual.Hotkeys);
        Assert.Equal(expected, actual with { EqualizerGainsDb = expected.EqualizerGainsDb, Hotkeys = expected.Hotkeys });
    }

    [Fact]
    public async Task Settings_round_trip_and_defaults_on_bad_json()
    {
        var db = Create();
        var repo = new SqliteSettingsRepository(db);
        AssertSettings(new AppSettings(), await repo.LoadAsync(Ct));
        var s = new AppSettings { Language = AppLanguage.English, Volume = 0.3, OutputDeviceId = "{dev}", EqualizerGainsDb = [6, 5, 4, 2, 0, 0, 0, 0, 0, -3],
            Theme = AppTheme.Glass, Mode = PlayerMode.Pill, MinimizeToTray = true, MiniPlacement = new("\\\\?\\DISPLAY#X", new(-1920, 40, 340, 170), 340, 170),
            MainPlacement = new("\\\\?\\DISPLAY#Y", new(100, 80, 1550, 975), 1240, 780), MainMaximized = true,
            Hotkeys = new() { [HotkeyAction.ToggleGhost] = "Ctrl+Shift+G" } };
        await repo.SaveAsync(s, Ct);
        AssertSettings(s, await repo.LoadAsync(Ct));

        using (var c = db.Open())
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "UPDATE settings SET value = '{not json' WHERE key = 'app'";
            cmd.ExecuteNonQuery();
        }
        AssertSettings(new AppSettings(), await repo.LoadAsync(Ct));

        using (var c = db.Open())
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = """UPDATE settings SET value = '{"Volume":0.5,"FutureSetting":true}' WHERE key = 'app'""";
            cmd.ExecuteNonQuery();
        }
        AssertSettings(new AppSettings { Volume = 0.5 }, await repo.LoadAsync(Ct));
    }

    [Fact]
    public void Corrupt_database_is_quarantined_not_deleted()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllBytes(DbPath, Enumerable.Repeat((byte)0x5A, 8192).ToArray());
        var db = Create();
        Assert.NotNull(db.QuarantinedPath);
        Assert.True(File.Exists(db.QuarantinedPath));
        Assert.Equal(2, db.SchemaVersion);
    }

    [Fact]
    public void Database_with_damaged_inner_pages_is_quarantined()
    {
        // Valid header, damaged b-tree pages: opening works but quick_check throws "malformed".
        var db = Create();
        using (var c = db.Open())
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "INSERT INTO settings(key, value) VALUES($k, $v)";
            var k = cmd.Parameters.Add("$k", SqliteType.Text);
            cmd.Parameters.AddWithValue("$v", new string('x', 500));
            for (int i = 0; i < 200; i++) { k.Value = "k" + i; cmd.ExecuteNonQuery(); }
        }
        SqliteConnection.ClearAllPools();
        using (var f = new FileStream(DbPath, FileMode.Open, FileAccess.Write))
        {
            f.Position = 4096 * 4;
            f.Write(Enumerable.Repeat((byte)0x5A, 4096 * 8).ToArray());
        }

        var recovered = Create();
        Assert.NotNull(recovered.QuarantinedPath);
        Assert.True(File.Exists(recovered.QuarantinedPath));
        Assert.Equal(2, recovered.SchemaVersion);
    }

    [Fact]
    public void Newer_schema_is_refused_without_modification()
    {
        Create();
        SqliteConnection.ClearAllPools();
        using (var c = new SqliteConnection($"Data Source={DbPath}"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "PRAGMA user_version = 99;";
            cmd.ExecuteNonQuery();
        }
        SqliteConnection.ClearAllPools();
        Assert.Throws<InvalidOperationException>(() => Create());
    }
}
