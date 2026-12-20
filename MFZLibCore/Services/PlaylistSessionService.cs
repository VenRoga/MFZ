using MFZLib.Rules;
using MFZLibCore.Classes.BaseClasses;
using MFZLibCore.Interfaces;

namespace MFZLibCore.Services;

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

    public async Task<(Settings Settings, List<Video> Catalog)> LoadFolderSessionAsync(
        string directoryPath,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directoryPath);

        var settings = await _storage.LoadSettingsAsync(ct);
        var catalog = await _storage.LoadCatalogAsync(directoryPath, ct);
        return (settings, catalog);
    }

    public async Task<List<Video>> ImportAndSaveCatalogAsync(
        string directoryPath,
        IEnumerable<string> filePaths,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directoryPath);

        var existing = await _storage.LoadCatalogAsync(directoryPath, ct);
        var knownPaths = existing
            .Select(v => Path.GetFullPath(v.FilePath))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var imported = await _catalogService.ImportFilesAsync(filePaths, ct);
        foreach (var video in imported)
        {
            if (knownPaths.Add(Path.GetFullPath(video.FilePath)))
                existing.Add(video);
        }

        await _storage.SaveCatalogAsync(directoryPath, existing, ct);
        return existing;
    }

    public PlayList BuildForDate(
        DateOnly showDate,
        IReadOnlyCollection<Video> catalog,
        Settings settings)
        => _builderService.BuildPlaylist(showDate, catalog, settings);

    public PlayList Refill(
        PlayList currentPlaylist,
        IReadOnlyCollection<Video> catalog,
        Settings settings)
        => _builderService.RefillRemaining(currentPlaylist, catalog, settings);

    public async Task CommitPlaylistAsync(
        string directoryPath,
        PlayList playlist,
        List<Video> catalog,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directoryPath);
        ArgumentNullException.ThrowIfNull(playlist);
        ArgumentNullException.ThrowIfNull(catalog);

        playlist.Reindex();
        _builderService.MarkVideosAsShown(playlist, catalog);

        await _storage.SavePlaylistAsync(directoryPath, playlist, ct);
        await _storage.SaveCatalogAsync(directoryPath, catalog, ct);
    }
}