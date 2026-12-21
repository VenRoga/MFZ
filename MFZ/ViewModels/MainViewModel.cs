using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MFZ.Services;
using MFZLibCore.Classes.BaseClasses;
using MFZLibCore.Exceptions;
using MFZLibCore.Services;

namespace MFZ.ViewModels;

/// <summary>Пункт выпадающего списка фильтра.</summary>
public sealed record FilterOption(int Value, string Text);

/// <summary>Разделы бокового меню.</summary>
public enum AppPage
{
    Playlist,
    Catalog,
    Archive,
    Export,
    Settings
}

/// <summary>
/// Главное окно: боковое меню и разделы. Текущий видеоряд — MainViewModel.Playlist.cs,
/// каталог — MainViewModel.Catalog.cs, выгрузка в папки — MainViewModel.Export.cs,
/// общее состояние и обработка ошибок — этот файл.
/// </summary>
public sealed partial class MainViewModel : ObservableObject
{
    private readonly PlaylistSessionService _session;
    private readonly IDialogService _dialogs;
    private readonly IWindowService _windows;
    private readonly IShellService _shell;
    private readonly ILogService _log;

    public MainViewModel(
        PlaylistSessionService session,
        IDialogService dialogs,
        IWindowService windows,
        IShellService shell,
        ILogService log,
        ArchiveViewModel archivePage,
        SettingsViewModel settingsPage)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
        _windows = windows ?? throw new ArgumentNullException(nameof(windows));
        _shell = shell ?? throw new ArgumentNullException(nameof(shell));
        _log = log ?? throw new ArgumentNullException(nameof(log));

        Editor = new VideoEditorViewModel(session, dialogs, log);
        Editor.Applied += OnVideoEdited;

        ArchivePage = archivePage ?? throw new ArgumentNullException(nameof(archivePage));
        ArchivePage.RestoreRequested += OnRestoreFromArchive;

        SettingsPage = settingsPage ?? throw new ArgumentNullException(nameof(settingsPage));
        SettingsPage.Saved += OnSettingsSaved;

        GroupFilterOptions =
        [
            new(0, "Все"), new(1, "1"), new(2, "2"), new(3, "3"), new(4, "4")
        ];
        ShownFilterOptions =
        [
            new(0, "Все"), new(1, "Показывался"), new(2, "Не показывался")
        ];

