using System.Globalization;
using MFZLib.Enums;
using MFZLib.Rules;
using MFZLibCore.Classes;
using MFZLibCore.Classes.BaseClasses;
using MFZLibCore.Interfaces;

namespace MFZLibCore.Services;

/// <summary>
/// Алгоритм автосборки видеоряда по ТЗ:
///   0) фильтр по дате показа (и известной длительности);
///   1) обязательные ролики (IsMandatory);
///   2) минимум из каждой группы 1, 2, 3 — всегда, даже если это даёт перебор;
///   3) дополнительные ролики групп 1–3 до максимума — только пока ряд не выходит за верхнюю границу;
///   4) пул: группа 4 + невыбранные ролики групп 1–3; сначала непоказанные, затем по длительности и дате;
///   5) подгонка под целевую длительность с допуском.
/// Равные по приоритету кандидаты перемешиваются случайно.
/// </summary>
public class PlaylistBuilderService : IPlaylistBuilderService
{
    private static readonly Dictionary<int, SlotSourceEnum> GroupSources = new()
    {
        [1] = SlotSourceEnum.Group1,
        [2] = SlotSourceEnum.Group2,
        [3] = SlotSourceEnum.Group3
    };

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
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(settings);

        var playlist = new PlayList
        {
            ShowDate = showDate,
            TargetDuration = settings.TargetDuration,
            AllowedDeviation = settings.AllowedDeviation
        };

        var onDate = catalog.Where(v => v.IsActiveOn(showDate)).ToList();
        var active = onDate.Where(v => v.HasKnownDuration).ToList();

        var draft = new Draft();
        var (minPerGroup, maxPerGroup) = GroupLimits(settings);

        AddMandatory(active, draft);
        AddGroupMinimums(active, draft, minPerGroup);

        var extraWarnings = new List<string>();
        if (draft.Total > playlist.UpperBound)
        {
            extraWarnings.Add(
                $"Перебор уже на обязательной части: обязательные ролики и минимум по группам 1–3 занимают " +
                $"{FormatTime(draft.Total)}, а верхняя граница — {FormatTime(playlist.UpperBound)}. " +
                "Уберите лишние ролики вручную.");
        }

        AddGroupExtras(active, draft, maxPerGroup, playlist.TargetDuration, playlist.AllowedDeviation);
        FillFromPool(active, draft, playlist.TargetDuration, playlist.AllowedDeviation);

        var unknown = onDate.Count(v => !v.HasKnownDuration);
        if (unknown > 0)
            extraWarnings.Add($"Пропущено роликов без длительности: {unknown}. Укажите длительность в карточке ролика.");

        playlist.Slots = draft.Slots;
        playlist.Reindex();
        playlist.Warnings = [.. extraWarnings, .. Analyze(playlist, catalog)];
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
        ArgumentNullException.ThrowIfNull(currentPlaylist);
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(settings);

        var result = new PlayList
        {
            Id = currentPlaylist.Id,
            ShowDate = currentPlaylist.ShowDate,
            TargetDuration = currentPlaylist.TargetDuration,
            AllowedDeviation = currentPlaylist.AllowedDeviation,
            SavedAt = currentPlaylist.SavedAt
        };

        var active = catalog
            .Where(v => v.IsActiveOn(currentPlaylist.ShowDate) && v.HasKnownDuration)
            .ToList();

        var draft = new Draft();
        foreach (var s in currentPlaylist.Slots)
            draft.AddExisting(s);

        var (minPerGroup, _) = GroupLimits(settings);
        AddMandatory(active, draft);
        AddGroupMinimums(active, draft, minPerGroup);

        var extraWarnings = new List<string>();
        if (draft.Total > result.UpperBound)
        {
            extraWarnings.Add(
                $"Перебор: выбранные ролики вместе с обязательными и минимумом по группам 1–3 занимают " +
                $"{FormatTime(draft.Total)}, а верхняя граница — {FormatTime(result.UpperBound)}. " +
                "Уберите лишние ролики вручную.");
        }

