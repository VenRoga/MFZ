using MFZLib.Rules;
using MFZLibCore.Classes;
using MFZLibCore.Classes.BaseClasses;
using MFZLibCore.Exceptions;
using MFZLibCore.Interfaces;

namespace MFZLibCore.Services;

/// <summary>
/// Рабочая сессия: открытая папка каталога, каталог в памяти и настройки.
/// Единая точка, через которую интерфейс работает с данными; каталог в памяти —
/// единственный источник правды, на диск он пишется после каждого изменения.
/// </summary>
public sealed class PlaylistSessionService
{
    private readonly IMetaDataStorage _storage;
    private readonly IVideoCatalogService _catalogService;
    private readonly IPlaylistBuilderService _builderService;

    public PlaylistSessionService(
        IMetaDataStorage storage,
        IVideoCatalogService catalogService,
        IPlaylistBuilderService builderService)
    {
        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        _catalogService = catalogService ?? throw new ArgumentNullException(nameof(catalogService));
        _builderService = builderService ?? throw new ArgumentNullException(nameof(builderService));
    }

    /// <summary>Открытая папка каталога (где лежит catalog.json) или null.</summary>
    public string? DirectoryPath { get; private set; }

    public bool IsOpen => DirectoryPath is not null;

    public Settings Settings { get; private set; } = new();

    /// <summary>Каталог открытой папки. Объекты Video общие для каталога и текущего ряда.</summary>
    public List<Video> Catalog { get; } = [];

