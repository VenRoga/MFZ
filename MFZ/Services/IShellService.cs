namespace MFZ.Services;

/// <summary>Интеграция с проводником Windows.</summary>
public interface IShellService
{
    /// <summary>Открыть проводник с выделенным файлом (explorer.exe /select). Если файла нет — открыть его папку.</summary>
    void RevealInExplorer(string filePath);

    /// <summary>Открыть папку в проводнике.</summary>
    void OpenFolder(string folderPath);
}
