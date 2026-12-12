using Samaia.Core.Library;
using Samaia.Core.Models;

namespace Samaia.Infrastructure.Metadata;

public sealed class TagLibMetadataReader : IMetadataReader
{
    public TrackMetadata Read(string path)
    {
        try
        {
            using var f = TagLib.File.Create(new ReadOnlyFile(path));
            var t = f.Tag;
            return new TrackMetadata(
                Clean(t.Title), Clean(t.FirstPerformer), Clean(t.Album), Clean(t.FirstAlbumArtist),
                t.Track > 0 ? (int)t.Track : null, t.Disc > 0 ? (int)t.Disc : null, t.Year > 0 ? (int)t.Year : null,
                Clean(t.FirstGenre), f.Properties?.Duration ?? TimeSpan.Zero, t.Pictures is { Length: > 0 });
        }
        catch (Exception e) when (e is TagLib.CorruptFileException or TagLib.UnsupportedFormatException or IOException
                                      or UnauthorizedAccessException or ArgumentException or NullReferenceException or IndexOutOfRangeException or OverflowException)
        {
            // Damaged or unknown tags must never stop a scan (spec 5.1): file-name fallback, unknown duration.
            return new TrackMetadata(null, null, null, null, null, null, null, null, TimeSpan.Zero, false);
        }
    }

    public byte[]? ReadArtwork(string path)
    {
        try
        {
            using var f = TagLib.File.Create(new ReadOnlyFile(path));
            var pics = f.Tag.Pictures;
            if (pics is not { Length: > 0 }) return null;
            var front = pics.FirstOrDefault(p => p.Type == TagLib.PictureType.FrontCover) ?? pics[0];
            return front.Data?.Data;
        }
        catch (Exception e) when (e is TagLib.CorruptFileException or TagLib.UnsupportedFormatException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim().Replace("\0", "");

    /// <summary>Opens files read-only and shareable so scanning never blocks other programs (or modifies files).</summary>
    sealed class ReadOnlyFile(string path) : TagLib.File.IFileAbstraction
    {
        public string Name => path;
        public Stream ReadStream => new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        public Stream WriteStream => throw new NotSupportedException("Samaia never modifies media files.");
        public void CloseStream(Stream stream) => stream.Dispose();
    }
}
