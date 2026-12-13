using System.Globalization;
using Microsoft.Data.Sqlite;
using Samaia.Core.Models;
using Samaia.Core.Persistence;
using Samaia.Infrastructure.Database;

namespace Samaia.Infrastructure.Persistence;

public sealed class SqliteLibraryRepository(SamaiaDatabase db) : ILibraryRepository
{
    const string TrackColumns = "id, folder_id, path, file_size, last_write_utc, file_key, title, artist, album, album_artist, track_no, disc_no, year, genre, duration_ms, has_artwork, is_available";

    public Task<IReadOnlyList<LibraryFolder>> GetFoldersAsync(CancellationToken ct = default) => Run<IReadOnlyList<LibraryFolder>>(c =>
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT id, path, added_utc, last_scan_utc, is_available FROM library_folders ORDER BY path";
        using var r = cmd.ExecuteReader();
        var list = new List<LibraryFolder>();
        while (r.Read())
            list.Add(new LibraryFolder(r.GetInt64(0), r.GetString(1), ParseUtc(r.GetString(2)), r.IsDBNull(3) ? null : ParseUtc(r.GetString(3)), r.GetInt64(4) != 0));
        return list;
    }, ct);

    /// <summary>
    /// Adds a library folder. Folders never nest (a track belongs to one folder, so nesting made every rescan re-read
    /// the shared files): a folder inside an existing one returns that one; a folder above existing ones absorbs them.
    /// </summary>
    public Task<LibraryFolder> AddFolderAsync(string path, CancellationToken ct = default) => Run(c =>
    {
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        using var tx = c.BeginTransaction();
        var existing = new List<(long Id, string Path)>();
        using (var list = c.CreateCommand())
        {
            list.Transaction = tx;
            list.CommandText = "SELECT id, path FROM library_folders";
            using var r = list.ExecuteReader();
            while (r.Read()) existing.Add((r.GetInt64(0), r.GetString(1)));
        }
        if (existing.FirstOrDefault(f => IsSameOrInside(full, f.Path)) is { Path: not null } parent) full = parent.Path;

        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "INSERT INTO library_folders(path, added_utc) VALUES($p, $t) ON CONFLICT(path) DO NOTHING; SELECT id FROM library_folders WHERE path = $p;";
        cmd.Parameters.AddWithValue("$p", full);
        cmd.Parameters.AddWithValue("$t", FormatUtc(DateTime.UtcNow));
        long id = (long)cmd.ExecuteScalar()!;

        foreach (var child in existing.Where(f => f.Id != id && IsSameOrInside(f.Path, full)))
        {
            using var move = c.CreateCommand();
            move.Transaction = tx;
            move.CommandText = "UPDATE tracks SET folder_id = $id WHERE folder_id = $child; DELETE FROM library_folders WHERE id = $child;";
            move.Parameters.AddWithValue("$id", id);
            move.Parameters.AddWithValue("$child", child.Id);
            move.ExecuteNonQuery();
        }

        using var get = c.CreateCommand();
        get.Transaction = tx;
        get.CommandText = "SELECT id, path, added_utc, last_scan_utc, is_available FROM library_folders WHERE id = $id";
        get.Parameters.AddWithValue("$id", id);
        LibraryFolder folder;
        using (var r = get.ExecuteReader())
        {
            r.Read();
            folder = new LibraryFolder(r.GetInt64(0), r.GetString(1), ParseUtc(r.GetString(2)), r.IsDBNull(3) ? null : ParseUtc(r.GetString(3)), r.GetInt64(4) != 0);
        }
        tx.Commit();
        return folder;
    }, ct);

    static bool IsSameOrInside(string path, string folder)
    {
        folder = Path.TrimEndingDirectorySeparator(folder);
        return path.Equals(folder, StringComparison.OrdinalIgnoreCase)
            || path.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    public Task RemoveFolderAsync(long folderId, CancellationToken ct = default) => Run(c =>
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = "DELETE FROM library_folders WHERE id = $id"; // tracks cascade; files on disk untouched
        cmd.Parameters.AddWithValue("$id", folderId);
        return cmd.ExecuteNonQuery();
    }, ct);

    public Task SetFolderStateAsync(long folderId, bool isAvailable, DateTime? scannedUtc, CancellationToken ct = default) => Run(c =>
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = "UPDATE library_folders SET is_available = $a, last_scan_utc = COALESCE($s, last_scan_utc) WHERE id = $id";
        cmd.Parameters.AddWithValue("$a", isAvailable ? 1 : 0);
        cmd.Parameters.AddWithValue("$s", scannedUtc is { } s ? FormatUtc(s) : DBNull.Value);
        cmd.Parameters.AddWithValue("$id", folderId);
        return cmd.ExecuteNonQuery();
    }, ct);

    public Task<Dictionary<string, IndexedFile>> GetFolderIndexAsync(long folderId, CancellationToken ct = default) => Run(c =>
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT path, id, file_size, last_write_utc, is_available FROM tracks WHERE folder_id = $f";
        cmd.Parameters.AddWithValue("$f", folderId);
        using var r = cmd.ExecuteReader();
        var map = new Dictionary<string, IndexedFile>(StringComparer.OrdinalIgnoreCase);
        while (r.Read()) map[r.GetString(0)] = new IndexedFile(r.GetInt64(1), r.GetInt64(2), new DateTime(r.GetInt64(3), DateTimeKind.Utc), r.GetInt64(4) != 0);
        return map;
    }, ct);

    public Task UpsertTracksAsync(IReadOnlyCollection<Track> tracks, CancellationToken ct = default) => Run(c =>
    {
        using var tx = c.BeginTransaction();
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO tracks(folder_id, path, file_size, last_write_utc, file_key, title, artist, album, album_artist, track_no, disc_no, year, genre, duration_ms, has_artwork, is_available, added_utc)
            VALUES($folder, $path, $size, $mtime, $key, $title, $artist, $album, $aa, $tn, $dn, $year, $genre, $dur, $art, 1, $added)
            ON CONFLICT(path) DO UPDATE SET folder_id=excluded.folder_id, file_size=excluded.file_size, last_write_utc=excluded.last_write_utc,
              file_key=excluded.file_key, title=excluded.title, artist=excluded.artist, album=excluded.album, album_artist=excluded.album_artist,
              track_no=excluded.track_no, disc_no=excluded.disc_no, year=excluded.year, genre=excluded.genre, duration_ms=excluded.duration_ms,
              has_artwork=excluded.has_artwork, is_available=1;
            """;
        var p = new Dictionary<string, SqliteParameter>();
        foreach (var name in new[] { "$folder", "$path", "$size", "$mtime", "$key", "$title", "$artist", "$album", "$aa", "$tn", "$dn", "$year", "$genre", "$dur", "$art", "$added" })
            p[name] = cmd.Parameters.Add(name, SqliteType.Text);
        string added = FormatUtc(DateTime.UtcNow);
        foreach (var t in tracks)
        {
            ct.ThrowIfCancellationRequested();
            p["$folder"].Value = (object?)t.FolderId ?? DBNull.Value;
            p["$path"].Value = t.Path;
            p["$size"].Value = t.FileSize;
            p["$mtime"].Value = t.LastWriteUtc.Ticks;
            p["$key"].Value = (object?)t.FileKey ?? DBNull.Value;
            p["$title"].Value = t.Title;
            p["$artist"].Value = (object?)t.Artist ?? DBNull.Value;
            p["$album"].Value = (object?)t.Album ?? DBNull.Value;
            p["$aa"].Value = (object?)t.AlbumArtist ?? DBNull.Value;
            p["$tn"].Value = (object?)t.TrackNumber ?? DBNull.Value;
            p["$dn"].Value = (object?)t.DiscNumber ?? DBNull.Value;
            p["$year"].Value = (object?)t.Year ?? DBNull.Value;
            p["$genre"].Value = (object?)t.Genre ?? DBNull.Value;
            p["$dur"].Value = (long)t.Duration.TotalMilliseconds;
            p["$art"].Value = t.HasArtwork ? 1 : 0;
            p["$added"].Value = added;
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
        return 0;
    }, ct);

    public Task SetAvailabilityAsync(IReadOnlyCollection<long> trackIds, bool isAvailable, CancellationToken ct = default) => Run(c =>
    {
        using var tx = c.BeginTransaction();
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "UPDATE tracks SET is_available = $a WHERE id = $id";
        cmd.Parameters.AddWithValue("$a", isAvailable ? 1 : 0);
        var id = cmd.Parameters.Add("$id", SqliteType.Integer);
        foreach (var t in trackIds) { id.Value = t; cmd.ExecuteNonQuery(); }
        tx.Commit();
        return 0;
    }, ct);

    public Task<IReadOnlyList<Track>> GetTracksAsync(CancellationToken ct = default) => Run<IReadOnlyList<Track>>(c =>
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = $"SELECT {TrackColumns} FROM tracks ORDER BY album COLLATE NOCASE, disc_no, track_no, title COLLATE NOCASE";
        using var r = cmd.ExecuteReader();
        var list = new List<Track>();
        while (r.Read()) { ct.ThrowIfCancellationRequested(); list.Add(ReadTrack(r)); }
        return list;
    }, ct);

    public Task<Track?> GetTrackByPathAsync(string path, CancellationToken ct = default) => Run(c =>
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = $"SELECT {TrackColumns} FROM tracks WHERE path = $p";
        cmd.Parameters.AddWithValue("$p", path);
        using var r = cmd.ExecuteReader();
        return r.Read() ? ReadTrack(r) : null;
    }, ct);

    public Task RemoveTrackAsync(long trackId, CancellationToken ct = default) => Run(c =>
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = "DELETE FROM tracks WHERE id = $id";
        cmd.Parameters.AddWithValue("$id", trackId);
        return cmd.ExecuteNonQuery();
    }, ct);

    public Task<IReadOnlyList<Track>> SearchAsync(string query, int limit = 500, CancellationToken ct = default)
    {
        if (Samaia.Core.Library.SearchText.ToFtsQuery(query) is not { } match) return GetTracksAsync(ct);
        return Run<IReadOnlyList<Track>>(c =>
        {
            using var cmd = c.CreateCommand();
            cmd.CommandText = $"""
                SELECT {string.Join(", ", TrackColumns.Split(", ").Select(x => "t." + x))}
                FROM tracks_fts f JOIN tracks t ON t.id = f.rowid
                WHERE tracks_fts MATCH $q ORDER BY bm25(tracks_fts) LIMIT $n
                """;
            cmd.Parameters.AddWithValue("$q", match);
            cmd.Parameters.AddWithValue("$n", limit);
            using var r = cmd.ExecuteReader();
            var list = new List<Track>();
            while (r.Read()) list.Add(ReadTrack(r));
            return list;
        }, ct);
    }

    static Track ReadTrack(SqliteDataReader r) => new()
    {
        Id = r.GetInt64(0),
        FolderId = r.IsDBNull(1) ? null : r.GetInt64(1),
        Path = r.GetString(2),
        FileSize = r.GetInt64(3),
        LastWriteUtc = new DateTime(r.GetInt64(4), DateTimeKind.Utc),
        FileKey = r.IsDBNull(5) ? null : r.GetString(5),
        Title = r.GetString(6),
        Artist = r.IsDBNull(7) ? null : r.GetString(7),
        Album = r.IsDBNull(8) ? null : r.GetString(8),
        AlbumArtist = r.IsDBNull(9) ? null : r.GetString(9),
        TrackNumber = r.IsDBNull(10) ? null : r.GetInt32(10),
        DiscNumber = r.IsDBNull(11) ? null : r.GetInt32(11),
        Year = r.IsDBNull(12) ? null : r.GetInt32(12),
        Genre = r.IsDBNull(13) ? null : r.GetString(13),
        Duration = TimeSpan.FromMilliseconds(r.GetInt64(14)),
        HasArtwork = r.GetInt64(15) != 0,
        IsAvailable = r.GetInt64(16) != 0,
    };

    internal static string FormatUtc(DateTime d) => d.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
    internal static DateTime ParseUtc(string s) => DateTime.Parse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

    Task<T> Run<T>(Func<SqliteConnection, T> work, CancellationToken ct) => Task.Run(() =>
    {
        using var c = db.Open();
        return work(c);
    }, ct);
}
