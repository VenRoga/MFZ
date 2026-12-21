namespace MFZ.Services;

/// <summary>Журнал действий и ошибок (текстовые файлы по дням).</summary>
public interface ILogService
{
    /// <summary>Папка с файлами журнала — показывается пользователю в сообщениях об ошибках.</summary>
    string LogDirectory { get; }

    void Info(string message);
    void Warning(string message);
    void Error(string message, Exception? exception = null);
}
