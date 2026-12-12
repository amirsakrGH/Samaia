using Samaia.Core.Models;

namespace Samaia.Core.Persistence;

public sealed record LibraryFolder(long Id, string Path, DateTime AddedUtc, DateTime? LastScanUtc, bool IsAvailable);

/// <summary>Index entry used for incremental scans: unchanged files (same size + mtime) are not re-read.</summary>
public sealed record IndexedFile(long Id, long FileSize, DateTime LastWriteUtc, bool IsAvailable);

public interface ILibraryRepository
{
    Task<IReadOnlyList<LibraryFolder>> GetFoldersAsync(CancellationToken ct = default);
    Task<LibraryFolder> AddFolderAsync(string path, CancellationToken ct = default);
    /// <summary>Removes the folder and its tracks from the library. Files on disk are never touched.</summary>
    Task RemoveFolderAsync(long folderId, CancellationToken ct = default);
    Task SetFolderStateAsync(long folderId, bool isAvailable, DateTime? scannedUtc, CancellationToken ct = default);
    Task<Dictionary<string, IndexedFile>> GetFolderIndexAsync(long folderId, CancellationToken ct = default);
    /// <summary>Inserts or updates by path in one transaction.</summary>
    Task UpsertTracksAsync(IReadOnlyCollection<Track> tracks, CancellationToken ct = default);
    Task SetAvailabilityAsync(IReadOnlyCollection<long> trackIds, bool isAvailable, CancellationToken ct = default);
    Task<IReadOnlyList<Track>> GetTracksAsync(CancellationToken ct = default);
    Task<Track?> GetTrackByPathAsync(string path, CancellationToken ct = default);
    /// <summary>Removes one track from the library without deleting the file.</summary>
    Task RemoveTrackAsync(long trackId, CancellationToken ct = default);
    /// <summary>Instant local search over title/artist/album/genre/file name (Arabic-aware folding, prefix match).</summary>
    Task<IReadOnlyList<Track>> SearchAsync(string query, int limit = 500, CancellationToken ct = default);
}

public sealed record ResumePoint(string FileKey, string Path, TimeSpan Position, TimeSpan Duration, DateTime UpdatedUtc);

public interface IPlaybackRepository
{
    Task<ResumePoint?> GetResumeAsync(string fileKey, CancellationToken ct = default);
    Task SaveResumeAsync(ResumePoint point, CancellationToken ct = default);
    Task ClearResumeAsync(string fileKey, CancellationToken ct = default);
    Task SaveQueueAsync(IReadOnlyList<string> paths, int currentIndex, TimeSpan currentPosition, CancellationToken ct = default);
    Task<(IReadOnlyList<string> Paths, int CurrentIndex, TimeSpan Position)> LoadQueueAsync(CancellationToken ct = default);
}

public interface ISettingsRepository
{
    Task<AppSettings> LoadAsync(CancellationToken ct = default);
    Task SaveAsync(AppSettings settings, CancellationToken ct = default);
}

public sealed record HistoryEntry(long Id, string? FileKey, string Path, string Title, DateTime PlayedUtc, TimeSpan Position, TimeSpan Duration);

/// <summary>Local playback history (never transmitted). Bounded in size.</summary>
public interface IHistoryRepository
{
    /// <summary>Records the start of a play; returns the entry id for later position updates.</summary>
    Task<long> AddAsync(string? fileKey, string path, string title, TimeSpan duration, CancellationToken ct = default);
    Task UpdatePositionAsync(long id, TimeSpan position, CancellationToken ct = default);
    Task<IReadOnlyList<HistoryEntry>> GetRecentAsync(int limit = 500, CancellationToken ct = default);
    Task DeleteAsync(long id, CancellationToken ct = default);
    Task ClearAsync(CancellationToken ct = default);
}

public sealed record Bookmark(long Id, string FileKey, string Path, TimeSpan Position, string Note, DateTime CreatedUtc);

public interface IBookmarkRepository
{
    Task<Bookmark> AddAsync(string fileKey, string path, TimeSpan position, string note, CancellationToken ct = default);
    Task RenameAsync(long id, string note, CancellationToken ct = default);
    Task DeleteAsync(long id, CancellationToken ct = default);
    /// <summary>Bookmarks of one file (by content key, so they survive renames), ordered by position.</summary>
    Task<IReadOnlyList<Bookmark>> GetForFileAsync(string fileKey, CancellationToken ct = default);
    Task<IReadOnlyList<Bookmark>> GetAllAsync(CancellationToken ct = default);
}

public sealed record Playlist(long Id, string Name, int Count);

public interface IPlaylistRepository
{
    Task<IReadOnlyList<Playlist>> GetAllAsync(CancellationToken ct = default);
    Task<Playlist> CreateAsync(string name, IReadOnlyList<string> paths, CancellationToken ct = default);
    Task RenameAsync(long id, string name, CancellationToken ct = default);
    Task DeleteAsync(long id, CancellationToken ct = default);
    Task<IReadOnlyList<string>> GetItemsAsync(long id, CancellationToken ct = default);
    Task SetItemsAsync(long id, IReadOnlyList<string> paths, CancellationToken ct = default);
}

public sealed record LoudnessInfo(double IntegratedLufs, double SamplePeak);

/// <summary>Measured loudness cache, keyed by content fingerprint.</summary>
public interface ILoudnessRepository
{
    Task<LoudnessInfo?> GetAsync(string fileKey, CancellationToken ct = default);
    Task SaveAsync(string fileKey, LoudnessInfo info, CancellationToken ct = default);
}
