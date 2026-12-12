using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Samaia.App.ViewModels;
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

    void QueueList_MouseDoubleClick(object sender, MouseButtonEventArgs e) => _vm.PlayQueueItemCommand.Execute(QueueList.SelectedIndex);

    void SeekSlider_DragStarted(object sender, DragStartedEventArgs e) => _vm.IsUserSeeking = true;
    void SeekSlider_DragCompleted(object sender, DragCompletedEventArgs e) => _vm.CommitSeek();

    /// <summary>Brings the window forward when a second instance hands over files.</summary>
    public void BringToFront()
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Show();
        Activate();
    }
}
