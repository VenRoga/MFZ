using System.ComponentModel;
using System.Windows;
using MFZ.Controls;
using MFZ.ViewModels;

namespace MFZ
{
    /// <summary>
    /// Главное окно: боковое меню и разделы (Views/*Page.xaml). Логика — в MainViewModel;
    /// здесь только тёмный заголовок окна и подтверждение закрытия.
    /// </summary>
    public partial class MainWindow : Window
    {
        public MainWindow(MainViewModel viewModel)
        {
            ViewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
            InitializeComponent();
            DataContext = viewModel;
            WindowTheme.UseDarkTitleBar(this);
        }

        public MainViewModel ViewModel { get; }

        private void Window_Closing(object? sender, CancelEventArgs e)
        {
            if (!ViewModel.ConfirmClose())
                e.Cancel = true;
        }
    }
}