        FillFromPool(active, draft, result.TargetDuration, result.AllowedDeviation);

        result.Slots = draft.Slots;
        result.Reindex();
        result.Warnings = [.. extraWarnings, .. Analyze(result, catalog)];
        return result;
    }

    // ---------------------------------------------------------------
    // Текущий ряд: истёкшие ролики и место для нового
    // ---------------------------------------------------------------
    public List<PlayListSlot> RemoveExpired(PlayList playlist, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(playlist);

        var expired = playlist.Slots.Where(s => s.Video.EndDate is { } end && end < today).ToList();
        if (expired.Count > 0)
        {
            playlist.Slots.RemoveAll(expired.Contains);
            playlist.Reindex();
        }

        return expired;
    }

    public List<PlayListSlot> SuggestRemovals(PlayList playlist, Video incoming, Settings settings)
    {
        ArgumentNullException.ThrowIfNull(playlist);
        ArgumentNullException.ThrowIfNull(incoming);
        ArgumentNullException.ThrowIfNull(settings);

        var result = new List<PlayListSlot>();
        var upper = playlist.UpperBound;
        var total = playlist.TotalDuration + incoming.Duration;
        if (total <= upper) return result;

        // Кандидаты — не важнее нового ролика (группа не выше его группы) и не «100% в ряд».
        // Наименее приоритетные — первыми: группа 4 → 1; уже показанные; позже заканчиваются; позже начались
        var candidates = playlist.Slots
            .Where(s => !s.Video.IsMandatory && s.Video.Id != incoming.Id)
            .Where(s => s.Video.PriorityGroup >= incoming.PriorityGroup)
            .OrderByDescending(s => s.Video.PriorityGroup)
            .ThenByDescending(s => s.Video.HasBeenShown)
            .ThenByDescending(s => s.Video.EndDate ?? DateOnly.MaxValue)
            .ThenByDescending(s => s.Video.StartDate)
            .ToList();

        var minPerGroup = Math.Max(0, settings.MinPerPriorityGroup);
        var perGroup = playlist.Slots
            .GroupBy(s => s.Video.PriorityGroup)
            .ToDictionary(g => g.Key, g => g.Count());
        perGroup[incoming.PriorityGroup] = perGroup.GetValueOrDefault(incoming.PriorityGroup) + 1;

        // Сначала — не опуская группы 1–3 ниже минимума
        foreach (var slot in candidates)
        {
            if (total <= upper) break;
            var g = slot.Video.PriorityGroup;
            if (g is 1 or 2 or 3 && perGroup.GetValueOrDefault(g) <= minPerGroup) continue;

            result.Add(slot);
            total -= slot.Video.Duration;
            perGroup[g] = perGroup.GetValueOrDefault(g) - 1;
        }

        // Если иначе не помещается — минимум групп нарушается (об этом предупредит проверка ряда).
        // Если не хватает и так — пользователь увидит перебор и сам отметит, что ещё убрать
        foreach (var slot in candidates)
        {
            if (total <= upper) break;
            if (result.Contains(slot)) continue;
            result.Add(slot);
            total -= slot.Video.Duration;
        }

        return result;
    }

    // ---------------------------------------------------------------
    // Автоотметка «показывался»
    // ---------------------------------------------------------------
    public void MarkVideosAsShown(PlayList playlist, IReadOnlyCollection<Video> catalog)
    {
        ArgumentNullException.ThrowIfNull(playlist);
        ArgumentNullException.ThrowIfNull(catalog);

        var byId = new Dictionary<Guid, Video>(catalog.Count);
        foreach (var video in catalog)
            byId.TryAdd(video.Id, video);

        foreach (var slot in playlist.Slots)
        {
            if (byId.TryGetValue(slot.Video.Id, out var v))
                v.HasBeenShown = true;

            slot.Video.HasBeenShown = true; // и копия в ряду, если это не тот же объект
        }
    }

    // ---------------------------------------------------------------
    // Проверка ряда (мгновенный пересчёт после ручных правок)
    // ---------------------------------------------------------------
    public List<string> Analyze(PlayList playlist, IReadOnlyCollection<Video> catalog)
    {
        ArgumentNullException.ThrowIfNull(playlist);
        ArgumentNullException.ThrowIfNull(catalog);

        var warnings = new List<string>();
        var date = playlist.ShowDate;

        // Группы 1–3: хотя бы по одному ролику
        for (int g = 1; g <= 3; g++)
        {
            if (playlist.Slots.Any(s => s.Video.PriorityGroup == g))
                continue;

            var hasCandidates = catalog.Any(v => v.PriorityGroup == g && v.IsActiveOn(date) && v.HasKnownDuration);
            warnings.Add(hasCandidates
                ? $"В ряду нет ролика из группы {g}."
                : $"На {FormatDate(date)} нет ни одного ролика группы {g}, подходящего по дате показа.");
        }

        // Обязательные ролики, подходящие по дате, должны стоять в ряду
        var idsInPlaylist = playlist.Slots.Select(s => s.Video.Id).ToHashSet();
        foreach (var v in catalog.Where(v => v.IsMandatory && v.IsActiveOn(date) && !idsInPlaylist.Contains(v.Id)))
        {
            warnings.Add(v.HasKnownDuration
                ? $"Обязательный ролик «{v.Title}» не включён в ряд."
                : $"Обязательный ролик «{v.Title}» не включён: не указана длительность.");
        }

        // Сами позиции ряда
        var seen = new HashSet<Guid>();
        var reportedDuplicates = new HashSet<Guid>();
        foreach (var slot in playlist.Slots)
        {
            var v = slot.Video;

            if (!seen.Add(v.Id) && reportedDuplicates.Add(v.Id))
                warnings.Add($"Ролик «{v.Title}» стоит в ряду несколько раз.");

            if (!v.IsActiveOn(date))
                warnings.Add($"«{v.Title}» не подходит по дате показа ({FormatPeriod(v)}).");

            if (!v.HasKnownDuration)
                warnings.Add($"У ролика «{v.Title}» не указана длительность.");
        }

        return warnings;
    }

    // ---------------------------------------------------------------
    // Шаги алгоритма
    // ---------------------------------------------------------------
    private static (int Min, int Max) GroupLimits(Settings settings)
    {
        var min = Math.Max(0, settings.MinPerPriorityGroup);
        var max = Math.Max(min, settings.MaxPerPriorityGroup);
        return (min, max);
    }

    private static void AddMandatory(List<Video> active, Draft draft)
    {
        foreach (var v in active.Where(v => v.IsMandatory))
            draft.TryAdd(v, SlotSourceEnum.Mandatory);
    }

    /// <summary>Минимум из каждой группы 1–3 добавляется всегда, даже если получается перебор.</summary>
    private void AddGroupMinimums(List<Video> active, Draft draft, int minPerGroup)
    {
        foreach (var g in GroupSources.Keys)
        {
            var inRow = draft.CountGroup(g); // обязательные ролики этой группы тоже засчитываются
            foreach (var v in OrderByPriority(Candidates(active, draft, g)))
            {
                if (inRow >= minPerGroup) break;
                if (draft.TryAdd(v, GroupSources[g]))
                    inRow++;
            }
        }
    }

    /// <summary>Сверх минимума — до максимума, только если ряд не выходит за верхнюю границу.</summary>
    private void AddGroupExtras(List<Video> active, Draft draft, int maxPerGroup, TimeSpan target, TimeSpan deviation)
    {
        foreach (var g in GroupSources.Keys)
        {
            var inRow = draft.CountGroup(g);
            foreach (var v in OrderByPriority(Candidates(active, draft, g)))
            {
                if (inRow >= maxPerGroup) break;
                if (draft.Total >= target) break;
                if (WouldExceedUpper(draft.Total, target, deviation, v)) continue;
                if (draft.TryAdd(v, GroupSources[g]))
                    inRow++;
            }
        }
    }

    /// <summary>Добор из пула (группа 4 + невыбранные 1–3) до целевой длительности.</summary>
    private void FillFromPool(List<Video> active, Draft draft, TimeSpan target, TimeSpan deviation)
    {
        foreach (var v in BuildFourthGroupPool(active, draft.Ids))
        {
            if (draft.Total >= target) break;
            if (WouldExceedUpper(draft.Total, target, deviation, v)) continue;
            draft.TryAdd(v, SlotSourceEnum.Group4);
        }
    }

    private static List<Video> Candidates(List<Video> active, Draft draft, int group)
        => active.Where(v => v.PriorityGroup == group && !v.IsMandatory && !draft.Ids.Contains(v.Id)).ToList();

    private List<Video> BuildFourthGroupPool(List<Video> active, HashSet<Guid> excludedIds)
    {
        // Корзины длительности по 30 сек дают ротацию среди близких по хронометражу роликов
        const int durationBucketSeconds = 30;

        var pool = active
            .Where(v => !v.IsMandatory && !excludedIds.Contains(v.Id))
            .OrderBy(v => v.HasBeenShown ? 1 : 0)
            .ThenBy(v => DurationBucket(v.Duration, durationBucketSeconds))
            .ThenBy(v => v.EndDate ?? DateOnly.MaxValue)
            .ThenBy(v => v.StartDate)
            .ToList();

        ShuffleEqualRuns(pool, v => (
            v.HasBeenShown,
            DurationBucket(v.Duration, durationBucketSeconds),
            v.EndDate ?? DateOnly.MaxValue));

        return pool;
    }

    private static int DurationBucket(TimeSpan duration, int bucketSeconds)
        => (int)(Math.Max(0, duration.TotalSeconds) / bucketSeconds);

    /// <summary>Чем раньше дата окончания и дата начала, тем выше в очереди. Равные — случайно.</summary>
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

    private static bool WouldExceedUpper(TimeSpan currentTotal, TimeSpan target, TimeSpan deviation, Video v)
        => currentTotal + v.Duration > target + deviation;

    // ---------------------------------------------------------------
    // Форматирование для текстов предупреждений
    // ---------------------------------------------------------------
    private static string FormatTime(TimeSpan t)
        => t.TotalHours >= 1
            ? t.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture)
            : t.ToString(@"m\:ss", CultureInfo.InvariantCulture);

    private static string FormatDate(DateOnly d) => d.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);

    private static string FormatPeriod(Video v)
        => v.EndDate is { } end
            ? $"с {FormatDate(v.StartDate)} по {FormatDate(end)}"
            : $"с {FormatDate(v.StartDate)}, без даты окончания";

    // ---------------------------------------------------------------
    // Черновик ряда во время сборки
    // ---------------------------------------------------------------
    private sealed class Draft
    {
        public List<PlayListSlot> Slots { get; } = [];
        public HashSet<Guid> Ids { get; } = [];
        public TimeSpan Total { get; private set; }

        public bool TryAdd(Video v, SlotSourceEnum source)
        {
            if (!Ids.Add(v.Id)) return false;
            Slots.Add(new PlayListSlot { Video = v, Source = source });
            Total += v.Duration;
            return true;
        }

        /// <summary>Позиция из уже существующего ряда — переносится как есть, в том же порядке.</summary>
        public void AddExisting(PlayListSlot s)
        {
            Ids.Add(s.Video.Id);
            Slots.Add(new PlayListSlot
            {
                Order = s.Order,
                Video = s.Video,
                Source = s.Source,
                IsLockedByUser = s.IsLockedByUser
            });
            Total += s.Video.Duration;
        }

        public int CountGroup(int group) => Slots.Count(s => s.Video.PriorityGroup == group);
    }
}
