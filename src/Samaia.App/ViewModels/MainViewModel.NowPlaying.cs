using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using Samaia.App.Localization;
using Samaia.Core.Lyrics;
using Serilog;

namespace Samaia.App.ViewModels;

public sealed partial class MainViewModel
{
    LrcDocument? _lyrics;
    int _nowVersion;

    public ObservableCollection<LyricLine> LyricLines { get; } = [];

    [ObservableProperty] string _nowTitle = "";
    [ObservableProperty] string? _nowArtist;
    /// <summary>Path of the current track (null when nothing is loaded); marks the playing library row.</summary>
    [ObservableProperty] string? _nowPath;
    [ObservableProperty] string? _nowAlbum;
    [ObservableProperty] ImageSource? _artwork;
    /// <summary>Encoded bytes behind <see cref="Artwork"/> (null when there is none); set before Artwork changes.</summary>
    public byte[]? ArtworkBytes { get; private set; }
    [ObservableProperty] bool _hasLyrics;
    [ObservableProperty] int _lyricIndex = -1;
    [ObservableProperty] string? _currentLyric;

    void OnCurrentChanged()
    {
        var path = Player.CurrentPath;
        NowPath = path;
        DurationSeconds = Player.CurrentDuration.TotalSeconds;
        SyncLoopState();
        RefreshQueue();
        if (path is not null) ErrorMessage = null;
        _ = LoadNowPlayingAsync(path);
        _ = RecordHistoryAsync(path);
        _ = LoadCurrentBookmarksAsync(path);
        EnsureLoudness();
    }

    /// <summary>Tags, artwork and lyrics are read off the UI thread; a newer track change discards stale results.</summary>
    async Task LoadNowPlayingAsync(string? path)
    {
        int version = ++_nowVersion;
        if (path is null)
        {
            NowTitle = Loc.Get("NothingPlaying");
            NowArtist = NowAlbum = null;
            ArtworkBytes = null;
            Artwork = null;
            ArtAccent = null;
            SetLyrics(null);
            return;
        }
        var track = _searchResult.FirstOrDefault(t => string.Equals(t.Path, path, StringComparison.OrdinalIgnoreCase));
        NowTitle = track?.Title ?? Path.GetFileNameWithoutExtension(path);
        NowArtist = track?.Artist;
        NowAlbum = track?.Album;
        try
        {
            var (meta, artBytes, art, lyrics, accent) = await Task.Run(() =>
            {
                var m = track is null ? _s.Metadata.Read(path) : null;
                var bytes = _s.Metadata.ReadArtwork(path);
                ImageSource? image = null;
                if (bytes is { Length: > 0 })
                {
                    try
                    {
                        var bmp = new BitmapImage();
                        bmp.BeginInit();
                        bmp.CacheOption = BitmapCacheOption.OnLoad;
                        bmp.DecodePixelWidth = 320; // decode small: memory stays flat for huge embedded covers
                        bmp.StreamSource = new MemoryStream(bytes);
                        bmp.EndInit();
                        bmp.Freeze();
                        image = bmp;
                    }
                    catch (Exception e) when (e is NotSupportedException or FileFormatException or InvalidOperationException) { /* damaged picture: use the emblem */ }
                }
                LrcDocument? doc = null;
                try { doc = LrcDocument.FindFor(path) is { } lrc ? LrcDocument.Load(lrc) : null; }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Information(e, "Lyrics not readable for {Path}", path); }
                Color? accent = null;
                try { accent = ComputeAccent(path, image as BitmapSource); }
                catch (Exception e) when (e is NotSupportedException or InvalidOperationException or ArgumentException) { Log.Debug(e, "Accent extraction failed"); }
                return (m, image is null ? null : bytes, image, doc, accent);
            });
            if (version != _nowVersion) return;
            if (meta is not null)
            {
                NowTitle = meta.DisplayTitle(path);
                NowArtist = meta.Artist;
                NowAlbum = meta.Album;
            }
            ArtworkBytes = artBytes;
            Artwork = art;
            ArtAccent = accent;
            SetLyrics(lyrics);
        }
        catch (Exception e) { Log.Warning(e, "Now-playing details failed for {Path}", path); }
    }

    void SetLyrics(LrcDocument? doc)
    {
        _lyrics = doc is { Lines.Count: > 0 } ? doc : null;
        LyricLines.Clear();
        if (_lyrics is not null) foreach (var l in _lyrics.Lines) LyricLines.Add(l);
        HasLyrics = _lyrics is not null;
        LyricIndex = -1;
        CurrentLyric = null;
    }

    /// <summary>O(log n) lookup per timer tick; the list only changes selection when the line changes.</summary>
    void UpdateLyrics(TimeSpan position)
    {
        if (_lyrics is null) return;
        int i = _lyrics.IndexAt(position);
        if (i == LyricIndex) return;
        LyricIndex = i;
        CurrentLyric = i >= 0 ? _lyrics.Lines[i].Text : null;
    }
}
