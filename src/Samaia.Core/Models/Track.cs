namespace Samaia.Core.Models;

/// <summary>An indexed local audio file. The original file is never modified by Samaia.</summary>
public sealed record Track
{
    public long Id { get; init; }
    public required string Path { get; init; }
    public long? FolderId { get; init; }
    public long FileSize { get; init; }
    public DateTime LastWriteUtc { get; init; }
    /// <summary>Content fingerprint (size + head/tail hash) used for resume positions; survives renames/moves.</summary>
    public string? FileKey { get; init; }
    public required string Title { get; init; }
    public string? Artist { get; init; }
    public string? Album { get; init; }
    public string? AlbumArtist { get; init; }
    public int? TrackNumber { get; init; }
    public int? DiscNumber { get; init; }
    public int? Year { get; init; }
    public string? Genre { get; init; }
    public TimeSpan Duration { get; init; }
    public bool HasArtwork { get; init; }
    public bool IsAvailable { get; init; } = true;
}
