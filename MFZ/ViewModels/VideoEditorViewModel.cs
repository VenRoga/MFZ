using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MFZ.Helpers;
using MFZ.Services;
using MFZLibCore.Classes.BaseClasses;
using MFZLibCore.Exceptions;
using MFZLibCore.Services;

namespace MFZ.ViewModels;

/// <summary>
/// Редактор свойств выбранного ролика: название, длительность, даты, группа, «100% в ряд»,
/// «показывался», вспомогательная пометка. Изменения записываются в catalog.json по кнопке «Применить».
/// </summary>
public sealed partial class VideoEditorViewModel : ObservableObject
{
    private static readonly HashSet<string> EditableProperties =
    [
        nameof(Title), nameof(DurationText), nameof(StartDate), nameof(EndDate),
        nameof(Group), nameof(IsMandatory), nameof(HasBeenShown), nameof(HelperTag)
    ];

    private readonly PlaylistSessionService _session;
    private readonly IDialogService _dialogs;
    private readonly ILogService _log;

    private Video? _video;
    private bool _loading;
    private bool _loadedHasBeenShown; // значение «показывался» на момент загрузки в редактор

    // Точная длительность и её текст: если текст не меняли, при сохранении остаётся точное значение
    // (в поле показывается округлённое до секунд)
    private (string Text, TimeSpan Exact)? _exactDuration;

    public VideoEditorViewModel(PlaylistSessionService session, IDialogService dialogs, ILogService log)
    {
        _session = session;
        _dialogs = dialogs;
        _log = log;
    }

    /// <summary>Карточка сохранена — обновить каталог и ряд.</summary>
    public event Action<Video>? Applied;

    public static IReadOnlyList<int> Groups { get; } = [1, 2, 3, 4];

    public Video? Video => _video;
    public bool HasVideo => _video is not null;
    public bool HasNoVideo => _video is null;

    [ObservableProperty]
    private string _title = string.Empty;

    [ObservableProperty]
    private string _durationText = string.Empty;

    /// <summary>Итог кнопки «Из файла»: «Прочитано из файла: 2:00» — чтобы было видно, что она сработала.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDurationNote))]
    private string _durationNoteText = string.Empty;

    public bool HasDurationNote => DurationNoteText.Length > 0;

    // Длительность меняют вручную — подсказка о чтении из файла больше не относится к полю
    partial void OnDurationTextChanged(string value) => DurationNoteText = string.Empty;

    [ObservableProperty]
    private DateTime? _startDate;

    [ObservableProperty]
    private DateTime? _endDate;

    [ObservableProperty]
    private int _group = 4;

    [ObservableProperty]
    private bool _isMandatory;

    [ObservableProperty]
    private bool _hasBeenShown;

    [ObservableProperty]
    private string _helperTag = string.Empty;

