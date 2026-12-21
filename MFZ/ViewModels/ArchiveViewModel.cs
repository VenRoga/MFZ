using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MFZ.Helpers;
using MFZ.Services;
using MFZLib.Enums;
using MFZLibCore.Classes;
using MFZLibCore.Classes.BaseClasses;
using MFZLibCore.Exceptions;
using MFZLibCore.Services;

namespace MFZ.ViewModels;

/// <summary>Строка архива: одно сохранение текущего видеоряда.</summary>
public sealed class ArchiveItemViewModel
{
    public ArchiveItemViewModel(PlaylistArchiveEntry entry)
    {
        Playlist = entry.Playlist;
        FilePath = entry.FilePath;
    }

    public PlayList Playlist { get; }
    public string FilePath { get; }

    /// <summary>«Сохранён 21.12.2026, пн, в 02:30».</summary>
    public string TitleText => Playlist.SavedAt is { } at
        ? $"{TimeFormat.DateWithDay(DateOnly.FromDateTime(at))}, {at:HH:mm}"
        : TimeFormat.DateWithDay(Playlist.ShowDate);

    public int Count => Playlist.Slots.Count;
    public string TotalText => TimeFormat.Duration(Playlist.TotalDuration);
    public DurationStatusEnum Status => Playlist.Status;

    public string StatusText => Playlist.Status switch
    {
        DurationStatusEnum.Underrun => $"Не хватает {TimeFormat.Duration(Playlist.LowerBound - Playlist.TotalDuration)}",
        DurationStatusEnum.Overrun => $"Длиннее на {TimeFormat.Duration(Playlist.TotalDuration - Playlist.UpperBound)}",
        _ => "В норме"
    };

    public int WarningsCount => Playlist.Warnings.Count;

    public string SummaryText => $"{RuText.Videos(Count)} · {TotalText}"
                                 + (WarningsCount > 0 ? $" · замечаний: {WarningsCount}" : string.Empty);

    /// <summary>Названия роликов через запятую — чтобы узнать нужную версию.</summary>
    public string TitlesText => string.Join(", ", Playlist.Slots.Select(s => s.Video.Title));
}

/// <summary>
/// Раздел «Архив»: каждое сохранение текущего видеоряда. Любую версию можно снова сделать текущей.
/// </summary>
public sealed partial class ArchiveViewModel : ObservableObject
{
    private readonly PlaylistSessionService _session;
    private readonly IShellService _shell;
    private readonly IDialogService _dialogs;
    private readonly ILogService _log;

    public ArchiveViewModel(PlaylistSessionService session, IShellService shell, IDialogService dialogs, ILogService log)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _shell = shell ?? throw new ArgumentNullException(nameof(shell));
        _dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
        _log = log ?? throw new ArgumentNullException(nameof(log));
    }

    /// <summary>Пользователь выбрал версию, чтобы сделать её текущим видеорядом.</summary>
    public event Action<PlayList>? RestoreRequested;

    public ObservableCollection<ArchiveItemViewModel> Items { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RestoreCommand))]
    [NotifyCanExecuteChangedFor(nameof(RevealCommand))]
    private ArchiveItemViewModel? _selectedItem;

    [ObservableProperty]
    private DateTime? _filterDate;

    [ObservableProperty]
    private string _summaryText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBrokenFiles))]
    private string _brokenFilesText = string.Empty;

    public bool HasBrokenFiles => BrokenFilesText.Length > 0;
    public bool IsEmpty => Items.Count == 0;

    partial void OnFilterDateChanged(DateTime? value) => _ = LoadAsync();

    [RelayCommand]
    public async Task LoadAsync()
    {
        if (!_session.IsOpen) return;

        try
        {
            var date = FilterDate is { } d ? DateOnly.FromDateTime(d) : (DateOnly?)null;
            var archive = await _session.LoadArchiveAsync(date);

            Items.Clear();
            foreach (var entry in archive.Entries.OrderByDescending(e => e.Playlist.SavedAt ?? e.Playlist.ShowDate.ToDateTime(TimeOnly.MinValue)))
                Items.Add(new ArchiveItemViewModel(entry));
            OnPropertyChanged(nameof(IsEmpty));

            SummaryText = Items.Count == 0
                ? (date is null ? "Сохранённых версий пока нет. Они появляются при каждом сохранении видеоряда."
                                : $"За {TimeFormat.Date(date.Value)} сохранений нет.")
                : $"Сохранений: {Items.Count}. Любую версию можно сделать текущим видеорядом.";

            BrokenFilesText = archive.BrokenFiles.Count == 0
                ? string.Empty
                : $"Не удалось прочитать файлов: {archive.BrokenFiles.Count} — "
                  + string.Join(", ", archive.BrokenFiles.Select(Path.GetFileName));

            if (archive.BrokenFiles.Count > 0)
                _log.Warning($"Архив: не прочитаны файлы {string.Join("; ", archive.BrokenFiles)}");
        }
        catch (StorageException ex)
        {
            _log.Error("Не удалось загрузить архив", ex);
            SummaryText = "Архив не загружен.";
            _dialogs.ShowError(ex.Message);
        }
    }

    private bool HasSelection() => SelectedItem is not null;

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void Restore()
    {
        if (SelectedItem is not null)
            RestoreRequested?.Invoke(SelectedItem.Playlist);
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void Reveal()
    {
        if (SelectedItem is null) return;
        try
        {
            _shell.RevealInExplorer(SelectedItem.FilePath);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            _log.Error($"Не удалось открыть проводник для «{SelectedItem.FilePath}»", ex);
            _dialogs.ShowError($"Не удалось открыть проводник.\n\n{ex.Message}");
        }
    }

    [RelayCommand]
    private void ShowAll() => FilterDate = null;
}
