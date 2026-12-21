using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MFZ.Helpers;
using MFZLib.Enums;
using MFZLibCore.Classes;
using MFZLibCore.Classes.BaseClasses;
using MFZLibCore.Services;

namespace MFZ.ViewModels;

/// <summary>
/// Раздел «Видеоряд»: один текущий ряд, который всё время правится.
/// Ролики с истёкшей датой показа убираются автоматически; если новый ролик не помещается —
/// программа предлагает убрать наименее приоритетные.
/// </summary>
public sealed partial class MainViewModel
{
    private PlayList? _playlist;
    private List<string> _buildNotes = []; // замечания автосборки; сбрасываются при ручной правке

    /// <summary>Позиции текущего ряда по порядку.</summary>
    public ObservableCollection<SlotViewModel> Slots { get; } = [];

    /// <summary>Замечания к ряду (пересчитываются при каждом изменении).</summary>
    public ObservableCollection<string> Warnings { get; } = [];

    public static DateOnly Today => PlaylistSessionService.Today;

    [ObservableProperty]
    private SlotViewModel? _selectedSlot;

    [ObservableProperty]
    private bool _hasUnsavedChanges;

    [ObservableProperty]
    private string _totalText = "0:00";

    [ObservableProperty]
    private string _totalOfTargetText = "0:00 из 15:00";

    [ObservableProperty]
    private string _differenceText = string.Empty;

    /// <summary>Целевая длительность текстом: «15:00».</summary>
    [ObservableProperty]
    private string _targetText = "15:00";

    [ObservableProperty]
    private string _statusText = string.Empty;

    [ObservableProperty]
    private string _statusIcon = "\uE946";

    [ObservableProperty]
    private string _limitsText = string.Empty;

    [ObservableProperty]
    private string _slotCountText = string.Empty;

    [ObservableProperty]
    private string _savedStateText = string.Empty;

    [ObservableProperty]
    private string _warningsHeader = string.Empty;

    [ObservableProperty]
    private string _refillButtonText = "Добить до нормы";

    /// <summary>Состояние хронометража; null — ряда нет.</summary>
    [ObservableProperty]
    private DurationStatusEnum? _durationStatus;

    /// <summary>Счётчик для перерисовки шкалы.</summary>
    [ObservableProperty]
    private int _timelineVersion;

    [ObservableProperty]
    private TimeSpan _targetDuration;

    [ObservableProperty]
    private TimeSpan _tolerance;

    /// <summary>Сообщение об автоматически убранных роликах (истёк срок показа).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNotice))]
    private string _noticeText = string.Empty;

    public bool HasNotice => NoticeText.Length > 0;
    public bool HasPlaylist => _playlist is not null;
    public bool IsPlaylistEmpty => Slots.Count == 0;
    public bool HasWarnings => Warnings.Count > 0;
    public string TodayText => TimeFormat.LongDate(Today);

    partial void OnSelectedSlotChanged(SlotViewModel? value) => RefreshCommands();
    partial void OnHasUnsavedChangesChanged(bool value)
    {
        UpdatePlaylistSummary();
        RefreshCommands();
    }

    // ---------------------------------------------------------------
    // Сохранение, сборка, добивка
    // ---------------------------------------------------------------
    private bool CanEditPlaylist() => IsCatalogOpen && !IsBusy && _playlist is not null;
    private bool CanSave() => CanEditPlaylist() && (HasUnsavedChanges || _playlist!.SavedAt is null);

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task SaveAsync()
    {
        if (_playlist is null) return;

        await RunBusyAsync("Сохранение видеоряда", async () =>
        {
            var model = SyncModel();
            var archived = await _session.SaveCurrentPlaylistAsync(model);
            HasUnsavedChanges = false;
            NoticeText = string.Empty;
            RefreshRows();
            Recalc();
            _log.Info($"Видеоряд сохранён, копия в архиве: {archived}");
            StatusMessage = $"Видеоряд сохранён в {model.SavedAt:HH:mm}";
        });
    }

