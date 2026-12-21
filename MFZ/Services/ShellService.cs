using System.Diagnostics;
using System.IO;

namespace MFZ.Services;

/// <summary>Работа с проводником Windows (explorer.exe).</summary>
public sealed class ShellService : IShellService
{
    public void RevealInExplorer(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        var fullPath = Path.GetFullPath(filePath);
        if (File.Exists(fullPath))
        {
            Start("explorer.exe", $"/select,\"{fullPath}\"");
            return;
        }

        var folder = Path.GetDirectoryName(fullPath);
        if (folder is not null && Directory.Exists(folder))
        {
            OpenFolder(folder);
            return;
        }

        throw new FileNotFoundException("Не найден ни файл, ни папка, в которой он лежал.", fullPath);
    }

    public void OpenFolder(string folderPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folderPath);
        Start("explorer.exe", $"\"{Path.GetFullPath(folderPath)}\"");
    }

    private static void Start(string fileName, string arguments)
    {
        using var _ = Process.Start(new ProcessStartInfo
        {
            FileName = fileName,
            Arguments = arguments,
            UseShellExecute = true
        });
    }
}
