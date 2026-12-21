using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MFZ.Helpers;
using MFZLib.Enums;
using MFZLibCore.Classes;
using MFZLibCore.Classes.BaseClasses;

namespace MFZ.ViewModels;

/// <summary>Ролик в составе папки выгрузки.</summary>
public sealed partial class ExportItemViewModel : ObservableObject
{
    private readonly Action<ExportItemViewModel> _toggled;
    private readonly Action<ExportItemViewModel> _removed;

    public ExportItemViewModel(Video video, bool isExtra, bool isIncluded,
        Action<ExportItemViewModel> toggled, Action<ExportItemViewModel> removed)
    {
        Video = video ?? throw new ArgumentNullException(nameof(video));
        IsExtra = isExtra;
        _isIncluded = isIncluded;
        _toggled = toggled;
        _removed = removed;
    }

    public Video Video { get; }

    /// <summary>Ролик только для этой папки (его нет в видеоряде).</summary>
    public bool IsExtra { get; }

    public bool IsFromPlaylist => !IsExtra;
    public string Title => Video.Title;
    public int Group => Video.PriorityGroup;
    public string DurationText => Video.HasKnownDuration ? TimeFormat.Duration(Video.Duration) : "—";

    public string NoteText => IsExtra ? "только в этой папке" : IsIncluded ? string.Empty : "в эту папку не идёт";

    /// <summary>Выгружать в эту папку (галочка у роликов видеоряда).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NoteText))]
    private bool _isIncluded;

    /// <summary>Номер файла в папке: «01», «02»… или «—», если ролик не выгружается.</summary>
    [ObservableProperty]
    private string _numberText = string.Empty;

    partial void OnIsIncludedChanged(bool value) => _toggled(this);

    [RelayCommand]
    private void Remove() => _removed(this);
}

/// <summary>
/// Папка выгрузки: название, путь и состав ряда для неё — ролики видеоряда (галочкой можно
/// не выгружать отдельные) и ролики только для этой папки.
/// </summary>
public sealed partial class ExportTargetViewModel : ObservableObject
{
    private readonly Action _changed;
    private TimeSpan _target = TimeSpan.FromMinutes(15);
    private TimeSpan _tolerance = TimeSpan.FromMinutes(2);

    public ExportTargetViewModel(ExportTarget model, Action changed)
    {
        Model = model ?? throw new ArgumentNullException(nameof(model));
        _changed = changed ?? throw new ArgumentNullException(nameof(changed));
        _name = model.Name;
        _isEnabled = model.IsEnabled;
        _lastResultText = model.LastExportAt is { } at
            ? $"Последняя выгрузка: {at:dd.MM.yyyy HH:mm}"
            : "Ещё не выгружалась";
    }

    public ExportTarget Model { get; }

    /// <summary>Ролики видеоряда (по порядку), затем ролики только для этой папки.</summary>
    public ObservableCollection<ExportItemViewModel> Items { get; } = [];

    public string FolderPath => Model.FolderPath;

    [ObservableProperty]
    private string _name;

    /// <summary>Галочка «выгружать в эту папку».</summary>
    [ObservableProperty]
    private bool _isEnabled;

    [ObservableProperty]
    private string _summaryText = string.Empty;

    [ObservableProperty]
    private DurationStatusEnum _status;

    [ObservableProperty]
    private string _statusText = string.Empty;

    /// <summary>«Как в видеоряде» или «не идут: 1 · только здесь: 2».</summary>
    [ObservableProperty]
    private string _changesText = "Как в видеоряде";

    [ObservableProperty]
    private bool _isModified;

    [ObservableProperty]
    private string _lastResultText;

    [ObservableProperty]
    private bool _lastResultHasProblems;

    partial void OnNameChanged(string value)
    {
        Model.Name = value.Trim();
        _changed();
    }

    partial void OnIsEnabledChanged(bool value)
    {
        Model.IsEnabled = value;
        _changed();
    }

    /// <summary>Ролики, которые пойдут в папку, по порядку.</summary>
    public List<Video> Videos => Items.Where(i => i.IsIncluded).Select(i => i.Video).ToList();

    /// <summary>Пересобрать состав по текущему видеоряду с учётом правок этой папки.</summary>
    public void Rebuild(IReadOnlyList<Video> playlist, IEnumerable<Video> catalog, TimeSpan target, TimeSpan tolerance)
    {
        _target = target;
        _tolerance = tolerance;

        var excluded = Model.ExcludedVideoIds.ToHashSet();
        var inPlaylist = new HashSet<Guid>();

        Items.Clear();
        foreach (var video in playlist)
        {
            if (inPlaylist.Add(video.Id))
                Items.Add(CreateItem(video, isExtra: false, isIncluded: !excluded.Contains(video.Id)));
        }

        var byId = new Dictionary<Guid, Video>();
        foreach (var v in catalog)
            byId.TryAdd(v.Id, v);

        var seen = new HashSet<Guid>();
        foreach (var id in Model.ExtraVideoIds)
        {
            if (!inPlaylist.Contains(id) && seen.Add(id) && byId.TryGetValue(id, out var video))
                Items.Add(CreateItem(video, isExtra: true, isIncluded: true));
        }

        Recalc();
    }

