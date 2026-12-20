using MFZLib.Enums;
using MFZLib.Rules;
using MFZLibCore.Classes;
using MFZLibCore.Classes.BaseClasses;
using MFZLibCore.Interfaces;

namespace MFZLibCore.Services;

public class PlaylistBuilderService : IPlaylistBuilderService
{
    private readonly Random _rng;

    public PlaylistBuilderService(Random? rng = null) => _rng = rng ?? Random.Shared;

    // ---------------------------------------------------------------
    // Автосборка с нуля
    // ---------------------------------------------------------------
    public PlayList BuildPlaylist(
        DateOnly showDate,
        IReadOnlyCollection<Video> catalog,
        Settings settings)
    {
        var playlist = new PlayList
        {
            ShowDate = showDate,
            TargetDuration = settings.TargetDuration,
            AllowedDeviation = settings.AllowedDeviation
        };

        // 1. Фильтр по дате + исключаем ролики с неизвестной длительностью
        var active = catalog
            .Where(v => v.IsActiveOn(showDate))
            .Where(v => !IsDurationUnknown(v))
            .ToList();

        var selected = new HashSet<Guid>();
        var slots = new List<PlayListSlot>();
        var runningTotal = TimeSpan.Zero;

        void Add(Video v, SlotSourceEnum src)
        {
            if (!selected.Add(v.Id)) return;
            slots.Add(new PlayListSlot { Video = v, Source = src });
            runningTotal += v.Duration;
        }

        // 2. Шаг 0 — обязательные
        foreach (var v in active.Where(v => v.IsMandatory))
            Add(v, SlotSourceEnum.Mandatory);

        // 3. Группы 1, 2, 3
        var groupSources = new Dictionary<int, SlotSourceEnum>
        {
            [1] = SlotSourceEnum.Group1,
            [2] = SlotSourceEnum.Group2,
            [3] = SlotSourceEnum.Group3
        };

        var minPerGroup = Math.Max(0, settings.MinPerPriorityGroup);
        var maxPerGroup = Math.Max(minPerGroup, settings.MaxPerPriorityGroup);

        foreach (var g in new[] { 1, 2, 3 })
        {
            var candidates = active
                .Where(v => v.PriorityGroup == g && !v.IsMandatory)
                .ToList();
            var ordered = OrderByPriority(candidates);

            var inRow = slots.Count(s => s.Video.PriorityGroup == g);

            // 3a. минимум — всегда, даже если перебор
            foreach (var v in ordered)
            {
                if (inRow >= minPerGroup) break;
                if (selected.Contains(v.Id)) continue;
                Add(v, groupSources[g]);
                inRow++;
            }

            // 3b. до максимума — только если не выходим за верхнюю границу
            foreach (var v in ordered)
            {
                if (inRow >= maxPerGroup) break;
                if (selected.Contains(v.Id)) continue;
                if (runningTotal >= settings.TargetDuration) break;
                if (WouldExceedUpper(runningTotal, settings.TargetDuration, settings.AllowedDeviation, v))
                    continue;
                Add(v, groupSources[g]);
                inRow++;
            }
        }

        // 4. Пул группы 4 + невыбранный остаток 1–3
        var pool = BuildFourthGroupPool(active, selected);

        // 5. Подгонка под целевую длительность
        foreach (var v in pool)
        {
            if (runningTotal >= settings.TargetDuration) break;
            if (WouldExceedUpper(runningTotal, settings.TargetDuration, settings.AllowedDeviation, v))
                continue;
            Add(v, SlotSourceEnum.Group4);
        }

        playlist.Slots = slots;
        playlist.Reindex();

        AddWarnings(playlist, active);
        return playlist;
    }

    // ---------------------------------------------------------------
    // Добивка существующего ряда (ручные правки сохраняются)
    // ---------------------------------------------------------------
    public PlayList RefillRemaining(
        PlayList currentPlaylist,
        IReadOnlyCollection<Video> catalog,
        Settings settings)
    {
        var active = catalog
            .Where(v => v.IsActiveOn(currentPlaylist.ShowDate))
            .Where(v => !IsDurationUnknown(v))
            .ToList();

        var existingIds = currentPlaylist.Slots.Select(s => s.Video.Id).ToHashSet();
        var slots = currentPlaylist.Slots
            .Select(s => new PlayListSlot
            {
                Order = s.Order,
                Video = s.Video,
                Source = s.Source,
                IsLockedByUser = s.IsLockedByUser
            })
            .ToList();

        var runningTotal = TotalOf(slots);

        // обязательные, которых ещё нет в плейлисте — с правильным Source
        foreach (var v in active.Where(v => v.IsMandatory && !existingIds.Contains(v.Id)))
        {
            slots.Add(new PlayListSlot { Video = v, Source = SlotSourceEnum.Mandatory });
            existingIds.Add(v.Id);
            runningTotal += v.Duration;
        }

        var pool = BuildFourthGroupPool(active, existingIds);

        foreach (var v in pool)
        {
            if (runningTotal >= currentPlaylist.TargetDuration) break;
            if (WouldExceedUpper(runningTotal, currentPlaylist.TargetDuration, currentPlaylist.AllowedDeviation, v))
                continue;
            slots.Add(new PlayListSlot { Video = v, Source = SlotSourceEnum.Group4 });
            runningTotal += v.Duration;
        }

        var result = new PlayList
        {
            Id = currentPlaylist.Id,
            ShowDate = currentPlaylist.ShowDate,
            TargetDuration = currentPlaylist.TargetDuration,
            AllowedDeviation = currentPlaylist.AllowedDeviation,
            Slots = slots
        };
        result.Reindex();
        AddWarnings(result, active);
        return result;
    }

