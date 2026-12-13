using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Samaia.App.Localization;
using Samaia.Core.Persistence;

namespace Samaia.App.ViewModels;

/// <summary>Editable bookmark row: the note is saved when edited.</summary>
public sealed partial class BookmarkRow(MainViewModel owner, Bookmark bookmark) : ObservableObject
{
    public Bookmark Bookmark { get; private set; } = bookmark;
    public string PositionText => MainViewModel.Format(Bookmark.Position);
    public string FileName => System.IO.Path.GetFileNameWithoutExtension(Bookmark.Path);
    [ObservableProperty] string _note = bookmark.Note;
    partial void OnNoteChanged(string value)
    {
        Bookmark = Bookmark with { Note = value };
        owner.SaveBookmarkNote(Bookmark);
    }
}

public sealed partial class PlaylistRow(MainViewModel owner, Playlist playlist) : ObservableObject
{
    public Playlist Playlist { get; private set; } = playlist;
    [ObservableProperty] string _name = playlist.Name;
    partial void OnNameChanged(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return;
        Playlist = Playlist with { Name = value.Trim() };
        owner.SavePlaylistName(Playlist);
    }
}

public sealed partial class MainViewModel
{
    long? _historyId;
    string? _historyPath;

    public ObservableCollection<HistoryEntry> History { get; } = [];
    public ObservableCollection<BookmarkRow> CurrentBookmarks { get; } = [];
    public ObservableCollection<BookmarkRow> AllBookmarks { get; } = [];
    public ObservableCollection<PlaylistRow> Playlists { get; } = [];

    [ObservableProperty] string _newPlaylistName = "";

    async Task LoadListsAsync()
    {
        await Guard(ReloadHistoryAsync(), "Loading history");
        await Guard(ReloadAllBookmarksAsync(), "Loading bookmarks");
        await Guard(ReloadPlaylistsAsync(), "Loading playlists");
    }

    // ---- History ----

    async Task RecordHistoryAsync(string? path)
    {
        await CheckpointHistoryAsync(); // final position of the previous entry
        _historyId = null;
        _historyPath = path;
        if (path is null || !_settings.HistoryEnabled) return;
        try
        {
            long id = await _s.History.AddAsync(await FileKeyAsync(path), path, TitleFor(path), Player.CurrentDuration);
            if (_historyPath == path) _historyId = id;
            await ReloadHistoryAsync();
        }
        catch (Exception e) { Serilog.Log.Warning(e, "Recording history failed"); }
    }

