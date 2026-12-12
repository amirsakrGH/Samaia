namespace Samaia.Infrastructure.Database;

/// <summary>Append-only list: index i upgrades schema v(i) → v(i+1). Never edit a shipped migration.</summary>
internal static class Migrations
{
    public static readonly IReadOnlyList<string> All =
    [
        // v1: library, resume, settings, queue
        """
        CREATE TABLE library_folders(
            id INTEGER PRIMARY KEY,
            path TEXT NOT NULL UNIQUE COLLATE NOCASE,
            added_utc TEXT NOT NULL,
            last_scan_utc TEXT,
            is_available INTEGER NOT NULL DEFAULT 1);
        CREATE TABLE tracks(
            id INTEGER PRIMARY KEY,
            folder_id INTEGER REFERENCES library_folders(id) ON DELETE CASCADE,
            path TEXT NOT NULL UNIQUE COLLATE NOCASE,
            file_size INTEGER NOT NULL,
            last_write_utc INTEGER NOT NULL,
            file_key TEXT,
            title TEXT NOT NULL,
            artist TEXT, album TEXT, album_artist TEXT,
            track_no INTEGER, disc_no INTEGER, year INTEGER, genre TEXT,
            duration_ms INTEGER NOT NULL,
            has_artwork INTEGER NOT NULL,
            is_available INTEGER NOT NULL DEFAULT 1,
            added_utc TEXT NOT NULL);
        CREATE INDEX ix_tracks_folder ON tracks(folder_id);
        CREATE INDEX ix_tracks_file_key ON tracks(file_key);
        CREATE TABLE resume_positions(
            file_key TEXT PRIMARY KEY,
            path TEXT NOT NULL,
            position_ms INTEGER NOT NULL,
            duration_ms INTEGER NOT NULL,
            updated_utc TEXT NOT NULL);
        CREATE TABLE settings(key TEXT PRIMARY KEY, value TEXT NOT NULL);
        CREATE TABLE queue_items(position INTEGER PRIMARY KEY, path TEXT NOT NULL);
        """,
        // v2: search index, history, bookmarks, playlists, loudness cache.
        // samaia_norm() is registered on every connection by SamaiaDatabase.Open (Arabic-aware folding).
        """
        CREATE VIRTUAL TABLE tracks_fts USING fts5(search, tokenize = 'unicode61');
        INSERT INTO tracks_fts(rowid, search)
            SELECT id, samaia_norm(concat_ws(' ', title, artist, album, album_artist, genre, path)) FROM tracks;
        CREATE TRIGGER tracks_fts_ai AFTER INSERT ON tracks BEGIN
            INSERT INTO tracks_fts(rowid, search) VALUES (new.id, samaia_norm(concat_ws(' ', new.title, new.artist, new.album, new.album_artist, new.genre, new.path)));
        END;
        CREATE TRIGGER tracks_fts_ad AFTER DELETE ON tracks BEGIN
            DELETE FROM tracks_fts WHERE rowid = old.id;
        END;
        CREATE TRIGGER tracks_fts_au AFTER UPDATE OF title, artist, album, album_artist, genre, path ON tracks BEGIN
            UPDATE tracks_fts SET search = samaia_norm(concat_ws(' ', new.title, new.artist, new.album, new.album_artist, new.genre, new.path)) WHERE rowid = new.id;
        END;
        CREATE TABLE history(
            id INTEGER PRIMARY KEY,
            file_key TEXT,
            path TEXT NOT NULL,
            title TEXT NOT NULL,
            played_utc TEXT NOT NULL,
            position_ms INTEGER NOT NULL DEFAULT 0,
            duration_ms INTEGER NOT NULL);
        CREATE INDEX ix_history_played ON history(played_utc);
        CREATE TABLE bookmarks(
            id INTEGER PRIMARY KEY,
            file_key TEXT NOT NULL,
            path TEXT NOT NULL,
            position_ms INTEGER NOT NULL,
            note TEXT NOT NULL,
            created_utc TEXT NOT NULL);
        CREATE INDEX ix_bookmarks_key ON bookmarks(file_key, position_ms);
        CREATE TABLE playlists(id INTEGER PRIMARY KEY, name TEXT NOT NULL, created_utc TEXT NOT NULL);
        CREATE TABLE playlist_items(
            playlist_id INTEGER NOT NULL REFERENCES playlists(id) ON DELETE CASCADE,
            position INTEGER NOT NULL,
            path TEXT NOT NULL,
            PRIMARY KEY(playlist_id, position));
        CREATE TABLE loudness(file_key TEXT PRIMARY KEY, lufs REAL NOT NULL, peak REAL NOT NULL, measured_utc TEXT NOT NULL);
        """,
    ];
}