    /// <summary>«Собрать заново»: автосборка по правилам ТЗ на сегодня вместо текущего состава.</summary>
    [RelayCommand(CanExecute = nameof(CanEditPlaylist))]
    private async Task RebuildAsync()
    {
        if (Slots.Count > 0
            && !_dialogs.Confirm("Собрать видеоряд заново?\nТекущий состав будет заменён автоматически собранным."))
            return;

        await RunBusyAsync("Сборка видеоряда", async () =>
        {
            var built = await _session.BuildForDateAsync(Today);
            built.Id = _playlist?.Id ?? built.Id;
            built.SavedAt = _playlist?.SavedAt;
            SetPlaylist(built, hasUnsavedChanges: true, keepBuildNotes: true);
            NoticeText = string.Empty;
            RefreshRows();

            StatusMessage = $"Видеоряд собран: {RuText.Videos(built.Slots.Count)}, {TimeFormat.Duration(built.TotalDuration)}";
            if (built.Status == DurationStatusEnum.Overrun)
                _dialogs.ShowWarning(_buildNotes.FirstOrDefault(n => n.StartsWith("Перебор", StringComparison.Ordinal))
                                     ?? "Ряд длиннее нормы. Уберите лишние ролики.");
        });
    }

    [RelayCommand(CanExecute = nameof(CanEditPlaylist))]
    private async Task RefillAsync()
    {
        if (_playlist is null) return;

        await RunBusyAsync("Добивка видеоряда", async () =>
        {
            var before = Slots.Count;
            var model = SyncModel();
            _session.RemoveExpired(model);
            var refilled = await _session.RefillAsync(model);
            SetPlaylist(refilled, hasUnsavedChanges: true, keepBuildNotes: true);
            RefreshRows();

            var added = Slots.Count - before;
            StatusMessage = added > 0
                ? $"Добавлено: {RuText.Videos(added)}. Итого {TotalText}"
                : $"Подходящих роликов для добивки нет. Итого {TotalText}";

            if (refilled.Status == DurationStatusEnum.Overrun)
                _dialogs.ShowWarning(_buildNotes.FirstOrDefault(n => n.StartsWith("Перебор", StringComparison.Ordinal))
                                     ?? "Ряд длиннее нормы. Уберите лишние ролики.");
        });
    }

    // ---------------------------------------------------------------
    // Добавление роликов
    // ---------------------------------------------------------------
    [ObservableProperty]
    private bool _isAddPanelOpen;

