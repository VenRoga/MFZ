using System.IO;
using System.Text;

namespace MFZ.Services;

/// <summary>
/// Журнал ошибок в %LocalAppData%\MFZ\logs\mfz-ГГГГММДД.log — нужен только для разбора сбоев.
/// Действия пользователя не записываются (Info ничего не пишет). Файлы старше 90 дней удаляются.
/// </summary>
public sealed class FileLogService : ILogService
{
    private const int KeepDays = 90;
    private readonly object _sync = new();

    public FileLogService()
    {
        LogDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MFZ", "logs");

        try
        {
            Directory.CreateDirectory(LogDirectory);
            RemoveOldFiles();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Без журнала программа работает дальше
        }
    }

    public string LogDirectory { get; }

    public void Info(string message)
    {
        // Действия пользователя не журналируются — программа только формирует видеоряд
    }

    public void Warning(string message) => Write("WARN ", message, null);

    public void Error(string message, Exception? exception = null) => Write("ERROR", message, exception);

    private void Write(string level, string message, Exception? exception)
    {
        var now = DateTime.Now;
        var line = new StringBuilder()
            .Append(now.ToString("yyyy-MM-dd HH:mm:ss")).Append(' ')
            .Append('[').Append(level).Append("] ")
            .Append(message.Replace(Environment.NewLine, " | ").Replace("\n", " | "));

        if (exception is not null)
            line.AppendLine().Append(exception);

        line.AppendLine();

        lock (_sync)
        {
            try
            {
                File.AppendAllText(Path.Combine(LogDirectory, $"mfz-{now:yyyyMMdd}.log"), line.ToString(), Encoding.UTF8);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Журнал недоступен — не прерываем работу пользователя
            }
        }
    }

    private void RemoveOldFiles()
    {
        var border = DateTime.Now.AddDays(-KeepDays);
        foreach (var file in Directory.EnumerateFiles(LogDirectory, "mfz-*.log"))
        {
            if (File.GetLastWriteTime(file) < border)
                File.Delete(file);
        }
    }
}
