using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MFZ.Helpers;
using MFZLibCore.Classes;
using MFZLibCore.Classes.BaseClasses;
using MFZLibCore.Exceptions;

namespace MFZ.ViewModels;

/// <summary>Раздел «Каталог»: ролики, фильтры, добавление и удаление, карточка ролика.</summary>
public sealed partial class MainViewModel
{
    private readonly List<VideoRowViewModel> _allRows = [];
    private bool _rebuildingCatalog;

    /// <summary>Задача последней смены карточки в редакторе (для тестов и последовательности действий).</summary>
    internal Task EditorSwitchTask { get; private set; } = Task.CompletedTask;

    /// <summary>Каталог с учётом фильтров.</summary>
    public ObservableCollection<VideoRowViewModel> CatalogItems { get; } = [];

    /// <summary>Список каталога пуст (с учётом фильтров) — показать подсказку.</summary>
    public bool HasNoCatalogItems => CatalogItems.Count == 0;

    public IReadOnlyList<FilterOption> GroupFilterOptions { get; }
    public IReadOnlyList<FilterOption> ShownFilterOptions { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCatalogOpen))]
    [NotifyPropertyChangedFor(nameof(CatalogFolderText))]
    [NotifyPropertyChangedFor(nameof(IsCatalogClosed))]
    [NotifyPropertyChangedFor(nameof(CatalogFolderName))]
    private string? _catalogFolder;

    public bool IsCatalogOpen => CatalogFolder is not null;
    public bool IsCatalogClosed => CatalogFolder is null;

    public string CatalogFolderText => CatalogFolder ?? "папка каталога не открыта";

    /// <summary>Имя папки каталога для бокового меню (полный путь — в подсказке).</summary>
    public string CatalogFolderName
    {
        get
        {
            if (CatalogFolder is null) return "Не выбрана";
            var name = Path.GetFileName(CatalogFolder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            return string.IsNullOrEmpty(name) ? CatalogFolder : name;
        }
    }

    [ObservableProperty]
    private VideoRowViewModel? _selectedVideo;

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private int _groupFilter;

    [ObservableProperty]
    private int _shownFilter;

    [ObservableProperty]
    private string _tagFilter = string.Empty;

    [ObservableProperty]
    private bool _onlyActiveOnDate;

    [ObservableProperty]
    private string _catalogSummary = string.Empty;

    partial void OnSearchTextChanged(string value) => ApplyFilter();
    partial void OnGroupFilterChanged(int value) => ApplyFilter();
    partial void OnShownFilterChanged(int value) => ApplyFilter();
    partial void OnTagFilterChanged(string value) => ApplyFilter();
    partial void OnOnlyActiveOnDateChanged(bool value) => ApplyFilter();

    partial void OnSelectedVideoChanged(VideoRowViewModel? value)
    {
        RefreshCommands();

        // Пустой выбор (фильтр скрыл строку) — карточка остаётся в редакторе
        if (_rebuildingCatalog || value is null || ReferenceEquals(value.Video, Editor.Video))
            return;

        EditorSwitchTask = SwitchEditorAsync(value.Video);
    }

    private async Task SwitchEditorAsync(Video next)
    {
        // Вопрос показываем после завершения смены выделения в списке, а не внутри неё
        await Task.Yield();

        if (Editor.IsDirty && Editor.Video is { } current && !ReferenceEquals(current, next))
        {
            if (_dialogs.Confirm($"В карточке «{current.Title}» есть несохранённые изменения.\nСохранить их?"))
            {
                await Editor.ApplyAsync();
                if (Editor.IsDirty)
                    _dialogs.ShowWarning("Изменения не сохранены:\n" + Editor.ErrorText);
            }
        }

        Editor.Load(next);
    }

    // ---------------------------------------------------------------
    // Команды каталога
    // ---------------------------------------------------------------
    private bool CanOpenFolder() => !IsBusy;
    private bool CanUseCatalog() => IsCatalogOpen && !IsBusy;
    private bool CanUseSelectedVideo() => IsCatalogOpen && !IsBusy && SelectedVideo is not null;

    [RelayCommand(CanExecute = nameof(CanOpenFolder))]
    private async Task OpenFolderAsync()
    {
        if (!ConfirmDiscardEditor("Открыть другую папку без их сохранения?"))
            return;

        if (HasUnsavedChanges && Slots.Count > 0
            && !_dialogs.Confirm("Текущий ряд не сохранён. Открыть другую папку каталога?"))
            return;

        var dir = _dialogs.PickFolder("Папка каталога (в ней хранятся catalog.json и архив рядов)");
        if (dir is null) return;

        await RunBusyAsync("Открытие каталога", () => OpenFolderCoreAsync(dir));
    }

    private async Task OpenFolderCoreAsync(string dir)
    {
        try
        {
            await _session.OpenFolderAsync(dir);
        }
        catch (StorageException ex) when (ex.BackupFilePath is not null)
        {
            _log.Error("Каталог повреждён", ex);
            if (!_dialogs.Confirm(ex.Message +
                    "\n\nВосстановить каталог из резервной копии (catalog.json.bak)?" +
                    "\nИзменения, сделанные после её создания, будут потеряны."))
            {
                StatusMessage = "Каталог не открыт";
                return;
            }

            _session.RestoreCatalogBackup(dir);
            _log.Warning($"Каталог восстановлен из резервной копии: {ex.BackupFilePath}");
            await _session.OpenFolderAsync(dir);
        }

        // Проверка наличия файлов — обращение к диску, поэтому не в потоке интерфейса
        var catalog = _session.Catalog.ToList();
        var rows = await Task.Run(() => catalog.Select(v => new VideoRowViewModel(v)).ToList());

        CatalogFolder = _session.DirectoryPath;
        _allRows.Clear();
        _allRows.AddRange(rows);
        Editor.Load(null);
        ResetPlaylistState();
        ApplyFilter();
        await LoadCurrentPlaylistAsync();
        await LoadExportConfigAsync();

        var issues = _allRows.Count(r => r.HasIssues);
        _log.Info($"Открыт каталог «{CatalogFolder}»: роликов {_allRows.Count}, с замечаниями {issues}");
        StatusMessage = $"Открыт каталог: роликов {_allRows.Count}" + (issues > 0 ? $", с замечаниями: {issues}" : string.Empty);
    }

    [RelayCommand(CanExecute = nameof(CanUseCatalog))]
    private async Task AddFilesAsync()
    {
        var files = _dialogs.PickVideoFiles();
        if (files is null || files.Length == 0) return;

        await ImportAsync(() => _session.ImportFilesAsync(files));
    }

    [RelayCommand(CanExecute = nameof(CanUseCatalog))]
    private async Task AddFolderAsync()
    {
        var folder = _dialogs.PickFolder("Папка с видео для добавления в каталог");
        if (folder is null) return;

        var recursive = HasSubfolders(folder)
                        && _dialogs.Confirm("В папке есть вложенные папки. Добавить видео и из них?");

        await ImportAsync(() => _session.ImportFolderAsync(folder, recursive));
    }

    /// <summary>Файлы и папки, перетащенные из проводника в список каталога.</summary>
    public async Task ImportDroppedAsync(IReadOnlyCollection<string> paths)
    {
        if (!IsCatalogOpen)
        {
            _dialogs.ShowWarning("Сначала откройте папку каталога.");
            return;
        }

        if (IsBusy) return;

        var files = paths.Where(File.Exists).ToList();
        var folders = paths.Where(Directory.Exists).ToList();

        await ImportAsync(async () =>
        {
            var report = await _session.ImportFilesAsync(files);
            foreach (var folder in folders)
            {
                var part = await _session.ImportFolderAsync(folder, recursive: true);
                report.Added.AddRange(part.Added);
                report.AlreadyInCatalog.AddRange(part.AlreadyInCatalog);
                report.Unsupported.AddRange(part.Unsupported);
                report.Missing.AddRange(part.Missing);
            }
            return report;
        });
    }

    private async Task ImportAsync(Func<Task<ImportReport>> import)
    {
        await RunBusyAsync("Добавление видео", async () =>
        {
            var report = await import();

            var newRows = report.Added.Select(v => new VideoRowViewModel(v)).ToList();
            _allRows.AddRange(newRows);
            ApplyFilter();
            if (newRows.Count > 0 && CatalogItems.Contains(newRows[0]))
                SelectedVideo = newRows[0];
            Recalc();

            var unknown = report.DurationUnknown.Count();
            _log.Info($"Добавление видео: добавлено {report.Added.Count}, без длительности {unknown}, " +
                      $"уже в каталоге {report.AlreadyInCatalog.Count}, не .mp4 {report.Unsupported.Count}, не найдено {report.Missing.Count}");

            StatusMessage = report.Added.Count > 0
                ? $"Добавлено в каталог: {report.Added.Count}"
                : "Новых видео не добавлено";

            var problems = unknown + report.Unsupported.Count + report.Missing.Count;
            if (problems > 0)
                _dialogs.ShowWarning(DescribeImport(report));
            else if (report.Added.Count == 0)
                _dialogs.ShowInfo(DescribeImport(report));
        });
    }

    private static string DescribeImport(ImportReport r)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Добавлено в каталог: {r.Added.Count}.");

        var unknown = r.DurationUnknown.Select(v => v.Title).ToList();
        if (unknown.Count > 0)
        {
            sb.AppendLine().AppendLine($"Не удалось прочитать длительность ({unknown.Count}). Укажите её в свойствах ролика,");
            sb.AppendLine("иначе ролик не попадёт в автосборку:").AppendLine(Names(unknown));
        }

        if (r.AlreadyInCatalog.Count > 0)
            sb.AppendLine().AppendLine($"Уже были в каталоге: {r.AlreadyInCatalog.Count}.");

        if (r.Unsupported.Count > 0)
        {
            sb.AppendLine().AppendLine($"Пропущено — поддерживается только формат .mp4 ({r.Unsupported.Count}):");
            sb.AppendLine(Names(r.Unsupported.Select(Path.GetFileName)));
        }

        if (r.Missing.Count > 0)
        {
            sb.AppendLine().AppendLine($"Файлы не найдены ({r.Missing.Count}):");
            sb.AppendLine(Names(r.Missing));
        }

        return sb.ToString().TrimEnd();
    }

    private static bool HasSubfolders(string folder)
    {
        try
        {
            return Directory.EnumerateDirectories(folder).Any();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanUseSelectedVideo))]
    private void RevealInExplorer()
    {
        if (SelectedVideo is not { } row) return;

        if (!File.Exists(row.FilePath))
            _dialogs.ShowWarning($"Файл не найден:\n{row.FilePath}\n\nБудет открыта его папка, если она существует.");

        try
        {
            _shell.RevealInExplorer(row.FilePath);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            _log.Error($"Не удалось открыть проводник для «{row.FilePath}»", ex);
            _dialogs.ShowError($"Не удалось открыть проводник.\n\n{ex.Message}");
        }
    }

    [RelayCommand(CanExecute = nameof(CanUseSelectedVideo))]
    private async Task RemoveFromCatalogAsync()
    {
        if (SelectedVideo is not { } row) return;

        var inPlaylist = Slots.Any(s => s.Video.Id == row.Video.Id);
        var question = $"Убрать «{row.Title}» из каталога?\nФайл на диске не удаляется."
                       + (inPlaylist ? "\n\nРолик также будет убран из текущего ряда." : string.Empty);
        if (!_dialogs.Confirm(question)) return;

        await RunBusyAsync("Удаление из каталога", async () =>
        {
            await _session.RemoveVideosAsync([row.Video]);

            _allRows.Remove(row);
            if (ReferenceEquals(Editor.Video, row.Video))
                Editor.Load(null);

            if (inPlaylist)
            {
                foreach (var slot in Slots.Where(s => s.Video.Id == row.Video.Id).ToList())
                    Slots.Remove(slot);
                MarkPlaylistChanged();
            }

            ApplyFilter();
            Recalc();

            _log.Info($"Карточка «{row.Title}» ({row.Video.Id}) убрана из каталога");
            StatusMessage = $"«{row.Title}» убран из каталога";
        });
    }

    /// <summary>«В видеоряд»: поставить ролик, выбранный в каталоге, в текущий ряд.</summary>
    [RelayCommand(CanExecute = nameof(CanUseSelectedVideo))]
    private void AddCatalogSelectionToPlaylist()
    {
        if (SelectedVideo is not { } row) return;

        if (Editor.IsDirty && ReferenceEquals(Editor.Video, row.Video))
        {
            _dialogs.ShowWarning("Сначала сохраните изменения в карточке ролика.");
            return;
        }

        AddVideoToPlaylist(row);
    }

    [RelayCommand]
    private void ClearFilters()
    {
        SearchText = string.Empty;
        GroupFilter = 0;
        ShownFilter = 0;
        TagFilter = string.Empty;
        OnlyActiveOnDate = false;
    }

    // ---------------------------------------------------------------
    // Фильтр и сводка
    // ---------------------------------------------------------------
    private void ApplyFilter()
    {
        var date = Today;
        var search = SearchText.Trim();
        var tag = TagFilter.Trim();
        var selected = SelectedVideo;

        _rebuildingCatalog = true;
        try
        {
            CatalogItems.Clear();

            var ordered = _allRows
                .OrderBy(r => r.Group)
                .ThenBy(r => r.Title, StringComparer.CurrentCultureIgnoreCase);

            foreach (var row in ordered)
            {
                if (search.Length > 0 && !row.Title.Contains(search, StringComparison.CurrentCultureIgnoreCase)) continue;
                if (GroupFilter is >= 1 and <= 4 && row.Group != GroupFilter) continue;
                if (ShownFilter == 1 && !row.HasBeenShown) continue;
                if (ShownFilter == 2 && row.HasBeenShown) continue;
                if (tag.Length > 0 && !row.HelperTag.Contains(tag, StringComparison.CurrentCultureIgnoreCase)) continue;
                if (OnlyActiveOnDate && !row.IsActiveOn(date)) continue;

                CatalogItems.Add(row);
            }

            SelectedVideo = selected is not null && CatalogItems.Contains(selected) ? selected : null;
        }
        finally
        {
            _rebuildingCatalog = false;
        }

        OnPropertyChanged(nameof(HasNoCatalogItems));
        UpdateCatalogSummary();
        RefreshCommands();
    }

    private void UpdateCatalogSummary()
    {
        if (!IsCatalogOpen)
        {
            CatalogSummary = string.Empty;
            return;
        }

        var date = Today;
        CatalogSummary =
            $"Роликов в каталоге: {_allRows.Count} · показано: {CatalogItems.Count} · " +
            $"подходят на сегодня: {_allRows.Count(r => r.IsActiveOn(date))} · " +
            $"с замечаниями: {_allRows.Count(r => r.HasIssues)}";
    }

    /// <summary>Обновить строки каталога после изменения карточек (например, отметок «показывался»).</summary>
    private void RefreshRows()
    {
        foreach (var row in _allRows)
            row.Refresh();
        ApplyFilter();
        Editor.ReloadIfClean();
    }

    private void OnVideoEdited(Video video)
    {
        _allRows.FirstOrDefault(r => ReferenceEquals(r.Video, video))?.Refresh(recheckFile: true);
        Recalc();
        UpdateCatalogSummary();
        StatusMessage = $"Карточка «{video.Title}» сохранена";
    }
}
