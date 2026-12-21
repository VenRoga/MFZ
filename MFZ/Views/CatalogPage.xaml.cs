using System.Windows;
using System.Windows.Controls;
using MFZ.ViewModels;

namespace MFZ.Views;

/// <summary>Раздел «Каталог». Здесь только приём файлов и папок, перетащенных из проводника.</summary>
public partial class CatalogPage : UserControl
{
    public CatalogPage()
    {
        InitializeComponent();
    }

    private void Files_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private async void Files_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] paths || paths.Length == 0)
            return;

        e.Handled = true;
        if (DataContext is MainViewModel vm)
            await vm.ImportDroppedAsync(paths);
    }
}