    [ObservableProperty]
    private string _filePath = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasErrors))]
    private string _errorText = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyCommand))]
    [NotifyCanExecuteChangedFor(nameof(RevertCommand))]
    private bool _isDirty;

    public bool HasErrors => ErrorText.Length > 0;

    /// <summary>Перечитать открытую карточку, если в редакторе нет несохранённых правок.</summary>
    public void ReloadIfClean()
    {
        if (_video is not null && !IsDirty)
            Load(_video);
    }

    /// <summary>Показать карточку в редакторе (несохранённые правки предыдущей карточки сбрасываются).</summary>
    public void Load(Video? video)
    {
        _loading = true;
        try
        {
            _video = video;
            Title = video?.Title ?? string.Empty;
            DurationText = video is { HasKnownDuration: true } ? TimeFormat.Duration(video.Duration) : string.Empty;
            _exactDuration = video is { HasKnownDuration: true } ? (DurationText, video.Duration) : null;
            StartDate = video?.StartDate.ToDateTime(TimeOnly.MinValue);
            EndDate = video?.EndDate?.ToDateTime(TimeOnly.MinValue);
            Group = video?.PriorityGroup ?? 4;
            IsMandatory = video?.IsMandatory ?? false;
            HasBeenShown = video?.HasBeenShown ?? false;
            _loadedHasBeenShown = HasBeenShown;
            HelperTag = video?.HelperTag ?? string.Empty;
            FilePath = video?.FilePath ?? string.Empty;
            ErrorText = string.Empty;
            DurationNoteText = string.Empty;
            IsDirty = false;
        }
        finally
        {
            _loading = false;
        }

        OnPropertyChanged(nameof(Video));
        OnPropertyChanged(nameof(HasVideo));
        OnPropertyChanged(nameof(HasNoVideo));
        ReadDurationCommand.NotifyCanExecuteChanged();
    }

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);

        if (!_loading && _video is not null && e.PropertyName is not null && EditableProperties.Contains(e.PropertyName))
            IsDirty = true;
    }

    private bool CanApply() => _video is not null && IsDirty;

    [RelayCommand(CanExecute = nameof(CanApply))]
    public async Task ApplyAsync()
    {
        if (_video is null) return;

        var errors = Validate(out var duration);
        ErrorText = string.Join(Environment.NewLine, errors);
        if (errors.Count > 0) return;

        var video = _video;
        var before = Snapshot.Of(video);

        video.Title = Title.Trim();
        video.Duration = duration;
        video.StartDate = DateOnly.FromDateTime(StartDate!.Value);
        video.EndDate = EndDate is { } end ? DateOnly.FromDateTime(end) : null;
        video.PriorityGroup = Group;
        video.IsMandatory = IsMandatory;
        // «Показывался» программа ставит сама при формировании и сохранении ряда, пока карточка открыта
        // в редакторе. Записываем флаг, только если его изменил пользователь, — иначе затрём новую отметку
        if (HasBeenShown != _loadedHasBeenShown)
            video.HasBeenShown = HasBeenShown;
        video.HelperTag = string.IsNullOrWhiteSpace(HelperTag) ? null : HelperTag.Trim();

        try
        {
            await _session.SaveCatalogAsync();
        }
        catch (StorageException ex)
        {
            before.RestoreTo(video); // на диск не записалось — возвращаем как было
            _log.Error($"Не удалось сохранить карточку «{video.Title}»", ex);
            _dialogs.ShowError(ex.Message);
            return;
        }

        _log.Info($"Изменена карточка «{video.Title}» ({video.Id}): группа {video.PriorityGroup}, " +
                  $"период {TimeFormat.Date(video.StartDate)}–{(video.EndDate is { } e ? TimeFormat.Date(e) : "без окончания")}, " +
                  $"длительность {TimeFormat.Duration(video.Duration)}, 100%: {video.IsMandatory}, показывался: {video.HasBeenShown}");

        Load(video); // перечитать: нормализованные значения и сброс признака изменений
        Applied?.Invoke(video);
    }

    /// <summary>
    /// Для окна «Новый ролик»: проверить карточку и сохранить, если есть изменения.
    /// true — карточка корректна и записана.
    /// </summary>
    public async Task<bool> SaveIfValidAsync()
    {
        if (_video is null) return false;

        var errors = Validate(out _);
        ErrorText = string.Join(Environment.NewLine, errors);
        if (errors.Count > 0) return false;

        if (IsDirty)
            await ApplyAsync();

        return !IsDirty && !HasErrors;
    }

    private bool CanRevert() => IsDirty;

    [RelayCommand(CanExecute = nameof(CanRevert))]
    private void Revert() => Load(_video);

    private bool CanReadDuration() => _video is not null;

    [RelayCommand(CanExecute = nameof(CanReadDuration))]
    private void ReadDuration()
    {
        if (_video is null) return;

        var duration = _session.ReadDuration(FilePath);
        if (duration is null)
        {
            DurationNoteText = string.Empty;
            ErrorText = "Не удалось прочитать длительность из файла. Введите её вручную в формате м:сс.";
            return;
        }

        var before = DurationText.Trim();
        var text = TimeFormat.Duration(duration.Value);
        DurationText = text;
        _exactDuration = (text, duration.Value);
        ErrorText = string.Empty;
        DurationNoteText = before == text
            ? $"Длительность совпадает с файлом: {text}"
            : $"Прочитано из файла: {text}";
    }

    private List<string> Validate(out TimeSpan duration)
    {
        var errors = new List<string>();
        duration = TimeSpan.Zero;

        if (string.IsNullOrWhiteSpace(Title))
            errors.Add("Укажите название.");

        var durationText = DurationText.Trim();
        if (durationText.Length > 0)
        {
            if (_exactDuration is { } exact && exact.Text == durationText)
                duration = exact.Exact;
            else if (!TimeFormat.TryParse(durationText, out duration) || duration <= TimeSpan.Zero)
                errors.Add("Длительность: введите в формате м:сс, например 1:30.");
            else if (duration > TimeSpan.FromHours(24))
                errors.Add("Длительность больше суток — проверьте значение.");
        }

        if (StartDate is null)
            errors.Add("Укажите дату начала показа.");

        if (Group is < 1 or > 4)
            errors.Add("Группа — от 1 до 4.");
        else if (Group is 1 or 2 or 3 && EndDate is null)
            errors.Add($"Для группы {Group} дата окончания показа обязательна.");

        if (StartDate is { } s && EndDate is { } e && e.Date < s.Date)
            errors.Add("Дата окончания раньше даты начала.");

        return errors;
    }

    /// <summary>Копия полей карточки для отката при ошибке записи.</summary>
    private sealed record Snapshot(
        string Title, TimeSpan Duration, DateOnly StartDate, DateOnly? EndDate,
        int PriorityGroup, bool IsMandatory, bool HasBeenShown, string? HelperTag)
    {
        public static Snapshot Of(Video v)
            => new(v.Title, v.Duration, v.StartDate, v.EndDate, v.PriorityGroup, v.IsMandatory, v.HasBeenShown, v.HelperTag);

        public void RestoreTo(Video v)
        {
            v.Title = Title;
            v.Duration = Duration;
            v.StartDate = StartDate;
            v.EndDate = EndDate;
            v.PriorityGroup = PriorityGroup;
            v.IsMandatory = IsMandatory;
            v.HasBeenShown = HasBeenShown;
            v.HelperTag = HelperTag;
        }
    }
}