    /// <summary>Добавить ролик только в эту папку. Если он есть в видеоряде, но снят, — просто вернуть галочку.</summary>
    public void AddExtra(Video video)
    {
        ArgumentNullException.ThrowIfNull(video);

        var existing = Items.FirstOrDefault(i => i.Video.Id == video.Id);
        if (existing is not null)
        {
            existing.IsIncluded = true; // OnToggled сохранит изменение
            return;
        }

        Model.ExtraVideoIds.Add(video.Id);
        Items.Add(CreateItem(video, isExtra: true, isIncluded: true));
        Recalc();
        _changed();
    }

    /// <summary>Убрать все правки папки: она снова получает весь видеоряд.</summary>
    public void ResetChanges()
    {
        Model.ExcludedVideoIds.Clear();
        Model.ExtraVideoIds.Clear();
    }

    /// <summary>Путь сменили — обновить привязки.</summary>
    public void NotifyFolderChanged() => OnPropertyChanged(nameof(FolderPath));

    /// <summary>Итог выгрузки в эту папку — строка под названием в списке.</summary>
    public void SetResult(ExportFolderResult result, DateTime at)
    {
        ArgumentNullException.ThrowIfNull(result);

        if (result.FolderError is not null)
        {
            LastResultText = "Не выгружено: " + result.FolderError;
            LastResultHasProblems = true;
            return;
        }

        Model.LastExportAt = at;
        var parts = new List<string> { $"скопировано {result.Copied.Count}" };
        if (result.AlreadyThere.Count > 0) parts.Add($"уже были {result.AlreadyThere.Count}");
        if (result.Renamed.Count > 0) parts.Add($"под другим именем {result.Renamed.Count}");
        if (result.Failed.Count > 0) parts.Add($"ошибок {result.Failed.Count}");
        if (result.Cancelled) parts.Add("остановлено");

        LastResultText = $"Выгрузка {at:dd.MM.yyyy HH:mm}: " + string.Join(", ", parts);
        LastResultHasProblems = !result.IsSuccess;
    }

    private ExportItemViewModel CreateItem(Video video, bool isExtra, bool isIncluded)
        => new(video, isExtra, isIncluded, OnToggled, OnRemoved);

    private void OnToggled(ExportItemViewModel item)
    {
        if (!item.IsExtra)
        {
            var id = item.Video.Id;
            if (item.IsIncluded)
                Model.ExcludedVideoIds.RemoveAll(x => x == id);
            else if (!Model.ExcludedVideoIds.Contains(id))
                Model.ExcludedVideoIds.Add(id);
        }

        Recalc();
        _changed();
    }

    private void OnRemoved(ExportItemViewModel item)
    {
        if (!item.IsExtra)
        {
            item.IsIncluded = false; // ролик видеоряда не удаляется, а снимается галочка
            return;
        }

        Model.ExtraVideoIds.RemoveAll(x => x == item.Video.Id);
        Items.Remove(item);
        Recalc();
        _changed();
    }

    private void Recalc()
    {
        var included = Items.Where(i => i.IsIncluded).ToList();
        var digits = Math.Max(2, included.Count.ToString(CultureInfo.InvariantCulture).Length);
        var n = 0;
        foreach (var item in Items)
            item.NumberText = item.IsIncluded ? (++n).ToString("D" + digits, CultureInfo.InvariantCulture) : "—";

        var total = TimeSpan.FromTicks(included.Sum(i => i.Video.Duration.Ticks));
        var lower = _target - _tolerance;
        var upper = _target + _tolerance;
        Status = total > upper ? DurationStatusEnum.Overrun : total < lower ? DurationStatusEnum.Underrun : DurationStatusEnum.Normal;
        StatusText = Status switch
        {
            DurationStatusEnum.Overrun => $"длиннее на {TimeFormat.Duration(total - upper)}",
            DurationStatusEnum.Underrun => $"не хватает {TimeFormat.Duration(lower - total)}",
            _ => "в норме"
        };
        SummaryText = $"{RuText.Videos(included.Count)} · {TimeFormat.Duration(total)}";

        var off = Items.Count(i => !i.IsExtra && !i.IsIncluded);
        var extra = Items.Count(i => i.IsExtra);
        IsModified = off + extra > 0 || Model.ExcludedVideoIds.Count + Model.ExtraVideoIds.Count > 0;

        var changes = new List<string>();
        if (off > 0) changes.Add($"не идут: {off}");
        if (extra > 0) changes.Add($"только здесь: {extra}");
        ChangesText = changes.Count == 0 ? "Как в видеоряде" : string.Join(" · ", changes);
    }
}
