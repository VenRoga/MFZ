using MFZLibCore.Classes.BaseClasses;

namespace MFZLibCore.Interfaces
{
    public interface IVideoCatalogService
    {
        Task<List<Video>> ImportFilesAsync(IEnumerable<string> filePaths, CancellationToken ct = default); // импорт видеофайлов в каталог
        TimeSpan? ReadDuration(string filePath); // чтение длительности видеофайла (если не удалось прочитать длительность, то возвращается null)
    }
}
