using System.Windows;
using MFZ.Controls;
using MFZ.ViewModels;

namespace MFZ.Views;

/// <summary>Окно «Освободить место». Закрывается по команде вьюмодели (true — добавить ролик).</summary>
public partial class MakeRoomWindow : Window
{
    public MakeRoomWindow(MakeRoomViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        InitializeComponent();
        DataContext = viewModel;
        viewModel.CloseRequested += ok => DialogResult = ok;
        WindowTheme.UseDarkTitleBar(this);
    }
}
