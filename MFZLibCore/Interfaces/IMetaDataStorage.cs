using MFZLibCore.Classes.BaseClasses;
using MFZLib.Rules;

namespace MFZLibCore.Interfaces
{
    internal interface IMetaDataStorage
    {
        Task<List<Video>> LoadCatalogAsync(string directoryPath, CancellationToken ct = default); // загрузка каталога видео из указанной директории
        Task SaveCatalogAsync(string directoryPath, IEnumerable<Video> items, CancellationToken ct = default); // сохранение каталога видео в указанную директорию

        Task<Settings> LoadSettingsAsync(CancellationToken ct = default); // загрузка настроек из файла настроек
        Task SaveSettingsAsync(Settings settings, CancellationToken ct = default); // сохранение настроек в файл настроек

        Task SavePlaylistAsync(string directoryPath, PlayList playlist, CancellationToken ct = default); // сохранение плейлиста в указанную директорию
        Task<List<PlayList>> LoadPlaylistsAsync( // загрузка всех плейлистов из указанной директории
            string directoryPath,
            DateOnly? showDate = null,
            CancellationToken ct = default);
    }
}
