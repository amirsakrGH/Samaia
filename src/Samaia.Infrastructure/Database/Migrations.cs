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
    ];
}
