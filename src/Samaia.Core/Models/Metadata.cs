namespace Samaia.Core.Models;

/// <summary>Tag data read from a file. Null fields mean "absent", never "empty string".</summary>
public sealed record TrackMetadata(
    string? Title, string? Artist, string? Album, string? AlbumArtist,
    int? TrackNumber, int? DiscNumber, int? Year, string? Genre,
    TimeSpan Duration, bool HasArtwork)
{
    /// <summary>Title fallback: the file name without extension (spec 5.1).</summary>
    public string DisplayTitle(string path) => string.IsNullOrWhiteSpace(Title) ? System.IO.Path.GetFileNameWithoutExtension(path) : Title.Trim();
}
