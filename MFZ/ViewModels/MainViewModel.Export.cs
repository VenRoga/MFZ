using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MFZLibCore.Classes;
using MFZLibCore.Classes.BaseClasses;
using MFZLibCore.Exceptions;
using MFZLibCore.Services;

namespace MFZ.ViewModels;

/// <summary>
/// Раздел «Выгрузка»: ролики текущего видеоряда копируются в папки (экраны, площадки) с номерами
/// по порядку. Во все папки идёт один ряд, но для каждой его можно немного изменить.
/// Старые файлы в папках не удаляются.
/// </summary>
public sealed partial class MainViewModel
{
    private ExportConfig _exportConfig = new();
    private readonly SemaphoreSlim _exportSaveLock = new(1, 1);
    private CancellationTokenSource? _exportCts;

    /// <summary>Последняя запись списка папок (для тестов и последовательности действий).</summary>
    internal Task ExportSaveTask { get; private set; } = Task.CompletedTask;

    public ObservableCollection<ExportTargetViewModel> ExportTargets { get; } = [];

    public bool HasExportTargets => ExportTargets.Count > 0;
    public bool HasNoExportTargets => ExportTargets.Count == 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedExportTarget))]
    private ExportTargetViewModel? _selectedExportTarget;

    public bool HasSelectedExportTarget => SelectedExportTarget is not null;

    /// <summary>Ролики каталога, которые можно добавить только в выбранную папку.</summary>
    public ObservableCollection<VideoRowViewModel> ExportPickItems { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddExportPickCommand))]
    private VideoRowViewModel? _selectedExportPick;

    [ObservableProperty]
    private string _exportPickSearchText = string.Empty;

    [ObservableProperty]
    private bool _isExporting;

    /// <summary>Ход выгрузки, 0–100.</summary>
    [ObservableProperty]
    private double _exportProgressValue;

    [ObservableProperty]
    private string _exportProgressText = string.Empty;

    /// <summary>«Папок: 7 · отмечено для выгрузки: 6».</summary>
    [ObservableProperty]
    private string _exportSummaryText = string.Empty;

    partial void OnSelectedExportTargetChanged(ExportTargetViewModel? value)
    {
        RefreshExportPickItems();
        RefreshCommands();
    }

    partial void OnExportPickSearchTextChanged(string value) => RefreshExportPickItems();

    partial void OnIsExportingChanged(bool value) => CancelExportCommand.NotifyCanExecuteChanged();

    // ---------------------------------------------------------------
    // Список папок
    // ---------------------------------------------------------------
    private bool CanEditExportTarget() => CanUseCatalog() && SelectedExportTarget is not null;
    private bool CanResetExportTarget() => CanEditExportTarget() && SelectedExportTarget!.IsModified;
    private bool CanAddExportPick() => CanEditExportTarget() && SelectedExportPick is not null;

    [RelayCommand(CanExecute = nameof(CanUseCatalog))]
    private void AddExportFolder()
    {
        var folder = _dialogs.PickFolder("Папка, куда выгружать видеоряд");
        if (folder is null) return;

        if (FindExportTarget(folder) is { } existing)
        {
            _dialogs.ShowWarning($"Эта папка уже есть в списке — «{existing.Name}»:\n{folder}");
            SelectedExportTarget = existing;
            return;
        }

        var model = new ExportTarget { Name = JsonMetaDataStorage.FolderName(folder), FolderPath = folder };
        _exportConfig.Targets.Add(model);

        var target = new ExportTargetViewModel(model, OnExportTargetChanged);
        target.Rebuild(MainPlaylistVideos(), _session.Catalog, TargetDuration, Tolerance);
        ExportTargets.Add(target);
        SelectedExportTarget = target;

        OnPropertyChanged(nameof(HasExportTargets));
        OnPropertyChanged(nameof(HasNoExportTargets));
        OnExportTargetChanged();
        StatusMessage = $"Папка «{model.Name}» добавлена в выгрузку";
    }

    [RelayCommand(CanExecute = nameof(CanEditExportTarget))]
    private void RemoveExportFolder()
    {
        if (SelectedExportTarget is not { } target) return;

        if (!_dialogs.Confirm($"Убрать папку «{target.Name}» из списка выгрузки?\nФайлы в самой папке не удаляются."))
            return;

        var index = ExportTargets.IndexOf(target);
        _exportConfig.Targets.Remove(target.Model);
        ExportTargets.Remove(target);
        SelectedExportTarget = ExportTargets.Count == 0 ? null : ExportTargets[Math.Min(index, ExportTargets.Count - 1)];

        OnPropertyChanged(nameof(HasExportTargets));
        OnPropertyChanged(nameof(HasNoExportTargets));
        OnExportTargetChanged();
        StatusMessage = $"Папка «{target.Name}» убрана из выгрузки";
    }

    [RelayCommand(CanExecute = nameof(CanEditExportTarget))]
    private void ChangeExportFolder()
    {
        if (SelectedExportTarget is not { } target) return;

        var folder = _dialogs.PickFolder($"Новая папка для «{target.Name}»");
        if (folder is null) return;

        if (FindExportTarget(folder) is { } existing && !ReferenceEquals(existing, target))
        {
            _dialogs.ShowWarning($"Эта папка уже есть в списке — «{existing.Name}»:\n{folder}");
            return;
        }

        target.Model.FolderPath = folder;
        target.NotifyFolderChanged();
        OnExportTargetChanged();
        StatusMessage = $"Для «{target.Name}» выбрана папка {folder}";
    }

    [RelayCommand(CanExecute = nameof(CanEditExportTarget))]
    private void OpenExportFolder()
    {
        if (SelectedExportTarget is not { } target) return;

        if (!Directory.Exists(target.FolderPath))
        {
            _dialogs.ShowWarning($"Папка не найдена или недоступна:\n{target.FolderPath}");
            return;
        }

        try
        {
            _shell.OpenFolder(target.FolderPath);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            _log.Error($"Не удалось открыть папку «{target.FolderPath}»", ex);
            _dialogs.ShowError($"Не удалось открыть папку.\n\n{ex.Message}");
        }
    }

    /// <summary>«Как в видеоряде»: убрать правки выбранной папки.</summary>
    [RelayCommand(CanExecute = nameof(CanResetExportTarget))]
    private void ResetExportTarget()
    {
        if (SelectedExportTarget is not { } target) return;

        target.ResetChanges();
        target.Rebuild(MainPlaylistVideos(), _session.Catalog, TargetDuration, Tolerance);
        OnExportTargetChanged();
        StatusMessage = $"«{target.Name}» снова получает весь видеоряд";
    }

    [RelayCommand(CanExecute = nameof(CanAddExportPick))]
    private void AddExportPick()
    {
        if (SelectedExportPick is { } row)
            AddVideoToExportTarget(row);
    }

    /// <summary>Добавить ролик только в выбранную папку (кнопка или двойной щелчок).</summary>
    public void AddVideoToExportTarget(VideoRowViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (IsBusy || SelectedExportTarget is not { } target) return;

        if (!row.Video.HasKnownDuration)
        {
            _dialogs.ShowWarning($"У ролика «{row.Title}» не указана длительность.\nУкажите её в карточке ролика в разделе «Каталог».");
            return;
        }

        target.AddExtra(row.Video);
        StatusMessage = $"«{row.Title}» добавлен только в «{target.Name}»";
    }

    // ---------------------------------------------------------------
    // Выгрузка
    // ---------------------------------------------------------------
    private bool CanExport() => CanUseCatalog() && Slots.Count > 0 && ExportTargets.Any(t => t.IsEnabled);
    private bool CanCancelExport() => IsExporting;

    [RelayCommand(CanExecute = nameof(CanExport))]
    private async Task ExportToFoldersAsync()
    {
        if (HasUnsavedChanges)
        {
            if (!_dialogs.Confirm("Видеоряд изменён, но не сохранён.\nСохранить его и выгрузить?"))
                return;

            await SaveAsync();
            if (HasUnsavedChanges) return; // сохранить не удалось — сообщение уже показано
        }

        RefreshExportTargets();
        var jobs = ExportTargets
            .Where(t => t.IsEnabled)
            .Select(t => (Target: t, Videos: t.Videos))
            .Select(j => (j.Target, j.Videos, Bytes: j.Videos.Sum(v => FileLength(v.FilePath))))
            .ToList();
        var totalBytes = jobs.Sum(j => j.Bytes);

        var results = new List<(ExportTargetViewModel Target, ExportFolderResult Result)>();
        using var cts = new CancellationTokenSource();
        _exportCts = cts;
        ExportProgressValue = 0;
        ExportProgressText = "Подготовка…";
        IsExporting = true;
        try
        {
            await RunBusyAsync("Выгрузка в папки", async () =>
            {
                long before = 0;
                foreach (var (target, videos, bytes) in jobs)
                {
                    if (cts.IsCancellationRequested) break;

                    ExportFolderResult result;
                    if (videos.Count == 0)
                    {
                        result = new ExportFolderResult(target.FolderPath) { FolderError = "для этой папки не выбрано ни одного ролика" };
                    }
                    else
                    {
                        var start = before;
                        var name = target.Name;
                        var progress = new Progress<ExportProgress>(p =>
                        {
                            if (!IsExporting) return; // запоздавший отчёт после окончания выгрузки
                            ExportProgressValue = totalBytes > 0 ? Math.Min(100, (start + p.BytesDone) * 100.0 / totalBytes) : 100;
                            ExportProgressText = $"«{name}»: {p.FileName}";
                        });
                        result = await _session.ExportAsync(target.FolderPath, videos, progress, cts.Token);
                    }

                    target.SetResult(result, DateTime.Now);
                    results.Add((target, result));
                    before += bytes;
                }
            });
        }
        finally
        {
            _exportCts = null;
            IsExporting = false;
            ExportProgressText = string.Empty;
        }

        if (results.Count == 0) return;

        PersistExportConfig(); // время последней выгрузки
        ReportExport(results, cts.IsCancellationRequested);
    }

    [RelayCommand(CanExecute = nameof(CanCancelExport))]
    private void CancelExport()
    {
        _exportCts?.Cancel();
        ExportProgressText = "Останавливаем после текущего файла…";
    }

    private void ReportExport(List<(ExportTargetViewModel Target, ExportFolderResult Result)> results, bool cancelled)
    {
        var ok = results.All(r => r.Result.IsSuccess) && !cancelled;
        var copied = results.Sum(r => r.Result.Copied.Count);

        var sb = new StringBuilder();
        sb.AppendLine(cancelled ? "Выгрузка остановлена." : ok ? "Выгрузка завершена." : "Выгрузка завершена с замечаниями.");
        sb.AppendLine();
        foreach (var (target, r) in results)
        {
            sb.Append($"«{target.Name}» — ");
            if (r.FolderError is not null)
            {
                sb.AppendLine("не выгружено: " + r.FolderError);
                continue;
            }

            var parts = new List<string> { $"скопировано {r.Copied.Count}" };
            if (r.AlreadyThere.Count > 0) parts.Add($"уже были {r.AlreadyThere.Count}");
            if (r.Renamed.Count > 0) parts.Add($"имя было занято, записано с «(2)»: {r.Renamed.Count}");
            if (r.Cancelled) parts.Add("остановлено");
            sb.AppendLine(string.Join(", ", parts));
            foreach (var fail in r.Failed.Take(5))
                sb.AppendLine("    не удалось: " + fail);
            if (r.Failed.Count > 5)
                sb.AppendLine($"    … и ещё {r.Failed.Count - 5}");
        }

        var skipped = ExportTargets.Count(t => !t.IsEnabled);
        if (skipped > 0)
            sb.AppendLine().AppendLine($"Без галочки, не выгружались: {skipped}.");

        if (ok)
        {
            StatusMessage = $"Выгружено в папки: {results.Count}, скопировано файлов: {copied}";
            _dialogs.ShowInfo(sb.ToString().TrimEnd());
        }
        else
        {
            StatusMessage = cancelled ? "Выгрузка остановлена" : "Выгрузка завершена с замечаниями";
            foreach (var (target, r) in results.Where(x => !x.Result.IsSuccess))
                _log.Warning($"Выгрузка в «{r.FolderPath}»: {r.FolderError ?? string.Join("; ", r.Failed)}");
            _dialogs.ShowWarning(sb.ToString().TrimEnd());
        }
    }

    // ---------------------------------------------------------------
    // Загрузка, пересчёт, сохранение списка
    // ---------------------------------------------------------------

    /// <summary>Список папок выгрузки открытой папки каталога (exports.json).</summary>
    private async Task LoadExportConfigAsync()
    {
        ResetExportState();
        try
        {
            _exportConfig = await _session.LoadExportConfigAsync();
        }
        catch (StorageException ex)
        {
            _log.Error("Не удалось прочитать список папок выгрузки", ex);
            _dialogs.ShowWarning(ex.Message);
            _exportConfig = new ExportConfig();
        }

        foreach (var model in _exportConfig.Targets)
            ExportTargets.Add(new ExportTargetViewModel(model, OnExportTargetChanged));

        SelectedExportTarget = ExportTargets.FirstOrDefault();
        RefreshExportTargets();
    }

    private void ResetExportState()
    {
        _exportConfig = new ExportConfig();
        ExportTargets.Clear();
        ExportPickItems.Clear();
        SelectedExportTarget = null;
        ExportSummaryText = string.Empty;
        OnPropertyChanged(nameof(HasExportTargets));
        OnPropertyChanged(nameof(HasNoExportTargets));
    }

    /// <summary>Пересобрать состав всех папок по текущему видеоряду.</summary>
    private void RefreshExportTargets()
    {
        var playlist = MainPlaylistVideos();
        foreach (var target in ExportTargets)
            target.Rebuild(playlist, _session.Catalog, TargetDuration, Tolerance);

        OnPropertyChanged(nameof(HasExportTargets));
        OnPropertyChanged(nameof(HasNoExportTargets));
        UpdateExportSummary();
        RefreshExportPickItems();
        RefreshCommands();
    }

    /// <summary>Правка папки (название, галочки, ролики): обновить сводку и записать exports.json.</summary>
    private void OnExportTargetChanged()
    {
        UpdateExportSummary();
        RefreshExportPickItems();
        RefreshCommands();
        PersistExportConfig();
    }

    private void PersistExportConfig()
    {
        if (!_session.IsOpen) return;
        ExportSaveTask = SaveExportConfigCoreAsync(_exportConfig);
    }

    private async Task SaveExportConfigCoreAsync(ExportConfig config)
    {
        await _exportSaveLock.WaitAsync();
        try
        {
            await _session.SaveExportConfigAsync(config);
        }
        catch (StorageException ex)
        {
            _log.Error("Не удалось сохранить список папок выгрузки", ex);
            _dialogs.ShowError(ex.Message);
        }
        finally
        {
            _exportSaveLock.Release();
        }
    }

    private void UpdateExportSummary()
    {
        ExportSummaryText = ExportTargets.Count == 0
            ? string.Empty
            : $"Папок: {ExportTargets.Count} · отмечено для выгрузки: {ExportTargets.Count(t => t.IsEnabled)}";
    }

    private void RefreshExportPickItems()
    {
        var selected = SelectedExportPick;
        ExportPickItems.Clear();

        if (SelectedExportTarget is { } target)
        {
            var inFolder = target.Items.Select(i => i.Video.Id).ToHashSet();
            var search = ExportPickSearchText.Trim();
            foreach (var row in _allRows.OrderBy(r => r.Group).ThenBy(r => r.Title, StringComparer.CurrentCultureIgnoreCase))
            {
                if (inFolder.Contains(row.Video.Id)) continue;
                if (search.Length > 0 && !row.Title.Contains(search, StringComparison.CurrentCultureIgnoreCase)) continue;
                ExportPickItems.Add(row);
            }
        }

        SelectedExportPick = selected is not null && ExportPickItems.Contains(selected) ? selected : null;
    }

    private List<Video> MainPlaylistVideos() => Slots.Select(s => s.Video).ToList();

    private ExportTargetViewModel? FindExportTarget(string folder)
    {
        var full = NormalizeFolder(folder);
        return ExportTargets.FirstOrDefault(t => string.Equals(NormalizeFolder(t.FolderPath), full, StringComparison.OrdinalIgnoreCase));
    }

    private static string NormalizeFolder(string folder)
    {
        try
        {
            return Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return folder;
        }
    }

    private static long FileLength(string path)
    {
        try
        {
            var info = new FileInfo(path);
            return info.Exists ? info.Length : 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return 0;
        }
    }
}
