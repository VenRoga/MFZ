using System.Windows;
using System.Windows.Media;
using MFZ.Controls;

namespace MFZ.Views;

/// <summary>Вид сообщения: значок, цвет и заголовок окна.</summary>
public enum MessageKind
{
    Info,
    Warning,
    Error,
    Question
}

/// <summary>
/// Окно сообщения в тёмной теме программы вместо системного MessageBox.
/// Для вопроса по умолчанию (Enter, Esc) выбран безопасный ответ «Нет».
/// </summary>
public partial class MessageWindow : Window
{
    public MessageWindow(string message, MessageKind kind)
    {
        InitializeComponent();
        WindowTheme.UseDarkTitleBar(this);

        MessageText.Text = message;

        var (glyph, header, foreground, background) = kind switch
        {
            MessageKind.Warning => ("\uE7BA", "Обратите внимание", "WarningBrush", "WarningBgBrush"),
            MessageKind.Error => ("\uE783", "Ошибка", "DangerBrush", "DangerBgBrush"),
            MessageKind.Question => ("\uE897", "Подтвердите действие", "TextBrush", "ControlBrush"),
            _ => ("\uE946", "Сообщение", "TextBrush", "ControlBrush")
        };

        IconGlyph.Text = glyph;
        IconGlyph.Foreground = (Brush)FindResource(foreground);
        IconTile.Background = (Brush)FindResource(background);
        HeaderText.Text = header;

        if (kind == MessageKind.Question)
        {
            PrimaryButton.Content = "Да";
            SecondaryButton.Content = "Нет";
            SecondaryButton.IsDefault = true;
            Loaded += (_, _) => SecondaryButton.Focus();
        }
        else
        {
            PrimaryButton.Content = "Понятно";
            PrimaryButton.IsDefault = true;
            PrimaryButton.IsCancel = true;
            SecondaryButton.Visibility = Visibility.Collapsed;
            Loaded += (_, _) => PrimaryButton.Focus();
        }
    }

    private void Primary_Click(object sender, RoutedEventArgs e)
    {
        // В сообщении кнопка одна и закрывает окно сама (IsCancel); в вопросе она означает «Да»
        if (!PrimaryButton.IsCancel)
            DialogResult = true;
    }
}
