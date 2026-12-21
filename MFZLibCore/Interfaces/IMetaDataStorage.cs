using MFZLibCore.Classes;
using MFZLibCore.Classes.BaseClasses;
using MFZLib.Rules;

namespace MFZLibCore.Interfaces
{
    /// <summary>
    /// Хранение данных в JSON-файлах без БД.
    /// Ошибки чтения/записи выбрасываются как <see cref="Exceptions.StorageException"/> с понятным текстом.
    /// </summary>
    public interface IMetaDataStorage
    {
        Task<List<Video>> LoadCatalogAsync(string directoryPath, CancellationToken ct = default); // catalog.json из папки каталога
        Task SaveCatalogAsync(string directoryPath, IEnumerable<Video> items, CancellationToken ct = default);

        /// <summary>Восстановить catalog.json из резервной копии catalog.json.bak. false — копии нет.</summary>
        bool RestoreCatalogBackup(string directoryPath);

        Task<Settings> LoadSettingsAsync(CancellationToken ct = default); // settings.json из %AppData%\MFZ
        Task SaveSettingsAsync(Settings settings, CancellationToken ct = default);

        /// <summary>Текущий видеоряд (current.json в папке каталога) или null, если его ещё нет.</summary>
        Task<PlayList?> LoadCurrentPlaylistAsync(string directoryPath, CancellationToken ct = default);

        /// <summary>
        /// Сохранить текущий видеоряд (current.json) и положить его копию в архив (playlists).
        /// Возвращает путь к копии в архиве.
        /// </summary>
        Task<string> SaveCurrentPlaylistAsync(string directoryPath, PlayList playlist, CancellationToken ct = default);

        /// <summary>Сохранить ряд. Возвращает путь к файлу.</summary>
        Task<string> SavePlaylistAsync(string directoryPath, PlayList playlist, CancellationToken ct = default);

        /// <summary>Папки выгрузки (exports.json в папке каталога). Файла нет — пустой список.</summary>
        Task<ExportConfig> LoadExportConfigAsync(string directoryPath, CancellationToken ct = default);

        Task SaveExportConfigAsync(string directoryPath, ExportConfig config, CancellationToken ct = default);

        /// <summary>Загрузить архив рядов (все или на одну дату). Повреждённые файлы перечисляются в BrokenFiles.</summary>
        Task<PlaylistArchive> LoadPlaylistsAsync(
            string directoryPath,
            DateOnly? showDate = null,
            CancellationToken ct = default);
    }
}
