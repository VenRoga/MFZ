using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using MFZ.ViewModels;

namespace MFZ.Views;

/// <summary>
/// Раздел «Видеоряд». Логика — в MainViewModel; здесь только мышь:
/// двойной щелчок и перетаскивание ролика из панели «Добавить из каталога» в ряд.
/// </summary>
public partial class PlaylistPage : UserControl
{
    private Point _dragStart;

    public PlaylistPage()
    {
        InitializeComponent();
    }

    private MainViewModel? ViewModel => DataContext as MainViewModel;

    private void PickItem_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is ListBoxItem { DataContext: VideoRowViewModel row } && ViewModel is { } vm)
        {
            vm.AddVideoToPlaylist(row);
            e.Handled = true;
        }
    }

    private void PickList_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        => _dragStart = e.GetPosition(null);

    private void PickList_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || sender is not ListBox list)
            return;

        var position = e.GetPosition(null);
        if (Math.Abs(position.X - _dragStart.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(position.Y - _dragStart.Y) < SystemParameters.MinimumVerticalDragDistance)
            return;

        if (e.OriginalSource is not DependencyObject source
            || ItemsControl.ContainerFromElement(list, source) is not ListBoxItem { DataContext: VideoRowViewModel row } item)
            return;

        DragDrop.DoDragDrop(item, new DataObject(typeof(VideoRowViewModel), row), DragDropEffects.Copy);
    }

    private void Playlist_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(typeof(VideoRowViewModel)) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void Playlist_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(typeof(VideoRowViewModel)) is not VideoRowViewModel row || ViewModel is not { } vm)
            return;

        // Брошен на строку ряда — вставить на её место, иначе в конец
        int? index = null;
        if (sender is ListBox list
            && e.OriginalSource is DependencyObject source
            && ItemsControl.ContainerFromElement(list, source) is ListBoxItem target)
        {
            index = list.ItemContainerGenerator.IndexFromContainer(target);
        }

        vm.AddVideoToPlaylist(row, index);
        e.Handled = true;
    }
}