    // ---------------------------------------------------------------
    // Автоотметка «показывался»
    // ---------------------------------------------------------------
    public void MarkVideosAsShown(PlayList playlist, IReadOnlyCollection<Video> catalog)
    {
        var byId = new Dictionary<Guid, Video>(catalog.Count);
        foreach (var video in catalog)
            byId.TryAdd(video.Id, video);

        foreach (var slot in playlist.Slots)
        {
            if (byId.TryGetValue(slot.Video.Id, out var v))
                v.IsShown = true;
        }
    }

    // ---------------------------------------------------------------
    // Вспомогательное
    // ---------------------------------------------------------------
    private static bool IsDurationUnknown(Video v)
        => string.Equals(v.HelperTag, VideoCatalogService.DurationUnknownTag, StringComparison.Ordinal);

    private List<Video> BuildFourthGroupPool(List<Video> active, HashSet<Guid> excludedIds)
    {
        // Бакет длительности по 30 сек даёт живую ротацию среди близких по хронометражу роликов
        const int durationBucketSeconds = 30;

        var pool = active
            .Where(v => !v.IsMandatory && !excludedIds.Contains(v.Id))
            .OrderBy(v => v.IsShown ? 1 : 0)
            .ThenBy(v => DurationBucket(v.Duration, durationBucketSeconds))
            .ThenBy(v => v.EndDate ?? DateOnly.MaxValue)
            .ThenBy(v => v.StartDate)
            .ToList();

        ShuffleEqualRuns(pool, v => (
            v.IsShown,
            DurationBucket(v.Duration, durationBucketSeconds),
            v.EndDate ?? DateOnly.MaxValue));

        return pool;
    }

    private static int DurationBucket(TimeSpan duration, int bucketSeconds)
        => (int)(Math.Max(0, duration.TotalSeconds) / bucketSeconds);

    private List<Video> OrderByPriority(List<Video> items)
    {
        var ordered = items
            .OrderBy(v => v.EndDate ?? DateOnly.MaxValue)
            .ThenBy(v => v.StartDate)
            .ToList();
        ShuffleEqualRuns(ordered, v => (v.EndDate ?? DateOnly.MaxValue, v.StartDate));
        return ordered;
    }

    private void ShuffleEqualRuns<T, TKey>(List<T> list, Func<T, TKey> keySelector)
        where TKey : IEquatable<TKey>
    {
        int i = 0;
        while (i < list.Count)
        {
            int j = i + 1;
            var key = keySelector(list[i]);
            while (j < list.Count && keySelector(list[j]).Equals(key)) j++;
            if (j - i > 1) ShuffleRange(list, i, j - i);
            i = j;
        }
    }

    private void ShuffleRange<T>(List<T> list, int start, int count)
    {
        for (int i = start + count - 1; i > start; i--)
        {
            int k = _rng.Next(start, i + 1);
            (list[i], list[k]) = (list[k], list[i]);
        }
    }

    private static TimeSpan TotalOf(IEnumerable<PlayListSlot> slots)
        => TimeSpan.FromTicks(slots.Sum(s => s.Video.Duration.Ticks));

    private static bool WouldExceedUpper(
        TimeSpan currentTotal, TimeSpan target, TimeSpan deviation, Video v)
        => currentTotal + v.Duration > target + deviation;

    private static void AddWarnings(PlayList playlist, IReadOnlyCollection<Video> active)
    {
        playlist.Warnings.Clear();

        var total = playlist.TotalDuration;
        var upper = playlist.TargetDuration + playlist.AllowedDeviation;
        var lower = playlist.TargetDuration - playlist.AllowedDeviation;

        if (total > upper)
            playlist.Warnings.Add($"Перебор: {total:hh\\:mm\\:ss} > {upper:hh\\:mm\\:ss}");
        else if (total < lower)
            playlist.Warnings.Add($"Недобор: {total:hh\\:mm\\:ss} < {lower:hh\\:mm\\:ss}");

        // Проверка обязательного присутствия групп 1–3, если на дату есть кандидаты
        for (int g = 1; g <= 3; g++)
        {
            var hasCandidates = active.Any(v => v.PriorityGroup == g);
            var hasInPlaylist = playlist.Slots.Any(s => s.Video.PriorityGroup == g);
            if (hasCandidates && !hasInPlaylist)
                playlist.Warnings.Add($"Не добавлен ролик из обязательной группы {g}");
        }
    }
}