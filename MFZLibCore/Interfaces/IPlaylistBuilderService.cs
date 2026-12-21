using MFZLibCore.Classes;
using MFZLibCore.Classes.BaseClasses;
using MFZLib.Rules;

namespace MFZLibCore.Interfaces
{
    public interface IPlaylistBuilderService
    {
        /// <summary>Автосборка ряда на дату с нуля.</summary>
        PlayList BuildPlaylist(
            DateOnly showDate,
            IReadOnlyCollection<Video> catalog,
            Settings settings);

        /// <summary>
        /// «Добить остаток»: ручные правки сохраняются, добавляются недостающие обязательные ролики,
        /// минимум из групп 1–3 и ролики из пула до целевой длительности.
        /// </summary>
        PlayList RefillRemaining(
            PlayList currentPlaylist,
            IReadOnlyCollection<Video> catalog,
            Settings settings);

        /// <summary>Убрать из ряда ролики, у которых дата окончания показа раньше today. Возвращает убранные позиции.</summary>
        List<PlayListSlot> RemoveExpired(PlayList playlist, DateOnly today);

        /// <summary>
        /// Какие позиции убрать, чтобы новый ролик поместился в норму (цель + допуск):
        /// наименее приоритетные первыми и только не важнее нового ролика, «100% в ряд» не трогаются,
        /// по возможности сохраняется минимум роликов групп 1–3. Пустой список — места хватает
        /// (или убирать некого — тогда решает пользователь).
        /// </summary>
        List<PlayListSlot> SuggestRemovals(PlayList playlist, Video incoming, Settings settings);

        /// <summary>Проставить HasBeenShown = true роликам каталога, которые стоят в ряду.</summary>
        void MarkVideosAsShown(PlayList playlist, IReadOnlyCollection<Video> catalog);

        /// <summary>
        /// Проверка ряда по правилам ТЗ (группы 1–3, обязательные, даты, длительность роликов).
        /// Используется для мгновенного пересчёта после ручных правок. Состояние хронометража
        /// (в норме / недобор / перебор) сюда не входит — см. PlayList.Status.
        /// </summary>
        List<string> Analyze(PlayList playlist, IReadOnlyCollection<Video> catalog);
    }
}
