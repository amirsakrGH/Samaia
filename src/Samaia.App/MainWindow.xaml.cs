using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Samaia.App.ViewModels;
using Samaia.Core.Lyrics;
using Track = Samaia.Core.Models.Track;

namespace Samaia.App;

public partial class MainWindow : Window
{
    readonly MainViewModel _vm;

    public MainWindow(MainViewModel vm)
    {
        _vm = vm;
        DataContext = vm;
        InitializeComponent();
    }

    void LibraryList_MouseDoubleClick(object sender, MouseButtonEventArgs e) => _vm.PlayTrackCommand.Execute(LibraryList.SelectedItem as Track);

    void LibraryList_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        _vm.PlayTrackCommand.Execute(LibraryList.SelectedItem as Track);
        e.Handled = true;
    }

    void QueueList_MouseDoubleClick(object sender, MouseButtonEventArgs e) => _vm.PlayQueueItemCommand.Execute(QueueList.SelectedItem as QueueRow);

    void QueueList_KeyDown(object sender, KeyEventArgs e)
    {
        if (QueueList.SelectedItem is not QueueRow row) return;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        bool alt = Keyboard.Modifiers.HasFlag(ModifierKeys.Alt);
        if (key == Key.Enter) _vm.PlayQueueItemCommand.Execute(row);
        else if (key == Key.Delete) _vm.RemoveQueueItemCommand.Execute(row);
        else if (alt && key == Key.Up) _vm.MoveQueueItemUpCommand.Execute(row);
        else if (alt && key == Key.Down) _vm.MoveQueueItemDownCommand.Execute(row);
        else return;
        e.Handled = true;
    }

    void HistoryList_MouseDoubleClick(object sender, MouseButtonEventArgs e) =>
        _vm.PlayHistoryCommand.Execute(HistoryList.SelectedItem as Samaia.Core.Persistence.HistoryEntry);

    void LyricsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (LyricsList.SelectedItem is { } item) LyricsList.ScrollIntoView(item);
    }

    void LyricsList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if ((e.OriginalSource as FrameworkElement)?.DataContext is LyricLine line) _vm.Player.Seek(line.Time);
    }

    void SeekSlider_DragStarted(object sender, DragStartedEventArgs e) => _vm.IsUserSeeking = true;
    void SeekSlider_DragCompleted(object sender, DragCompletedEventArgs e) => _vm.CommitSeek();

    void SpeedText_Reset(object sender, MouseButtonEventArgs e) => _vm.Speed = 1.0;

    async void Window_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] paths && paths.Length > 0) await _vm.DropAsync(paths);
    }

    /// <summary>Space toggles playback, Ctrl+F focuses search — except while typing in a text field.</summary>
    void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.FocusedElement is TextBox) return;
        if (e.Key == Key.Space && Keyboard.Modifiers == ModifierKeys.None) { _vm.PlayPauseCommand.Execute(null); e.Handled = true; }
        else if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control) { SearchBox.Focus(); e.Handled = true; }
    }

    /// <summary>Brings the window forward when a second instance hands over files.</summary>
    public void BringToFront()
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Show();
        Activate();
    }
}
