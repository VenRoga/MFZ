using MFZ.ViewModels;

namespace MFZ.Services;

/// <summary>Небольшие модальные окна. Каталог, архив и настройки — страницы главного окна.</summary>
public interface IWindowService
{
    /// <summary>
    /// «Освободить место»: новый ролик не помещается в норму, пользователь подтверждает,
    /// какие ролики убрать. true — добавить (убрав отмеченные), false — отмена.
    /// </summary>
    bool ShowMakeRoom(MakeRoomViewModel viewModel);

    /// <summary>Карточка только что загруженного ролика перед добавлением в ряд. true — добавить в ряд.</summary>
    bool ShowNewVideo(VideoEditorViewModel editor);
}
