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