    static Task<string?> FileKeyAsync(string path) => Task.Run(() =>
    {
        try { return Infrastructure.Library.FileFingerprint.Compute(path); }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException) { return null; }
    });

    async Task CheckpointHistoryAsync()
    {
        if (_historyId is not { } id || !string.Equals(_engine.CurrentPath, _historyPath, StringComparison.OrdinalIgnoreCase)) return;
        var pos = _engine.Position;
        await Guard(_s.History.UpdatePositionAsync(id, pos), "History checkpoint");
        for (int i = 0; i < History.Count; i++) // keep the visible row in step with the stored position
            if (History[i].Id == id) { History[i] = History[i] with { Position = pos }; break; }
    }

    async Task ReloadHistoryAsync()
    {
        var items = await _s.History.GetRecentAsync();
        History.Clear();
        foreach (var h in items) History.Add(h);
    }

    [RelayCommand] Task PlayHistory(HistoryEntry? h) => h is null ? Task.CompletedTask : Player.PlayFileAtAsync(h.Path, h.Position);

    [RelayCommand]
    async Task DeleteHistory(HistoryEntry? h)
    {
        if (h is null) return;
        await Guard(_s.History.DeleteAsync(h.Id), "Deleting history");
        History.Remove(h);
    }

    [RelayCommand]
    async Task ClearHistory()
    {
        if (!Confirm(Loc.Get("Msg.ConfirmClearHistory"))) return;
        await Guard(_s.History.ClearAsync(), "Clearing history");
        History.Clear();
        _historyId = null;
    }

    // ---- Bookmarks ----

    async Task LoadCurrentBookmarksAsync(string? path)
    {
        CurrentBookmarks.Clear();
        if (path is null) return;
        var key = await FileKeyAsync(path);
        if (key is null || Player.CurrentPath != path) return;
        foreach (var b in await _s.Bookmarks.GetForFileAsync(key)) CurrentBookmarks.Add(new BookmarkRow(this, b));
    }

    async Task ReloadAllBookmarksAsync()
    {
        var all = await _s.Bookmarks.GetAllAsync();
        AllBookmarks.Clear();
        foreach (var b in all) AllBookmarks.Add(new BookmarkRow(this, b));
    }

    [RelayCommand]
    async Task AddBookmark()
    {
        if (Player.CurrentPath is not { } path) return;
        var position = _engine.Position;
        var key = await FileKeyAsync(path);
        if (key is null) { ShowError(Core.Errors.SamaiaErrorKind.PermissionDenied, path, "fingerprint"); return; }
        await Guard(_s.Bookmarks.AddAsync(key, path, position, $"{NowTitle} — {Format(position)}"), "Adding bookmark");
        await LoadCurrentBookmarksAsync(path);
        await Guard(ReloadAllBookmarksAsync(), "Loading bookmarks");
    }

    [RelayCommand] Task JumpToBookmark(BookmarkRow? b) => b is null ? Task.CompletedTask : Player.PlayFileAtAsync(b.Bookmark.Path, b.Bookmark.Position);

    [RelayCommand]
    async Task DeleteBookmark(BookmarkRow? b)
    {
        if (b is null) return;
        await Guard(_s.Bookmarks.DeleteAsync(b.Bookmark.Id), "Deleting bookmark");
        CurrentBookmarks.Remove(CurrentBookmarks.FirstOrDefault(x => x.Bookmark.Id == b.Bookmark.Id)!);
        AllBookmarks.Remove(AllBookmarks.FirstOrDefault(x => x.Bookmark.Id == b.Bookmark.Id)!);
    }

    internal void SaveBookmarkNote(Bookmark b) => _ = Guard(_s.Bookmarks.RenameAsync(b.Id, b.Note), "Renaming bookmark");

    // ---- Playlists ----

    async Task ReloadPlaylistsAsync()
    {
        var all = await _s.Playlists.GetAllAsync();
        Playlists.Clear();
        foreach (var p in all) Playlists.Add(new PlaylistRow(this, p));
    }

    [RelayCommand]
    async Task SaveQueueAsPlaylist()
    {
        if (Player.Queue.Items.Count == 0) return;
        string name = string.IsNullOrWhiteSpace(NewPlaylistName) ? $"{Loc.Get("Msg.NewPlaylist")} {DateTime.Now:yyyy-MM-dd HH.mm}" : NewPlaylistName.Trim();
        await Guard(_s.Playlists.CreateAsync(name, Player.Queue.Items.ToList()), "Saving playlist");
        NewPlaylistName = "";
        await Guard(ReloadPlaylistsAsync(), "Loading playlists");
    }

    [RelayCommand]
    async Task PlayPlaylist(PlaylistRow? p)
    {
        if (p is null) return;
        var items = await _s.Playlists.GetItemsAsync(p.Playlist.Id);
        if (items.Count > 0) await Player.ReplaceQueueAsync(items, 0);
    }

    [RelayCommand]
    async Task AppendPlaylist(PlaylistRow? p)
    {
        if (p is null) return;
        await Player.OpenAsync(await _s.Playlists.GetItemsAsync(p.Playlist.Id), playNow: false);
    }

    [RelayCommand]
    async Task DeletePlaylist(PlaylistRow? p)
    {
        if (p is null || !Confirm(Loc.Format("Msg.ConfirmDeletePlaylist", p.Playlist.Name))) return;
        await Guard(_s.Playlists.DeleteAsync(p.Playlist.Id), "Deleting playlist");
        Playlists.Remove(p);
    }

    /// <summary>Asks before a deletion that has no undo.</summary>
    static bool Confirm(string message)
    {
        var options = Loc.Language == Core.Models.AppLanguage.Arabic ? System.Windows.MessageBoxOptions.RtlReading : System.Windows.MessageBoxOptions.None;
        var owner = System.Windows.Application.Current?.MainWindow;
        return (owner is null
            ? System.Windows.MessageBox.Show(message, Loc.Get("AppName"), System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Question, System.Windows.MessageBoxResult.No, options)
            : System.Windows.MessageBox.Show(owner, message, Loc.Get("AppName"), System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Question, System.Windows.MessageBoxResult.No, options))
            == System.Windows.MessageBoxResult.Yes;
    }

    internal void SavePlaylistName(Playlist p) => _ = Guard(_s.Playlists.RenameAsync(p.Id, p.Name), "Renaming playlist");
}
