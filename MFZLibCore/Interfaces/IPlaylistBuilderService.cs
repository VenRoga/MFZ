using MFZLibCore.Classes.BaseClasses;
using MFZLibCore.Classes;
using MFZLib.Rules;

namespace MFZLibCore.Interfaces
{
    public interface IPlaylistBuilderService
    {
        PlayList BuildPlaylist( // построение плейлиста на основе каталога видео и настроек
            DateOnly showDate,
            IReadOnlyCollection<Video> catalog,
            Settings settings);

        PlayList RefillRemaining( // заполнение оставшихся слотов плейлиста на основе каталога видео и настроек
            PlayList currentPlaylist,
            IReadOnlyCollection<Video> catalog,
            Settings settings);
        void MarkVideosAsShown(PlayList playlist, IReadOnlyCollection<Video> catalog);
    }
}