    /// <summary>Дата, на которую проверяется текущий ряд, — сегодня.</summary>
    public static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);

    // ---------------------------------------------------------------
    // Настройки
    // ---------------------------------------------------------------

    /// <summary>Загрузить настройки. Возвращает текст предупреждения, если пришлось взять значения по умолчанию.</summary>
    public async Task<string?> LoadSettingsAsync(CancellationToken ct = default)
    {
        try
        {
            Settings = await _storage.LoadSettingsAsync(ct);
            return null;
        }
        catch (StorageException ex)
        {
            Settings = new Settings();
            return ex.Message;
        }
    }

    public async Task SaveSettingsAsync(Settings settings, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var errors = settings.Validate();
        if (errors.Count > 0)
            throw new ArgumentException(string.Join(Environment.NewLine, errors), nameof(settings));

        var copy = settings.Clone();
        copy.ActiveDirectory = DirectoryPath ?? Settings.ActiveDirectory;
        await _storage.SaveSettingsAsync(copy, ct);
        Settings = copy;
    }

    // ---------------------------------------------------------------
    // Папка каталога
    // ---------------------------------------------------------------
    public async Task OpenFolderAsync(string directoryPath, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directoryPath);

        var fullPath = Path.GetFullPath(directoryPath);
        if (!Directory.Exists(fullPath))
            throw new StorageException($"Папка каталога не найдена:\n{fullPath}", fullPath);

        var catalog = await _storage.LoadCatalogAsync(fullPath, ct); // при повреждении — StorageException

        DirectoryPath = fullPath;
        Catalog.Clear();
        Catalog.AddRange(catalog);

        // Запоминаем папку, чтобы открыть её при следующем запуске. Это удобство, а не данные:
        // если записать не удалось, работа продолжается
        if (!string.Equals(Settings.ActiveDirectory, fullPath, StringComparison.OrdinalIgnoreCase))
        {
            Settings.ActiveDirectory = fullPath;
            try { await _storage.SaveSettingsAsync(Settings, ct); }
            catch (StorageException) { }
        }
    }

    /// <summary>Подставить catalog.json.bak вместо повреждённого catalog.json.</summary>
    public bool RestoreCatalogBackup(string directoryPath) => _storage.RestoreCatalogBackup(directoryPath);

    // Каталог
    public async Task<ImportReport> ImportFilesAsync(IEnumerable<string> filePaths, CancellationToken ct = default)
    {
        RequireOpen();
        var parsed = await _catalogService.ImportFilesAsync(filePaths, ct);
        return await MergeAsync(parsed, ct);
    }

    public async Task<ImportReport> ImportFolderAsync(string folderPath, bool recursive, CancellationToken ct = default)
    {
        RequireOpen();
        var parsed = await _catalogService.ImportFolderAsync(folderPath, recursive, ct);
        return await MergeAsync(parsed, ct);
    }

    public Task SaveCatalogAsync(CancellationToken ct = default)
        => _storage.SaveCatalogAsync(RequireOpen(), Catalog, ct);

    public async Task RemoveVideosAsync(IReadOnlyCollection<Video> videos, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(videos);
        RequireOpen();

        var before = Catalog.ToList();
        var ids = videos.Select(v => v.Id).ToHashSet();
        Catalog.RemoveAll(v => ids.Contains(v.Id));

        try
        {
            await SaveCatalogAsync(ct);
        }
        catch
        {
            Catalog.Clear();
            Catalog.AddRange(before); 
            throw;
        }
    }

    public TimeSpan? ReadDuration(string filePath) => _catalogService.ReadDuration(filePath);

    public bool IsSupportedFile(string filePath) => _catalogService.IsSupportedFile(filePath);

    // Видеоряд
    public async Task<PlayList> BuildForDateAsync(DateOnly showDate, CancellationToken ct = default)
    {
        RequireOpen();
        var playlist = _builderService.BuildPlaylist(showDate, Catalog, Settings);
        _builderService.MarkVideosAsShown(playlist, Catalog);
        await SaveCatalogAsync(ct);
        return playlist;
    }

    public async Task<PlayList> RefillAsync(PlayList currentPlaylist, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(currentPlaylist);
        RequireOpen();

        var playlist = _builderService.RefillRemaining(currentPlaylist, Catalog, Settings);
        _builderService.MarkVideosAsShown(playlist, Catalog);
        await SaveCatalogAsync(ct);
        return playlist;
    }

    public List<string> Analyze(PlayList playlist) => _builderService.Analyze(playlist, Catalog);

    // Текущий видеоряд
    public async Task<PlayList> LoadCurrentPlaylistAsync(CancellationToken ct = default)
    {
        var dir = RequireOpen();
        var playlist = await _storage.LoadCurrentPlaylistAsync(dir, ct) ?? NewEmptyPlaylist();
        AttachToCatalog(playlist);
        playlist.ShowDate = Today;
        return playlist;
    }

    public PlayList NewEmptyPlaylist() => new()
    {
        ShowDate = Today,
        TargetDuration = Settings.TargetDuration,
        AllowedDeviation = Settings.AllowedDeviation
    };

    // Сохранить текущий ряд
    public async Task<string> SaveCurrentPlaylistAsync(PlayList playlist, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(playlist);
        var dir = RequireOpen();

        playlist.ShowDate = Today;
        playlist.Reindex();
        _builderService.MarkVideosAsShown(playlist, Catalog);
        playlist.Warnings = _builderService.Analyze(playlist, Catalog);
        playlist.SavedAt = DateTime.Now;

        var archivePath = await _storage.SaveCurrentPlaylistAsync(dir, playlist, ct);
        await SaveCatalogAsync(ct);
        return archivePath;
    }

    public List<PlayListSlot> RemoveExpired(PlayList playlist) => _builderService.RemoveExpired(playlist, Today);

    public List<PlayListSlot> SuggestRemovals(PlayList playlist, Video incoming)
        => _builderService.SuggestRemovals(playlist, incoming, Settings);

    public Task<PlaylistArchive> LoadArchiveAsync(DateOnly? showDate = null, CancellationToken ct = default)
        => _storage.LoadPlaylistsAsync(RequireOpen(), showDate, ct);


    // Выгрузка в папки
    private readonly PlaylistExportService _exporter = new();

    public Task<ExportConfig> LoadExportConfigAsync(CancellationToken ct = default)
        => _storage.LoadExportConfigAsync(RequireOpen(), ct);

    public Task SaveExportConfigAsync(ExportConfig config, CancellationToken ct = default)
        => _storage.SaveExportConfigAsync(RequireOpen(), config, ct);

    /// <summary>Состав ряда для папки выгрузки (с её правками).</summary>
    public List<Video> ComposeForExport(ExportTarget target, IReadOnlyList<Video> playlist)
        => PlaylistExportService.Compose(target, playlist, Catalog);

    /// <summary>Скопировать ролики в папку с номерами по порядку. Файлы в папке не удаляются.</summary>
    public Task<ExportFolderResult> ExportAsync(
        string folderPath, IReadOnlyList<Video> videos, IProgress<ExportProgress>? progress = null, CancellationToken ct = default)
        => _exporter.ExportAsync(folderPath, videos, progress, ct);

    /// <summary>
    /// Ряд из архива хранит копии карточек. Перед редактированием позиции привязываются
    /// к карточкам каталога (по Id), чтобы правки карточек и отметки «показывался» шли в каталог.
    /// Возвращает названия роликов, которых в каталоге уже нет (они остаются копиями).
    /// </summary>
    public List<string> AttachToCatalog(PlayList playlist)
    {
        ArgumentNullException.ThrowIfNull(playlist);

        var byId = new Dictionary<Guid, Video>();
        foreach (var v in Catalog)
            byId.TryAdd(v.Id, v);

        var missing = new List<string>();
        foreach (var slot in playlist.Slots)
        {
            if (byId.TryGetValue(slot.Video.Id, out var live))
                slot.Video = live;
            else
                missing.Add(slot.Video.Title);
        }

        return missing;
    }

    private string RequireOpen()
        => DirectoryPath ?? throw new InvalidOperationException("Папка каталога не открыта.");

    private async Task<ImportReport> MergeAsync(CatalogImportResult parsed, CancellationToken ct)
    {
        var report = new ImportReport();
        report.Unsupported.AddRange(parsed.Unsupported);
        report.Missing.AddRange(parsed.Missing);

        var knownPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var v in Catalog)
            knownPaths.Add(SafeFullPath(v.FilePath));

        foreach (var video in parsed.Videos)
        {
            if (knownPaths.Add(SafeFullPath(video.FilePath)))
                report.Added.Add(video);
            else
                report.AlreadyInCatalog.Add(video.FilePath);
        }

        if (report.Added.Count == 0)
            return report;

        Catalog.AddRange(report.Added);
        try
        {
            await SaveCatalogAsync(ct);
        }
        catch
        {
            var addedIds = report.Added.Select(v => v.Id).ToHashSet();
            Catalog.RemoveAll(v => addedIds.Contains(v.Id)); // На диск не записалось — откатываем
            throw;
        }

        return report;
    }

    private static string SafeFullPath(string path)
    {
        try { return Path.GetFullPath(path); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return path; }
    }
}
