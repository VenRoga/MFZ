using System.Windows;
using MFZ.Controls;
using MFZ.ViewModels;

namespace MFZ.Views;

/// <summary>Окно «Новый ролик»: карточка проверяется и сохраняется, затем окно закрывается с результатом true.</summary>
public partial class NewVideoWindow : Window
{
    private readonly VideoEditorViewModel _editor;

    public NewVideoWindow(VideoEditorViewModel editor)
    {
        _editor = editor ?? throw new ArgumentNullException(nameof(editor));
        InitializeComponent();
        DataContext = editor;
        WindowTheme.UseDarkTitleBar(this);
    }

    private async void Add_Click(object sender, RoutedEventArgs e)
    {
        AddButton.IsEnabled = false;
        try
        {
            // Ошибки заполнения показываются в карточке, окно остаётся открытым
            if (await _editor.SaveIfValidAsync())
                DialogResult = true;
            else
                FormScroll.ScrollToEnd(); // текст ошибок — внизу карточки
        }
        finally
        {
            AddButton.IsEnabled = true;
        }
    }
}
