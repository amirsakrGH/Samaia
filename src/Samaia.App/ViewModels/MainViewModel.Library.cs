using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Samaia.App.Localization;
using Samaia.Core.Library;
using Samaia.Core.Models;
using Samaia.Core.Persistence;
using Serilog;

namespace Samaia.App.ViewModels;

public enum BrowseMode { All, Artists, Albums, Folders }

public sealed record QueueRow(int Index, string Title, bool IsCurrent);

public sealed partial class MainViewModel
{
    IReadOnlyList<Track> _searchResult = [];
    CancellationTokenSource? _scanCts, _searchCts;

    /// <summary>Visible library rows (search result, filtered by the browse selection).</summary>
    public ObservableCollection<Track> Tracks { get; } = [];
    public ObservableCollection<string> BrowseKeys { get; } = [];
    public ObservableCollection<QueueRow> QueueItems { get; } = [];
    /// <summary>ComboBox index ↔ mode (the items are localized in XAML).</summary>
    public int BrowseModeIndex
    {
        get => (int)BrowseMode;
        set => BrowseMode = (BrowseMode)Math.Clamp(value, 0, 3);
    }

    [ObservableProperty] string _searchQuery = "";
    [ObservableProperty] BrowseMode _browseMode;
    [ObservableProperty] string? _selectedBrowseKey;
    [ObservableProperty] int _queueIndex = -1;
    [ObservableProperty] bool _isScanning;
    [ObservableProperty] string _scanStatus = "";
    /// <summary>The search hit its row limit, so more matches exist than are shown.</summary>
    [ObservableProperty] bool _searchTruncated;

    const int SearchLimit = 500;

    void SetSearchResult(IReadOnlyList<Track> result)
    {
        _searchResult = result;
        SearchTruncated = SearchText.ToFtsQuery(SearchQuery) is not null && result.Count >= SearchLimit; // an empty query lists everything
        RefreshBrowseKeys();
        ApplyBrowseFilter();
    }

    async Task LoadLibraryAsync()
    {
        SetSearchResult(await _s.Library.SearchAsync(SearchQuery, SearchLimit));
    }

    partial void OnSearchQueryChanged(string value) => _ = SearchDebouncedAsync();