        UpdatePlaylistSummary();
    }

    /// <summary>Карточка выбранного ролика в разделе «Каталог».</summary>
    public VideoEditorViewModel Editor { get; }

    public ArchiveViewModel ArchivePage { get; }
    public SettingsViewModel SettingsPage { get; }

    [ObservableProperty]
    private string _statusMessage = "Готово";

    [ObservableProperty]
    private bool _isBusy;

    partial void OnIsBusyChanged(bool value) => RefreshCommands();

    // ---------------------------------------------------------------
    // Боковое меню
    // ---------------------------------------------------------------
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPlaylistPage))]
    [NotifyPropertyChangedFor(nameof(IsCatalogPage))]
    [NotifyPropertyChangedFor(nameof(IsArchivePage))]
    [NotifyPropertyChangedFor(nameof(IsExportPage))]
    [NotifyPropertyChangedFor(nameof(IsSettingsPage))]
    private AppPage _currentPage = AppPage.Playlist;

    public bool IsPlaylistPage => CurrentPage == AppPage.Playlist;
    public bool IsCatalogPage => CurrentPage == AppPage.Catalog;
    public bool IsArchivePage => CurrentPage == AppPage.Archive;
    public bool IsExportPage => CurrentPage == AppPage.Export;
    public bool IsSettingsPage => CurrentPage == AppPage.Settings;

    [RelayCommand]
    private void ShowPlaylistPage() => Navigate(AppPage.Playlist);

    [RelayCommand(CanExecute = nameof(CanUseCatalog))]
    private void ShowCatalogPage() => Navigate(AppPage.Catalog);

    [RelayCommand(CanExecute = nameof(CanUseCatalog))]
    private void ShowArchivePage() => Navigate(AppPage.Archive);

    [RelayCommand(CanExecute = nameof(CanUseCatalog))]
    private void ShowExportPage() => Navigate(AppPage.Export);

    [RelayCommand]
    private void ShowSettingsPage() => Navigate(AppPage.Settings);

    private void Navigate(AppPage page)
    {
        if (page == CurrentPage) return;

        // Уходим из каталога с несохранённой карточкой — спросить
        if (CurrentPage == AppPage.Catalog && Editor.IsDirty)
        {
            if (!_dialogs.Confirm($"В карточке «{Editor.Title}» есть несохранённые изменения.\nПерейти без их сохранения?"))
                return;
            Editor.Load(Editor.Video);
        }

        CurrentPage = page;

        if (page == AppPage.Archive)
            _ = ArchivePage.LoadAsync();
        else if (page == AppPage.Settings)
            SettingsPage.Reload();
        else if (page == AppPage.Playlist)
            Recalc();
        else if (page == AppPage.Export)
            RefreshExportTargets(); // состав папок — по текущему видеоряду
    }

    // ---------------------------------------------------------------
    // Запуск и закрытие
    // ---------------------------------------------------------------

    /// <summary>Запуск: настройки и последняя открытая папка каталога.</summary>
    public async Task InitializeAsync()
    {
        var warning = await _session.LoadSettingsAsync();
        if (warning is not null)
        {
            _log.Warning(warning);
            _dialogs.ShowWarning(warning);
        }

        SettingsPage.Reload();
        UpdatePlaylistSummary();

        var last = _session.Settings.ActiveDirectory;
        if (string.IsNullOrWhiteSpace(last))
        {
            StatusMessage = "Выберите папку каталога, чтобы начать";
            return;
        }

        if (!Directory.Exists(last))
        {
            StatusMessage = $"Папка каталога из прошлого сеанса не найдена: {last}";
            _log.Warning(StatusMessage);
            return;
        }

        await RunBusyAsync("Открытие каталога", () => OpenFolderCoreAsync(last));
    }

    /// <summary>Можно ли закрыть окно: нет ли несохранённых данных и незавершённых операций.</summary>
    public bool ConfirmClose()
    {
        if (IsBusy)
        {
            _dialogs.ShowWarning("Идёт загрузка или сохранение данных. Дождитесь окончания операции.");
            return false;
        }

        if (!ConfirmDiscardEditor("Закрыть программу без их сохранения?"))
            return false;

        if (HasUnsavedChanges
            && !_dialogs.Confirm("Изменения видеоряда не сохранены. Закрыть программу без сохранения?"))
            return false;

        return true;
    }

    private bool ConfirmDiscardEditor(string question)
        => !Editor.IsDirty
           || _dialogs.Confirm($"В карточке «{Editor.Title}» есть несохранённые изменения.\n{question}");

    // ---------------------------------------------------------------
    // Архив и настройки
    // ---------------------------------------------------------------
    private void OnRestoreFromArchive(PlayList restored)
    {
        if (HasUnsavedChanges
            && !_dialogs.Confirm("Текущий видеоряд не сохранён. Заменить его рядом из архива?"))
            return;

        var missing = _session.AttachToCatalog(restored);
        restored.Id = _playlist?.Id ?? Guid.NewGuid();
        restored.SavedAt = _playlist?.SavedAt;
        restored.ShowDate = PlaylistSessionService.Today;
        var expired = _session.RemoveExpired(restored);

        SetPlaylist(restored, hasUnsavedChanges: true, keepBuildNotes: false);
        ShowExpiredNotice(expired);
        CurrentPage = AppPage.Playlist;
        StatusMessage = "Ряд из архива стал текущим. Сохраните, чтобы закрепить.";

        if (missing.Count > 0)
            _dialogs.ShowWarning("Этих роликов больше нет в каталоге, в ряду остались их сохранённые копии:\n" + Names(missing));
    }

    private void OnSettingsSaved()
    {
        var settings = _session.Settings;
        if (_playlist is not null
            && (_playlist.TargetDuration != settings.TargetDuration || _playlist.AllowedDeviation != settings.AllowedDeviation))
        {
            _playlist.TargetDuration = settings.TargetDuration;
            _playlist.AllowedDeviation = settings.AllowedDeviation;
            MarkPlaylistChanged();
        }
        else
        {
            Recalc();
        }

        StatusMessage = "Настройки сохранены";
    }

    // ---------------------------------------------------------------
    // Общее
    // ---------------------------------------------------------------

    /// <summary>
    /// Выполнить операцию с индикацией занятости. Ошибки показываются пользователю и пишутся в журнал ошибок,
    /// программа продолжает работу.
    /// </summary>
    private async Task RunBusyAsync(string operation, Func<Task> action)
    {
        if (IsBusy) return;

        IsBusy = true;
        StatusMessage = operation + "…";
        try
        {
            await action();
        }
        catch (StorageException ex)
        {
            _log.Error(operation, ex);
            _dialogs.ShowError(ex.Message);
            StatusMessage = $"Ошибка: {operation}";
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "Операция отменена";
        }
        catch (Exception ex)
        {
            _log.Error(operation, ex);
            _dialogs.ShowError(
                $"Не удалось выполнить операцию «{operation}».\n\n{ex.Message}\n\n" +
                $"Подробности записаны в журнал ошибок:\n{_log.LogDirectory}");
            StatusMessage = $"Ошибка: {operation}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void RefreshCommands()
    {
        ShowCatalogPageCommand.NotifyCanExecuteChanged();
        ShowArchivePageCommand.NotifyCanExecuteChanged();
        ShowExportPageCommand.NotifyCanExecuteChanged();
        OpenFolderCommand.NotifyCanExecuteChanged();
        AddFilesCommand.NotifyCanExecuteChanged();
        AddFolderCommand.NotifyCanExecuteChanged();
        RevealInExplorerCommand.NotifyCanExecuteChanged();
        RemoveFromCatalogCommand.NotifyCanExecuteChanged();
        AddCatalogSelectionToPlaylistCommand.NotifyCanExecuteChanged();
        SaveCommand.NotifyCanExecuteChanged();
        RebuildCommand.NotifyCanExecuteChanged();
        RefillCommand.NotifyCanExecuteChanged();
        ToggleAddPanelCommand.NotifyCanExecuteChanged();
        AddSelectedToPlaylistCommand.NotifyCanExecuteChanged();
        LoadNewVideoCommand.NotifyCanExecuteChanged();
        RemoveSlotCommand.NotifyCanExecuteChanged();
        MoveUpCommand.NotifyCanExecuteChanged();
        MoveDownCommand.NotifyCanExecuteChanged();
        AddExportFolderCommand.NotifyCanExecuteChanged();
        RemoveExportFolderCommand.NotifyCanExecuteChanged();
        ChangeExportFolderCommand.NotifyCanExecuteChanged();
        OpenExportFolderCommand.NotifyCanExecuteChanged();
        ResetExportTargetCommand.NotifyCanExecuteChanged();
        AddExportPickCommand.NotifyCanExecuteChanged();
        ExportToFoldersCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Список названий для сообщений: не больше max строк.</summary>
    private static string Names(IEnumerable<string?> names, int max = 10)
    {
        var list = names.Where(n => !string.IsNullOrWhiteSpace(n)).ToList();
        var text = string.Join(Environment.NewLine, list.Take(max).Select(n => "  • " + n));
        if (list.Count > max)
            text += Environment.NewLine + $"  … и ещё {list.Count - max}";
        return text;
    }
}
