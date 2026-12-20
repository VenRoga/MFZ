using System.Text.Json;
using System.Text.Json.Serialization;
using MFZLib.Rules;
using MFZLibCore.Classes.BaseClasses;
using MFZLibCore.Interfaces;

namespace MFZLibCore.Services;

public class JsonMetaDataStorage : IMetaDataStorage
{
    private const string CatalogFile = "catalog.json";
    private const string SettingsFile = "settings.json";
    private const string PlaylistsFolder = "playlists";

    private readonly JsonSerializerOptions _options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() }
    };

    public async Task<List<Video>> LoadCatalogAsync(string directoryPath, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directoryPath);

        var path = Path.Combine(directoryPath, CatalogFile);
        if (!File.Exists(path)) return [];

        await using var fs = File.OpenRead(path);
        return await JsonSerializer.DeserializeAsync<List<Video>>(fs, _options, ct)
               ?? [];
    }

    public async Task SaveCatalogAsync(string directoryPath, IEnumerable<Video> items, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directoryPath);

        var path = Path.Combine(directoryPath, CatalogFile);
        await AtomicWriteAsync(path, items.ToList(), ct);
    }

    public async Task<Settings> LoadSettingsAsync(CancellationToken ct = default)
    {
        var path = Path.Combine(DefaultSettingsDir(), SettingsFile);
        if (!File.Exists(path)) return new Settings();

        await using var fs = File.OpenRead(path);
        return await JsonSerializer.DeserializeAsync<Settings>(fs, _options, ct) ?? new Settings();
    }

    public async Task SaveSettingsAsync(Settings settings, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var path = Path.Combine(DefaultSettingsDir(), SettingsFile);
        await AtomicWriteAsync(path, settings, ct);
    }

    public async Task SavePlaylistAsync(string directoryPath, PlayList playlist, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directoryPath);
        ArgumentNullException.ThrowIfNull(playlist);

        var playlistsDir = Path.Combine(directoryPath, PlaylistsFolder);
        Directory.CreateDirectory(playlistsDir);

        var fileName = $"{playlist.ShowDate:yyyyMMdd}_{playlist.Id:N}.json";
        await AtomicWriteAsync(Path.Combine(playlistsDir, fileName), playlist, ct);
    }

    public async Task<List<PlayList>> LoadPlaylistsAsync(
        string directoryPath,
        DateOnly? showDate = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directoryPath);

        var result = new List<PlayList>();
        var playlistsDir = Path.Combine(directoryPath, PlaylistsFolder);
        if (!Directory.Exists(playlistsDir)) return result;

        var pattern = showDate is { } d ? $"{d:yyyyMMdd}_*.json" : "*.json";
        foreach (var file in Directory.GetFiles(playlistsDir, pattern))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                await using var fs = File.OpenRead(file);
                var pl = await JsonSerializer.DeserializeAsync<PlayList>(fs, _options, ct);
                if (pl is not null) result.Add(pl);
            }
            catch (JsonException)
            {
                // Битый JSON пропускаем, чтобы не ломать загрузку остальных рядов
            }
            catch (IOException)
            {
                // Файл временно занят или недоступен
            }
        }

        return result.OrderByDescending(p => p.ShowDate).ToList();
    }

    private static string DefaultSettingsDir()
    {
        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MFZ");
        Directory.CreateDirectory(dir);
        return dir;
    }

    private async Task AtomicWriteAsync<T>(string path, T value, CancellationToken ct)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        var tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await using (var fs = File.Create(tmp))
                await JsonSerializer.SerializeAsync(fs, value, _options, ct);

            File.Move(tmp, path, overwrite: true);
        }
        catch
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
            throw;
        }
    }
}