    /// <summary>Ролики, которые можно добавить: подходят на сегодня и ещё не стоят в ряду.</summary>
    public ObservableCollection<VideoRowViewModel> PickItems { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddSelectedToPlaylistCommand))]
    private VideoRowViewModel? _selectedPickVideo;

    [ObservableProperty]
    private string _pickSearchText = string.Empty;

    [ObservableProperty]
    private bool _pickShowAll;

    [ObservableProperty]
    private string _pickSummary = string.Empty;

    partial void OnPickSearchTextChanged(string value) => RefreshPickItems();
    partial void OnPickShowAllChanged(bool value) => RefreshPickItems();

    [RelayCommand(CanExecute = nameof(CanEditPlaylist))]
    private void ToggleAddPanel() => IsAddPanelOpen = !IsAddPanelOpen;

    private bool CanAddPicked() => CanEditPlaylist() && SelectedPickVideo is not null;

    [RelayCommand(CanExecute = nameof(CanAddPicked))]
    private void AddSelectedToPlaylist()
    {
        if (SelectedPickVideo is { } row)
            AddVideoToPlaylist(row);
    }

    /// <summary>
    /// «Загрузить новый ролик»: файл .mp4 добавляется в каталог, оператор заполняет карточку
    /// (даты, группа) и ролик сразу встаёт в ряд.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanEditPlaylist))]
    private async Task LoadNewVideoAsync()
    {
        var files = _dialogs.PickVideoFiles();
        if (files is null || files.Length == 0) return;

        ImportReport? report = null;
        await RunBusyAsync("Загрузка ролика", async () =>
        {
            report = await _session.ImportFilesAsync(files);
            _allRows.AddRange(report.Added.Select(v => new VideoRowViewModel(v)));
            ApplyFilter();
        });
        if (report is null) return;

        if (report.Unsupported.Count + report.Missing.Count > 0)
            _dialogs.ShowWarning(DescribeImport(report));

        // Ролики, которые уже были в каталоге, тоже можно поставить в ряд
        var videos = report.Added.ToList();
        foreach (var path in report.AlreadyInCatalog)
        {
            var existing = _session.Catalog.FirstOrDefault(v => string.Equals(v.FilePath, path, StringComparison.OrdinalIgnoreCase));
            if (existing is not null) videos.Add(existing);
        }

        foreach (var video in videos)
        {
            var editor = new VideoEditorViewModel(_session, _dialogs, _log);
            editor.Load(video);
            if (!_windows.ShowNewVideo(editor))
            {
                StatusMessage = $"«{video.Title}» есть в каталоге, но в ряд не добавлен";
                continue;
            }

            var row = _allRows.FirstOrDefault(r => ReferenceEquals(r.Video, video));
            if (row is null) continue;
            row.Refresh(recheckFile: true);
            AddVideoToPlaylist(row);
        }
    }

    /// <summary>
    /// Добавить ролик в ряд (панель, двойной щелчок, перетаскивание, каталог). index — позиция вставки.
    /// Перед добавлением убираются ролики с истёкшей датой; если ролик не помещается в норму —
    /// окно «Освободить место» с заранее отмеченными наименее приоритетными роликами.
    /// </summary>
    public void AddVideoToPlaylist(VideoRowViewModel row, int? index = null)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (IsBusy || !IsCatalogOpen || _playlist is null) return;

        var video = row.Video;
        var today = Today;

        var existing = Slots.FirstOrDefault(s => s.Video.Id == video.Id);
        if (existing is not null)
        {
            SelectedSlot = existing;
            StatusMessage = $"«{video.Title}» уже есть в ряду";
            return;
        }

        if (!video.HasKnownDuration)
        {
            _dialogs.ShowWarning($"У ролика «{video.Title}» не указана длительность.\nУкажите её в карточке ролика в разделе «Каталог».");
            return;
        }

        if (video.EndDate is { } end && end < today)
        {
            _dialogs.ShowWarning($"Срок показа ролика «{video.Title}» закончился {TimeFormat.Date(end)}.\n" +
                                 "Если ролик нужно показать, продлите дату в его карточке.");
            return;
        }

        if (video.StartDate > today
            && !_dialogs.Confirm($"Показ ролика «{video.Title}» начинается с {TimeFormat.Date(video.StartDate)}.\nДобавить его в ряд заранее?"))
            return;

        // Сначала — убрать истёкшие: может, место уже есть
        var removedTitles = new List<string>();
        var model = SyncModel();
        var expired = _session.RemoveExpired(model);
        if (expired.Count > 0)
        {
            RemoveSlotViewModels(expired);
            removedTitles.AddRange(expired.Select(s => s.Video.Title));
            ShowExpiredNotice(expired);
        }

        if (model.TotalDuration + video.Duration > model.UpperBound)
        {
            var suggestion = _session.SuggestRemovals(model, video);
            var room = new MakeRoomViewModel(video, Slots.ToList(), suggestion, model.TargetDuration, model.AllowedDeviation);
            if (!_windows.ShowMakeRoom(room))
            {
                if (expired.Count > 0) MarkPlaylistChanged();
                StatusMessage = $"«{video.Title}» не добавлен";
                return;
            }

            foreach (var slot in room.SlotsToRemove)
            {
                Slots.Remove(slot);
                removedTitles.Add(slot.Title);
            }
        }

        var newSlot = new SlotViewModel(new PlayListSlot { Video = video, Source = SlotSourceEnum.ManualAdded });
        var at = index is { } i && i >= 0 && i <= Slots.Count ? i : Slots.Count;
        Slots.Insert(at, newSlot);
        SelectedSlot = newSlot;
        MarkPlaylistChanged();

        StatusMessage = removedTitles.Count == 0
            ? $"Добавлен «{video.Title}»"
            : $"Добавлен «{video.Title}». Убрано из ряда: {string.Join(", ", removedTitles.Select(t => $"«{t}»"))}";
    }

    private void RefreshPickItems()
    {
        var today = Today;
        var search = PickSearchText.Trim();
        var inPlaylist = Slots.Select(s => s.Video.Id).ToHashSet();
        var selected = SelectedPickVideo;

        PickItems.Clear();
        foreach (var row in _allRows.OrderBy(r => r.Group).ThenBy(r => r.Title, StringComparer.CurrentCultureIgnoreCase))
        {
            if (inPlaylist.Contains(row.Video.Id)) continue;
            if (!PickShowAll && (!row.IsActiveOn(today) || !row.Video.HasKnownDuration)) continue;
            if (search.Length > 0 && !row.Title.Contains(search, StringComparison.CurrentCultureIgnoreCase)) continue;
            PickItems.Add(row);
        }

        SelectedPickVideo = selected is not null && PickItems.Contains(selected) ? selected : null;
        PickSummary = PickItems.Count > 0
            ? $"Можно добавить: {RuText.Videos(PickItems.Count)}"
            : search.Length > 0 ? "Ничего не найдено"
            : PickShowAll ? "В каталоге нет роликов вне ряда"
            : "Все подходящие на сегодня ролики уже в ряду";
    }

    // ---------------------------------------------------------------
    // Ручная правка
    // ---------------------------------------------------------------
    private bool CanEditSlot() => !IsBusy && SelectedSlot is not null;
    private bool CanMoveUp() => CanEditSlot() && Slots.IndexOf(SelectedSlot!) > 0;
    private bool CanMoveDown() => CanEditSlot() && Slots.IndexOf(SelectedSlot!) < Slots.Count - 1;

    [RelayCommand(CanExecute = nameof(CanEditSlot))]
    private void RemoveSlot()
    {
        if (SelectedSlot is not { } slot) return;

        var index = Slots.IndexOf(slot);
        Slots.Remove(slot);
        SelectedSlot = Slots.Count == 0 ? null : Slots[Math.Min(index, Slots.Count - 1)];
        MarkPlaylistChanged();
        StatusMessage = $"«{slot.Title}» убран из ряда";
    }

    [RelayCommand(CanExecute = nameof(CanMoveUp))]
    private void MoveUp() => MoveSelected(-1);

    [RelayCommand(CanExecute = nameof(CanMoveDown))]
    private void MoveDown() => MoveSelected(+1);

    private void MoveSelected(int delta)
    {
        if (SelectedSlot is not { } slot) return;

        var index = Slots.IndexOf(slot);
        var target = index + delta;
        if (index < 0 || target < 0 || target >= Slots.Count) return;

        Slots.Move(index, target);
        SelectedSlot = slot;
        MarkPlaylistChanged();
    }

    [RelayCommand]
    private void DismissNotice() => NoticeText = string.Empty;

    // ---------------------------------------------------------------
    // Пересчёт
    // ---------------------------------------------------------------

    /// <summary>Загрузить текущий ряд открытой папки и убрать ролики с истёкшей датой.</summary>
    private async Task LoadCurrentPlaylistAsync()
    {
        PlayList playlist;
        try
        {
            playlist = await _session.LoadCurrentPlaylistAsync();
        }
        catch (MFZLibCore.Exceptions.StorageException ex)
        {
            _log.Error("Не удалось прочитать текущий видеоряд", ex);
            _dialogs.ShowWarning(ex.Message);
            playlist = _session.NewEmptyPlaylist();
        }

        var expired = _session.RemoveExpired(playlist);
        SetPlaylist(playlist, hasUnsavedChanges: expired.Count > 0, keepBuildNotes: false);
        ShowExpiredNotice(expired);
    }

    private void ShowExpiredNotice(IReadOnlyCollection<PlayListSlot> expired)
    {
        if (expired.Count == 0) return;
        NoticeText = $"Убраны ролики с истёкшим сроком показа: {string.Join(", ", expired.Select(s => $"«{s.Video.Title}»"))}. " +
                     "Сохраните видеоряд, чтобы закрепить изменения.";
        _log.Info(NoticeText);
    }

    private void RemoveSlotViewModels(IEnumerable<PlayListSlot> removed)
    {
        var set = removed.ToHashSet();
        foreach (var vm in Slots.Where(s => set.Contains(s.Slot)).ToList())
            Slots.Remove(vm);
    }

    private void ResetPlaylistState()
    {
        _playlist = null;
        Slots.Clear();
        SelectedSlot = null;
        _buildNotes = [];
        NoticeText = string.Empty;
        HasUnsavedChanges = false;
    }

    private void SetPlaylist(PlayList playlist, bool hasUnsavedChanges, bool keepBuildNotes)
    {
        playlist.ShowDate = Today;
        _playlist = playlist;
        Slots.Clear();
        foreach (var slot in playlist.Slots)
            Slots.Add(new SlotViewModel(slot));

        SelectedSlot = null;
        HasUnsavedChanges = hasUnsavedChanges;

        // Замечания сборки, которых нет в обычной проверке (например, «перебор на обязательной части»)
        _buildNotes = keepBuildNotes
            ? playlist.Warnings.Except(_session.Analyze(playlist)).ToList()
            : [];

        Recalc();
    }

    private void MarkPlaylistChanged()
    {
        HasUnsavedChanges = true;
        _buildNotes = [];
        Recalc();
    }

    private PlayList SyncModel()
    {
        var playlist = _playlist ?? throw new InvalidOperationException("Видеоряд не загружен.");
        playlist.Slots = Slots.Select(s => s.Slot).ToList();
        playlist.Reindex();
        return playlist;
    }

    /// <summary>Мгновенный пересчёт: порядок, хронометраж, замечания, шкала, список для добавления.</summary>
    private void Recalc()
    {
        if (_playlist is not null)
            SyncModel();

        foreach (var slot in Slots)
            slot.Refresh();

        Warnings.Clear();
        if (_playlist is not null)
        {
            foreach (var note in _buildNotes)
                Warnings.Add(note);

            foreach (var warning in _session.Analyze(_playlist))
            {
                if (!Warnings.Contains(warning))
                    Warnings.Add(warning);
            }
        }

        UpdatePlaylistSummary();
        TimelineVersion++;
        RefreshPickItems();

        OnPropertyChanged(nameof(HasPlaylist));
        OnPropertyChanged(nameof(IsPlaylistEmpty));
        OnPropertyChanged(nameof(HasWarnings));
        RefreshCommands();
    }

    private void UpdatePlaylistSummary()
    {
        var settings = _session.Settings;
        var target = _playlist?.TargetDuration ?? settings.TargetDuration;
        var tolerance = _playlist?.AllowedDeviation ?? settings.AllowedDeviation;

        TargetDuration = target;
        Tolerance = tolerance;
        TargetText = TimeFormat.Duration(target);
        RefillButtonText = $"Добить до {TimeFormat.Duration(target)}";
        LimitsText = $"Норма: от {TimeFormat.Duration(target - tolerance)} до {TimeFormat.Duration(target + tolerance)}";
        SlotCountText = RuText.Videos(Slots.Count);
        WarningsHeader = $"Замечания: {Warnings.Count}";

        SavedStateText = _playlist is null ? string.Empty
            : HasUnsavedChanges ? "Есть несохранённые изменения"
            : _playlist.SavedAt is { } at
                ? $"Сохранён {(at.Date == DateTime.Today ? "сегодня" : at.ToString("dd.MM.yyyy"))} в {at:HH:mm}"
                : "Ещё не сохранён";

        if (_playlist is null)
        {
            TotalText = "0:00";
            TotalOfTargetText = $"0:00 из {TimeFormat.Duration(target)}";
            DifferenceText = string.Empty;
            StatusText = "Нет данных";
            StatusIcon = "\uE946"; // Info
            DurationStatus = null;
            return;
        }

        var total = _playlist.TotalDuration;
        TotalText = TimeFormat.Duration(total);
        TotalOfTargetText = $"{TimeFormat.Duration(total)} из {TimeFormat.Duration(target)}";
        DifferenceText = $"Разница с {TimeFormat.Duration(target)}: {TimeFormat.Signed(total - target)}";
        DurationStatus = _playlist.Status;
        StatusIcon = _playlist.Status == DurationStatusEnum.Normal ? "\uE73E" : "\uE7BA"; // галочка / внимание
        StatusText = _playlist.Status switch
        {
            DurationStatusEnum.Underrun => $"Не хватает {TimeFormat.Duration(_playlist.LowerBound - total)}",
            DurationStatusEnum.Overrun => $"Длиннее на {TimeFormat.Duration(total - _playlist.UpperBound)}",
            _ => "В норме"
        };
    }
}
