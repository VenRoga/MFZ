using System.Windows.Controls;
using System.Windows.Input;
using MFZ.ViewModels;

namespace MFZ.Views;

/// <summary>Раздел «Архив». Двойной щелчок по версии делает её текущим видеорядом.</summary>
public partial class ArchivePage : UserControl
{
    public ArchivePage()
    {
        InitializeComponent();
    }

    private void Item_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is ArchiveViewModel vm && vm.RestoreCommand.CanExecute(null))
        {
            vm.RestoreCommand.Execute(null);
            e.Handled = true;
        }
    }
}