    async Task SearchDebouncedAsync()
    {
        _searchCts?.Cancel();
        var cts = _searchCts = new CancellationTokenSource();
        try
        {
            await Task.Delay(150, cts.Token); // typing burst → one query
            var result = await _s.Library.SearchAsync(SearchQuery, SearchLimit, cts.Token);
            if (cts.IsCancellationRequested) return;
            SetSearchResult(result);
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { Log.Warning(e, "Search failed"); }
    }

    partial void OnBrowseModeChanged(BrowseMode value)
    {
        OnPropertyChanged(nameof(BrowseModeIndex));
        SelectedBrowseKey = null;
        RefreshBrowseKeys();
        ApplyBrowseFilter();
    }

    partial void OnSelectedBrowseKeyChanged(string? value) => ApplyBrowseFilter();

    string? KeyOf(Track t) => BrowseMode switch
    {
        BrowseMode.Artists => t.AlbumArtist ?? t.Artist,
        BrowseMode.Albums => t.Album,
        BrowseMode.Folders => Path.GetDirectoryName(t.Path),
        _ => null,
    };

    void RefreshBrowseKeys()
    {
        var keep = SelectedBrowseKey;
        BrowseKeys.Clear();
        if (BrowseMode == BrowseMode.All) return;
        foreach (var k in _searchResult.Select(KeyOf).Where(k => !string.IsNullOrWhiteSpace(k)).Distinct(StringComparer.CurrentCultureIgnoreCase)
                     .Order(StringComparer.CurrentCultureIgnoreCase))
            BrowseKeys.Add(k!);
        if (keep is not null && BrowseKeys.Contains(keep)) SelectedBrowseKey = keep;
    }

    void ApplyBrowseFilter()
    {
        IEnumerable<Track> rows = _searchResult;
        if (BrowseMode != BrowseMode.All && SelectedBrowseKey is { } key)
            rows = rows.Where(t => string.Equals(KeyOf(t), key, StringComparison.CurrentCultureIgnoreCase));
        Tracks.Clear();
        foreach (var t in rows) Tracks.Add(t);
    }

    void RefreshQueue()
    {
        QueueItems.Clear();
        int current = Player.Queue.CurrentIndex;
        for (int i = 0; i < Player.Queue.Items.Count; i++)
            QueueItems.Add(new QueueRow(i, TitleFor(Player.Queue.Items[i]), i == current));
        QueueIndex = -1; // force a change notification even when the index is unchanged
        QueueIndex = current;
    }

    string TitleFor(string path) =>
        _searchResult.FirstOrDefault(t => string.Equals(t.Path, path, StringComparison.OrdinalIgnoreCase))?.Title ?? Path.GetFileNameWithoutExtension(path);

    /// <summary>Plays a library track with the visible list as the queue.</summary>
    [RelayCommand]
    Task PlayTrack(Track? track)
    {
        if (track is null) return Task.CompletedTask;
        var paths = Tracks.Where(t => t.IsAvailable).Select(t => t.Path).ToList();
        int index = paths.FindIndex(p => p == track.Path);
        return index < 0 ? Task.CompletedTask : Player.ReplaceQueueAsync(paths, index);
    }

    [RelayCommand] Task AddToQueue(Track? track) => track is null ? Task.CompletedTask : Player.OpenAsync([track.Path], playNow: false);

    [RelayCommand]
    static void Reveal(Track? track)
    {
        if (track is null || !File.Exists(track.Path)) return;
        // Path passed as an argument list item: no shell parsing of user-controlled text.
        Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { "/select,", track.Path }, UseShellExecute = false });
    }

    [RelayCommand]
    async Task RemoveFromLibrary(Track? track)
    {
        if (track is null) return;
        await Guard(_s.Library.RemoveTrackAsync(track.Id), "Remove from library");
        await LoadLibraryAsync();
    }

    [RelayCommand] Task PlayQueueItem(QueueRow? row) => row is null ? Task.CompletedTask : Player.PlayAtAsync(row.Index);
    [RelayCommand] void RemoveQueueItem(QueueRow? row) { if (row is not null && row.Index < Player.Queue.Items.Count) Player.Queue.RemoveAt(row.Index); }
    [RelayCommand] void MoveQueueItemUp(QueueRow? row) { if (row is { Index: > 0 }) Player.Queue.Move(row.Index, row.Index - 1); }
    [RelayCommand] void MoveQueueItemDown(QueueRow? row) { if (row is not null && row.Index < Player.Queue.Items.Count - 1) Player.Queue.Move(row.Index, row.Index + 1); }
    [RelayCommand] void ClearQueue() => Player.Queue.Clear();

    [RelayCommand]
    async Task OpenFiles()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Multiselect = true,
            Title = Loc.Get("Open"),
            Filter = Loc.Get("Msg.AudioFilter") + "|" + string.Join(';', AudioFormats.Extensions.Select(e => "*" + e)) + "|" + Loc.Get("Msg.AllFiles") + "|*.*",
        };
        if (dialog.ShowDialog() == true) await Player.OpenAsync(dialog.FileNames, playNow: true);
    }

    [RelayCommand]
    async Task AddFolder()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = Loc.Get("AddFolder") };
        if (dialog.ShowDialog() == true) await AddFoldersAsync([dialog.FolderName]);
    }

    async Task AddFoldersAsync(IReadOnlyList<string> paths)
    {
        try
        {
            var folders = new List<LibraryFolder>();
            foreach (var p in paths) folders.Add(await _s.Library.AddFolderAsync(p));
            await ScanAsync(folders);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Log.Error(e, "Adding folder failed");
            ShowError(Core.Errors.SamaiaErrorKind.DatabaseError, paths[0], e.Message);
        }
    }

    /// <summary>Drag and drop: audio files are played, folders are added to the library.</summary>
    public async Task DropAsync(IReadOnlyList<string> paths)
    {
        var files = paths.Where(p => File.Exists(p) && AudioFormats.IsSupported(p)).ToList();
        var dirs = paths.Where(Directory.Exists).ToList();
        if (files.Count > 0) await Player.OpenAsync(files, playNow: true);
        if (dirs.Count > 0) await AddFoldersAsync(dirs);
    }

    [RelayCommand]
    async Task Rescan()
    {
        try { await ScanAsync(await _s.Library.GetFoldersAsync()); }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Log.Error(e, "Rescan failed");
            ShowError(Core.Errors.SamaiaErrorKind.DatabaseError, null, e.Message);
        }
    }

    [RelayCommand] void CancelScan() => _scanCts?.Cancel();

    async Task ScanAsync(IReadOnlyList<LibraryFolder> folders)
    {
        if (IsScanning) return;
        IsScanning = true;
        _scanCts = new CancellationTokenSource();
        var progress = new Progress<ScanProgress>(p => ScanStatus = Loc.Format("Msg.ScanProgress", p.FilesSeen, p.FilesRead));
        int added = 0, updated = 0, missing = 0, unreadable = 0;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            foreach (var f in folders)
            {
                var r = await _s.Scanner.ScanAsync(f, fullRescan: false, progress, _scanCts.Token);
                added += r.Added; updated += r.Updated; missing += r.MarkedUnavailable; unreadable += r.Unreadable;
            }
            ScanStatus = Loc.Format("Msg.ScanDone", added, updated, missing, unreadable);
            Log.Information("Scan of {Folders} folder(s) finished in {Ms} ms: {Added} added, {Updated} updated, {Missing} unavailable, {Unreadable} unreadable",
                folders.Count, watch.ElapsedMilliseconds, added, updated, missing, unreadable);
        }
        catch (OperationCanceledException) { ScanStatus = Loc.Get("Msg.ScanCancelled"); }
        finally
        {
            IsScanning = false;
            _scanCts.Dispose();
            _scanCts = null;
        }
        await LoadLibraryAsync();
    }
}
