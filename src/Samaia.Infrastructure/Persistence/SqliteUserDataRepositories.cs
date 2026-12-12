using Microsoft.Data.Sqlite;
using Samaia.Core.Persistence;
using Samaia.Infrastructure.Database;
using static Samaia.Infrastructure.Persistence.SqliteLibraryRepository;

namespace Samaia.Infrastructure.Persistence;

internal static class Db
{
    /// <summary>One pooled connection per operation, always off the caller's thread.</summary>
    public static Task<T> Run<T>(this SamaiaDatabase db, Func<SqliteConnection, T> work, CancellationToken ct) => Task.Run(() =>
    {
        using var c = db.Open();
        return work(c);
    }, ct);

    public static SqliteCommand Cmd(this SqliteConnection c, string sql, params (string Name, object? Value)[] args)
    {
        var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (n, v) in args) cmd.Parameters.AddWithValue(n, v ?? DBNull.Value);
        return cmd;
    }
}

public sealed class SqliteHistoryRepository(SamaiaDatabase db) : IHistoryRepository
{
    const int MaxEntries = 5000;

    public Task<long> AddAsync(string? fileKey, string path, string title, TimeSpan duration, CancellationToken ct = default) => db.Run(c =>
    {
        using var cmd = c.Cmd("""
            INSERT INTO history(file_key, path, title, played_utc, duration_ms) VALUES($k, $p, $t, $u, $d);
            SELECT last_insert_rowid();
            """, ("$k", fileKey), ("$p", path), ("$t", title), ("$u", FormatUtc(DateTime.UtcNow)), ("$d", (long)duration.TotalMilliseconds));
        long id = (long)cmd.ExecuteScalar()!;
        using var trim = c.Cmd("DELETE FROM history WHERE id <= (SELECT id FROM history ORDER BY id DESC LIMIT 1 OFFSET $n)", ("$n", MaxEntries));
        trim.ExecuteNonQuery();
        return id;
    }, ct);

    public Task UpdatePositionAsync(long id, TimeSpan position, CancellationToken ct = default) => db.Run(c =>
    {
        using var cmd = c.Cmd("UPDATE history SET position_ms = $p WHERE id = $id", ("$p", (long)position.TotalMilliseconds), ("$id", id));
        return cmd.ExecuteNonQuery();
    }, ct);

    public Task<IReadOnlyList<HistoryEntry>> GetRecentAsync(int limit = 500, CancellationToken ct = default) => db.Run<IReadOnlyList<HistoryEntry>>(c =>
    {
        using var cmd = c.Cmd("SELECT id, file_key, path, title, played_utc, position_ms, duration_ms FROM history ORDER BY id DESC LIMIT $n", ("$n", limit));
        using var r = cmd.ExecuteReader();
        var list = new List<HistoryEntry>();
        while (r.Read())
            list.Add(new HistoryEntry(r.GetInt64(0), r.IsDBNull(1) ? null : r.GetString(1), r.GetString(2), r.GetString(3), ParseUtc(r.GetString(4)),
                TimeSpan.FromMilliseconds(r.GetInt64(5)), TimeSpan.FromMilliseconds(r.GetInt64(6))));
        return list;
    }, ct);

    public Task DeleteAsync(long id, CancellationToken ct = default) => db.Run(c => { using var cmd = c.Cmd("DELETE FROM history WHERE id = $id", ("$id", id)); return cmd.ExecuteNonQuery(); }, ct);
    public Task ClearAsync(CancellationToken ct = default) => db.Run(c => { using var cmd = c.Cmd("DELETE FROM history"); return cmd.ExecuteNonQuery(); }, ct);
}

public sealed class SqliteBookmarkRepository(SamaiaDatabase db) : IBookmarkRepository
{
    const string Columns = "id, file_key, path, position_ms, note, created_utc";

    public Task<Bookmark> AddAsync(string fileKey, string path, TimeSpan position, string note, CancellationToken ct = default) => db.Run(c =>
    {
        var created = DateTime.UtcNow;
        using var cmd = c.Cmd("INSERT INTO bookmarks(file_key, path, position_ms, note, created_utc) VALUES($k, $p, $pos, $n, $u); SELECT last_insert_rowid();",
            ("$k", fileKey), ("$p", path), ("$pos", (long)position.TotalMilliseconds), ("$n", note), ("$u", FormatUtc(created)));
        return new Bookmark((long)cmd.ExecuteScalar()!, fileKey, path, TimeSpan.FromMilliseconds((long)position.TotalMilliseconds), note, created);
    }, ct);

    public Task RenameAsync(long id, string note, CancellationToken ct = default) => db.Run(c => { using var cmd = c.Cmd("UPDATE bookmarks SET note = $n WHERE id = $id", ("$n", note), ("$id", id)); return cmd.ExecuteNonQuery(); }, ct);
    public Task DeleteAsync(long id, CancellationToken ct = default) => db.Run(c => { using var cmd = c.Cmd("DELETE FROM bookmarks WHERE id = $id", ("$id", id)); return cmd.ExecuteNonQuery(); }, ct);

    public Task<IReadOnlyList<Bookmark>> GetForFileAsync(string fileKey, CancellationToken ct = default) =>
        Query($"SELECT {Columns} FROM bookmarks WHERE file_key = $k ORDER BY position_ms", ct, ("$k", fileKey));

