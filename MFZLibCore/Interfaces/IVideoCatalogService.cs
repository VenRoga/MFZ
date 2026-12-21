using MFZLibCore.Classes;

namespace MFZLibCore.Interfaces
{
    public interface IVideoCatalogService
    {
        /// <summary>Разобрать выбранные файлы (.mp4) и прочитать их длительность.</summary>
        Task<CatalogImportResult> ImportFilesAsync(IEnumerable<string> filePaths, CancellationToken ct = default);

        /// <summary>Разобрать все файлы папки (с подпапками или без).</summary>
        Task<CatalogImportResult> ImportFolderAsync(string folderPath, bool recursive, CancellationToken ct = default);

        /// <summary>Длительность файла или null, если прочитать не удалось.</summary>
        TimeSpan? ReadDuration(string filePath);

        /// <summary>Поддерживается ли формат файла (сейчас — только .mp4).</summary>
        bool IsSupportedFile(string filePath);
    }
}
