using System.Diagnostics;
using Samaia.Core.Library;
using Samaia.Core.Models;
using Samaia.Core.Persistence;

namespace Samaia.Infrastructure.Library;

/// <summary>
/// Incremental, cancellable folder scanner. Directory links (junctions/symlinks) are not followed, which also
/// rules out link loops. Inaccessible directories are skipped. Database writes are batched in transactions.
/// </summary>
public sealed class LibraryScanner(ILibraryRepository repo, IMetadataReader metadata) : ILibraryScanner
{
    const int BatchSize = 200;
    static readonly TimeSpan ProgressInterval = TimeSpan.FromMilliseconds(250);

    public Task<ScanResult> ScanAsync(LibraryFolder folder, bool fullRescan, IProgress<ScanProgress>? progress, CancellationToken ct)
        => Task.Run(() => Scan(folder, fullRescan, progress, ct), ct);

    async Task<ScanResult> Scan(LibraryFolder folder, bool fullRescan, IProgress<ScanProgress>? progress, CancellationToken ct)
    {
        var index = await repo.GetFolderIndexAsync(folder.Id, ct).ConfigureAwait(false);
        if (!Directory.Exists(folder.Path))
        {
            // Removable/network source missing: keep every record, flag it unavailable (spec 11.4).
            var ids = index.Values.Where(v => v.IsAvailable).Select(v => v.Id).ToList();
            await repo.SetAvailabilityAsync(ids, false, ct).ConfigureAwait(false);
            await repo.SetFolderStateAsync(folder.Id, false, null, ct).ConfigureAwait(false);
            return new ScanResult(0, 0, 0, ids.Count, 0, false);
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var batch = new List<Track>(BatchSize);
        var reappeared = new List<long>();
        int added = 0, updated = 0, unchanged = 0, unreadable = 0, read = 0;
        var clock = Stopwatch.StartNew();
        string? currentDir = null;

        foreach (var file in EnumerateAudioFiles(folder.Path, d => currentDir = d, ct))
        {
            ct.ThrowIfCancellationRequested();
            seen.Add(file.FullName);
            index.TryGetValue(file.FullName, out var existing);
            var mtime = file.LastWriteTimeUtc;
            if (!fullRescan && existing is not null && existing.FileSize == file.Length && existing.LastWriteUtc == mtime)
            {
                unchanged++;
                if (!existing.IsAvailable) reappeared.Add(existing.Id);
            }
            else
            {
                var track = ReadTrack(file, folder.Id, ref unreadable);
                if (track is not null)
                {
                    batch.Add(track);
                    if (existing is null) added++; else updated++;
                    read++;
                }
                if (batch.Count >= BatchSize)
                {
                    await repo.UpsertTracksAsync(batch, ct).ConfigureAwait(false);
                    batch.Clear();
                }
            }
            if (clock.Elapsed >= ProgressInterval)
            {
                progress?.Report(new ScanProgress(seen.Count, read, currentDir));
                clock.Restart();
            }
        }
        if (batch.Count > 0) await repo.UpsertTracksAsync(batch, ct).ConfigureAwait(false);
        if (reappeared.Count > 0) await repo.SetAvailabilityAsync(reappeared, true, ct).ConfigureAwait(false);

        var missing = index.Where(kv => kv.Value.IsAvailable && !seen.Contains(kv.Key)).Select(kv => kv.Value.Id).ToList();
        if (missing.Count > 0) await repo.SetAvailabilityAsync(missing, false, ct).ConfigureAwait(false);
        await repo.SetFolderStateAsync(folder.Id, true, DateTime.UtcNow, ct).ConfigureAwait(false);
        progress?.Report(new ScanProgress(seen.Count, read, null));
        return new ScanResult(added, updated, unchanged, missing.Count, unreadable, true);
    }

    Track? ReadTrack(FileInfo file, long folderId, ref int unreadable)
    {
        try
        {
            var m = metadata.Read(file.FullName);
            return new Track
            {
                Path = file.FullName, FolderId = folderId, FileSize = file.Length, LastWriteUtc = file.LastWriteTimeUtc,
                FileKey = FileFingerprint.Compute(file.FullName),
                Title = m.DisplayTitle(file.FullName), Artist = m.Artist, Album = m.Album, AlbumArtist = m.AlbumArtist,
                TrackNumber = m.TrackNumber, DiscNumber = m.DiscNumber, Year = m.Year, Genre = m.Genre,
                Duration = m.Duration, HasArtwork = m.HasArtwork,
            };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            unreadable++; // locked or permission-denied file: skip, keep scanning
            return null;
        }
    }

    static IEnumerable<FileInfo> EnumerateAudioFiles(string root, Action<string> onDirectory, CancellationToken ct)
    {
        var options = new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = false, AttributesToSkip = FileAttributes.System };
        var stack = new Stack<DirectoryInfo>();
        stack.Push(new DirectoryInfo(root));
        while (stack.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var dir = stack.Pop();
            onDirectory(dir.FullName);
            IEnumerable<FileSystemInfo> entries;
            try { entries = dir.EnumerateFileSystemInfos("*", options).ToList(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { continue; }
            foreach (var entry in entries)
            {
                if (entry is DirectoryInfo sub)
                {
                    if ((sub.Attributes & FileAttributes.ReparsePoint) == 0) stack.Push(sub); // never follow links: no loops
                }
                else if (entry is FileInfo f && AudioFormats.IsSupported(f.Name)) yield return f;
            }
        }
    }
}
