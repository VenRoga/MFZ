using System.Windows;
using MFZ.ViewModels;
using MFZ.Views;

namespace MFZ.Services;

/// <summary>Модальные окна «Освободить место» и «Новый ролик».</summary>
public sealed class WindowService : IWindowService
{
    public bool ShowMakeRoom(MakeRoomViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        return ShowDialog(new MakeRoomWindow(viewModel));
    }

    public bool ShowNewVideo(VideoEditorViewModel editor)
    {
        ArgumentNullException.ThrowIfNull(editor);
        return ShowDialog(new NewVideoWindow(editor));
    }

    private static bool ShowDialog(Window window)
    {
        var owner = WindowOwner.Current;
        if (owner is not null)
            window.Owner = owner;
        else
            window.WindowStartupLocation = WindowStartupLocation.CenterScreen;

        return window.ShowDialog() == true;
    }
}
