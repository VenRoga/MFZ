using System.Windows.Controls;
using System.Windows.Input;
using MFZ.ViewModels;

namespace MFZ.Views;

/// <summary>Раздел «Выгрузка в папки». Двойной щелчок по ролику каталога добавляет его только в выбранную папку.</summary>
public partial class ExportPage : UserControl
{
    public ExportPage()
    {
        InitializeComponent();
    }

    private void PickItem_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is ListBoxItem { DataContext: VideoRowViewModel row } && DataContext is MainViewModel vm)
        {
            vm.AddVideoToExportTarget(row);
            e.Handled = true;
        }
    }
}