    public Task<IReadOnlyList<Bookmark>> GetAllAsync(CancellationToken ct = default) =>
        Query($"SELECT {Columns} FROM bookmarks ORDER BY created_utc DESC", ct);

    Task<IReadOnlyList<Bookmark>> Query(string sql, CancellationToken ct, params (string, object?)[] args) => db.Run<IReadOnlyList<Bookmark>>(c =>
    {
        using var cmd = c.Cmd(sql, args);
        using var r = cmd.ExecuteReader();
        var list = new List<Bookmark>();
        while (r.Read())
            list.Add(new Bookmark(r.GetInt64(0), r.GetString(1), r.GetString(2), TimeSpan.FromMilliseconds(r.GetInt64(3)), r.GetString(4), ParseUtc(r.GetString(5))));
        return list;
    }, ct);
}

public sealed class SqlitePlaylistRepository(SamaiaDatabase db) : IPlaylistRepository
{
    public Task<IReadOnlyList<Playlist>> GetAllAsync(CancellationToken ct = default) => db.Run<IReadOnlyList<Playlist>>(c =>
    {
        using var cmd = c.Cmd("SELECT p.id, p.name, (SELECT count(*) FROM playlist_items i WHERE i.playlist_id = p.id) FROM playlists p ORDER BY p.name COLLATE NOCASE");
        using var r = cmd.ExecuteReader();
        var list = new List<Playlist>();
        while (r.Read()) list.Add(new Playlist(r.GetInt64(0), r.GetString(1), r.GetInt32(2)));
        return list;
    }, ct);

    public Task<Playlist> CreateAsync(string name, IReadOnlyList<string> paths, CancellationToken ct = default) => db.Run(c =>
    {
        using var tx = c.BeginTransaction();
        using var cmd = c.Cmd("INSERT INTO playlists(name, created_utc) VALUES($n, $u); SELECT last_insert_rowid();", ("$n", name), ("$u", FormatUtc(DateTime.UtcNow)));
        cmd.Transaction = tx;
        long id = (long)cmd.ExecuteScalar()!;
        WriteItems(c, tx, id, paths);
        tx.Commit();
        return new Playlist(id, name, paths.Count);
    }, ct);

    public Task RenameAsync(long id, string name, CancellationToken ct = default) => db.Run(c => { using var cmd = c.Cmd("UPDATE playlists SET name = $n WHERE id = $id", ("$n", name), ("$id", id)); return cmd.ExecuteNonQuery(); }, ct);
    public Task DeleteAsync(long id, CancellationToken ct = default) => db.Run(c => { using var cmd = c.Cmd("DELETE FROM playlists WHERE id = $id", ("$id", id)); return cmd.ExecuteNonQuery(); }, ct);

    public Task<IReadOnlyList<string>> GetItemsAsync(long id, CancellationToken ct = default) => db.Run<IReadOnlyList<string>>(c =>
    {
        using var cmd = c.Cmd("SELECT path FROM playlist_items WHERE playlist_id = $id ORDER BY position", ("$id", id));
        using var r = cmd.ExecuteReader();
        var list = new List<string>();
        while (r.Read()) list.Add(r.GetString(0));
        return list;
    }, ct);

    public Task SetItemsAsync(long id, IReadOnlyList<string> paths, CancellationToken ct = default) => db.Run(c =>
    {
        using var tx = c.BeginTransaction();
        using (var del = c.Cmd("DELETE FROM playlist_items WHERE playlist_id = $id", ("$id", id))) { del.Transaction = tx; del.ExecuteNonQuery(); }
        WriteItems(c, tx, id, paths);
        tx.Commit();
        return 0;
    }, ct);

    static void WriteItems(SqliteConnection c, SqliteTransaction tx, long id, IReadOnlyList<string> paths)
    {
        using var cmd = c.Cmd("INSERT INTO playlist_items(playlist_id, position, path) VALUES($id, $pos, $p)", ("$id", id));
        cmd.Transaction = tx;
        var pos = cmd.Parameters.Add("$pos", SqliteType.Integer);
        var path = cmd.Parameters.Add("$p", SqliteType.Text);
        for (int i = 0; i < paths.Count; i++) { pos.Value = i; path.Value = paths[i]; cmd.ExecuteNonQuery(); }
    }
}

public sealed class SqliteLoudnessRepository(SamaiaDatabase db) : ILoudnessRepository
{
    public Task<LoudnessInfo?> GetAsync(string fileKey, CancellationToken ct = default) => db.Run(c =>
    {
        using var cmd = c.Cmd("SELECT lufs, peak FROM loudness WHERE file_key = $k", ("$k", fileKey));
        using var r = cmd.ExecuteReader();
        return r.Read() ? new LoudnessInfo(r.GetDouble(0), r.GetDouble(1)) : null;
    }, ct);

    public Task SaveAsync(string fileKey, LoudnessInfo info, CancellationToken ct = default) => db.Run(c =>
    {
        using var cmd = c.Cmd("INSERT INTO loudness(file_key, lufs, peak, measured_utc) VALUES($k, $l, $p, $u) ON CONFLICT(file_key) DO UPDATE SET lufs = excluded.lufs, peak = excluded.peak, measured_utc = excluded.measured_utc",
            ("$k", fileKey), ("$l", info.IntegratedLufs), ("$p", info.SamplePeak), ("$u", FormatUtc(DateTime.UtcNow)));
        return cmd.ExecuteNonQuery();
    }, ct);
}
