using Samaia.Core.Models;
using Samaia.Core.Persistence;

namespace Samaia.Core.Library;

public static class AudioFormats
{
    /// <summary>Extensions offered in pickers and indexed by the scanner. Content is still sniffed before decoding.</summary>
    public static readonly IReadOnlySet<string> Extensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { ".mp3", ".flac", ".wav", ".aac", ".m4a", ".mp4", ".ogg", ".oga", ".opus", ".wma" };

    public static bool IsSupported(string path) => Extensions.Contains(System.IO.Path.GetExtension(path));
}

public interface IMetadataReader
{
    /// <summary>Reads tags; never throws for damaged tags (falls back to file name). Call off the UI thread.</summary>
    TrackMetadata Read(string path);
    /// <summary>Embedded front cover (or first picture) bytes, or null.</summary>
    byte[]? ReadArtwork(string path);
}

public sealed record ScanProgress(int FilesSeen, int FilesRead, string? CurrentDirectory);
public sealed record ScanResult(int Added, int Updated, int Unchanged, int MarkedUnavailable, int Unreadable, bool FolderAvailable);

public interface ILibraryScanner
{
    /// <summary>Incremental scan (size + mtime). Missing files are marked unavailable, never deleted.</summary>
    Task<ScanResult> ScanAsync(LibraryFolder folder, bool fullRescan, IProgress<ScanProgress>? progress, CancellationToken ct);
}
