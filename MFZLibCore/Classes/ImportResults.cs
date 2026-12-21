using MFZLibCore.Classes.BaseClasses;

namespace MFZLibCore.Classes
{
    /// <summary>
    /// Результат разбора файлов сервисом каталога (без учёта того, что уже есть в каталоге).
    /// </summary>
    public sealed class CatalogImportResult
    {
        public List<Video> Videos { get; } = []; // распознанные ролики .mp4
        public List<string> Unsupported { get; } = []; // файлы не .mp4 — пропущены
        public List<string> Missing { get; } = []; // файлы, которых нет на диске
    }

    /// <summary>
    /// Итог добавления видео в каталог — для сообщения пользователю.
    /// </summary>
    public sealed class ImportReport
    {
        public List<Video> Added { get; } = []; // добавлены в каталог
        public List<string> AlreadyInCatalog { get; } = []; // уже были в каталоге (по пути к файлу)
        public List<string> Unsupported { get; } = []; // пропущены: формат не .mp4
        public List<string> Missing { get; } = []; // пропущены: файл не найден

        /// <summary>Добавленные ролики, у которых не удалось прочитать длительность.</summary>
        public IEnumerable<Video> DurationUnknown => Added.Where(v => !v.HasKnownDuration);
    }

    /// <summary>
    /// Сохранённый ряд из архива и файл, в котором он лежит.
    /// </summary>
    public sealed record PlaylistArchiveEntry(BaseClasses.PlayList Playlist, string FilePath);

    /// <summary>
    /// Содержимое папки playlists.
    /// </summary>
    public sealed class PlaylistArchive
    {
        public List<PlaylistArchiveEntry> Entries { get; } = []; // от новых дат к старым
        public List<string> BrokenFiles { get; } = []; // файлы, которые не удалось прочитать
    }
}
