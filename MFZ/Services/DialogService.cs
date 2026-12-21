using System.Windows;
using MFZ.Views;
using Microsoft.Win32;

namespace MFZ.Services;

/// <summary>Сообщения в оформлении программы и системные диалоги выбора файлов и папок.</summary>
public sealed class DialogService : IDialogService
{
    public void ShowInfo(string message) => Show(message, MessageKind.Info);

    public void ShowWarning(string message) => Show(message, MessageKind.Warning);

    public void ShowError(string message) => Show(message, MessageKind.Error);

    public bool Confirm(string message) => Show(message, MessageKind.Question);

    public string[]? PickVideoFiles()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Выберите видео",
            Filter = "Видео MP4 (*.mp4)|*.mp4",
            Multiselect = true,
            CheckFileExists = true
        };

        var owner = WindowOwner.Current;
        var ok = owner is null ? dialog.ShowDialog() : dialog.ShowDialog(owner);
        return ok == true ? dialog.FileNames : null;
    }

    public string? PickFolder(string title)
    {
        var dialog = new OpenFolderDialog
        {
            Title = title,
            Multiselect = false
        };

        var owner = WindowOwner.Current;
        var ok = owner is null ? dialog.ShowDialog() : dialog.ShowDialog(owner);
        return ok == true ? dialog.FolderName : null;
    }

    private static bool Show(string message, MessageKind kind)
    {
        var window = new MessageWindow(message, kind);
        var owner = WindowOwner.Current;
        if (owner is not null && !ReferenceEquals(owner, window))
            window.Owner = owner;
        else
            window.WindowStartupLocation = WindowStartupLocation.CenterScreen;

        return window.ShowDialog() == true;
    }
}

/// <summary>Окно-владелец для диалогов: активное окно программы, иначе главное.</summary>
internal static class WindowOwner
{
    public static Window? Current
    {
        get
        {
            var app = Application.Current;
            if (app is null) return null;
            var window = app.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive) ?? app.MainWindow;
            return window is { IsVisible: true } ? window : null;
        }
    }
}
