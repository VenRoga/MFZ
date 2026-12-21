namespace MFZ.Services;

/// <summary>
/// Сообщения и системные диалоги. Вьюмодели работают через этот интерфейс
/// и не зависят от WPF напрямую.
/// </summary>
public interface IDialogService
{
    void ShowInfo(string message);
    void ShowWarning(string message);
    void ShowError(string message);

    /// <summary>Вопрос «Да / Нет». По умолчанию выбрано «Нет».</summary>
    bool Confirm(string message);

    /// <summary>Выбор видеофайлов (.mp4). null — пользователь отменил выбор.</summary>
    string[]? PickVideoFiles();

    /// <summary>Выбор папки. null — пользователь отменил выбор.</summary>
    string? PickFolder(string title);
}
