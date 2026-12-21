using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Unicode;
using MFZLib.Rules;
using MFZLibCore.Classes;
using MFZLibCore.Classes.BaseClasses;
using MFZLibCore.Exceptions;
using MFZLibCore.Interfaces;

namespace MFZLibCore.Services;

/// <summary>
/// Хранение данных в JSON-файлах:
///   &lt;папка каталога&gt;\catalog.json        — каталог роликов (+ catalog.json.bak — предыдущая версия);
///   &lt;папка каталога&gt;\current.json        — текущий видеоряд (+ current.json.bak);
///   &lt;папка каталога&gt;\exports.json        — папки выгрузки и правки ряда для каждой папки (+ exports.json.bak);
///   &lt;папка каталога&gt;\playlists\*.json    — архив: копия ряда при каждом сохранении
///                                          (ГГГГММДД_ччммсс_идентификатор.json);
///   %AppData%\MFZ\settings.json          — настройки.
/// Запись атомарная: сначала во временный файл, затем замена.
/// </summary>
public class JsonMetaDataStorage : IMetaDataStorage
{
    public const string CatalogFile = "catalog.json";
    public const string CurrentPlaylistFile = "current.json";
    public const string ExportFile = "exports.json";
    public const string SettingsFile = "settings.json";
    public const string PlaylistsFolder = "playlists";
    public const string BackupSuffix = ".bak";

    /// <summary>Метка, которой старая версия программы помечала ролики без длительности. Убирается при загрузке.</summary>
    private const string LegacyDurationUnknownTag = "duration-unknown";

    private readonly string _settingsDirectory;

    private readonly JsonSerializerOptions _options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        // Кириллица пишется как есть, а не \u041A... — файлы можно читать и проверять глазами
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
        Converters = { new JsonStringEnumConverter() }
    };

    /// <param name="settingsDirectory">Папка для settings.json. По умолчанию %AppData%\MFZ.</param>
    public JsonMetaDataStorage(string? settingsDirectory = null)
    {
        _settingsDirectory = string.IsNullOrWhiteSpace(settingsDirectory)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MFZ")
            : settingsDirectory;
    }

    // ---------------------------------------------------------------
    // Каталог
    // ---------------------------------------------------------------
    public async Task<List<Video>> LoadCatalogAsync(string directoryPath, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directoryPath);

        var path = Path.Combine(directoryPath, CatalogFile);
        if (!File.Exists(path)) return [];

        List<Video?>? items;
        try
        {
            await using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            items = await JsonSerializer.DeserializeAsync<List<Video?>>(fs, _options, ct);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            var brokenCopy = KeepBrokenCopy(path);
            var backup = path + BackupSuffix;
            throw new StorageException(
                $"Файл каталога повреждён и не может быть прочитан:\n{path}\n\n" +
                $"Ошибка: {ex.Message}" +
                (brokenCopy is null ? string.Empty : $"\n\nКопия повреждённого файла: {brokenCopy}"),
                path, ex)
            {
                BrokenCopyPath = brokenCopy,
                BackupFilePath = File.Exists(backup) ? backup : null
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new StorageException($"Не удалось открыть файл каталога:\n{path}\n\n{ex.Message}", path, ex);
        }

        return NormalizeCatalog(items);
    }

    public async Task SaveCatalogAsync(string directoryPath, IEnumerable<Video> items, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directoryPath);
        ArgumentNullException.ThrowIfNull(items);

        var path = Path.Combine(directoryPath, CatalogFile);
        await AtomicWriteAsync(path, items.ToList(), keepBackup: true, ct);
    }

    public bool RestoreCatalogBackup(string directoryPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directoryPath);

        var path = Path.Combine(directoryPath, CatalogFile);
        var backup = path + BackupSuffix;
        if (!File.Exists(backup)) return false;

        try
        {
            if (File.Exists(path))
                KeepBrokenCopy(path);

            File.Copy(backup, path, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new StorageException($"Не удалось восстановить каталог из резервной копии:\n{backup}\n\n{ex.Message}", path, ex);
        }
    }

    // ---------------------------------------------------------------
    // Настройки
    // ---------------------------------------------------------------
    public async Task<Settings> LoadSettingsAsync(CancellationToken ct = default)
    {
        var path = Path.Combine(_settingsDirectory, SettingsFile);
        if (!File.Exists(path)) return new Settings();

        try
        {
            await using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            var settings = await JsonSerializer.DeserializeAsync<Settings>(fs, _options, ct) ?? new Settings();
            settings.Normalize();
            return settings;
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            var brokenCopy = KeepBrokenCopy(path);
            throw new StorageException(
                $"Файл настроек повреждён, будут использованы настройки по умолчанию.\n{path}" +
                (brokenCopy is null ? string.Empty : $"\nКопия повреждённого файла: {brokenCopy}"),
                path, ex)
            { BrokenCopyPath = brokenCopy };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new StorageException($"Не удалось прочитать файл настроек:\n{path}\n\n{ex.Message}", path, ex);
        }
    }

    public async Task SaveSettingsAsync(Settings settings, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var path = Path.Combine(_settingsDirectory, SettingsFile);
        await AtomicWriteAsync(path, settings, keepBackup: false, ct);
    }

    // ---------------------------------------------------------------
    // Текущий видеоряд
    // ---------------------------------------------------------------
    public async Task<PlayList?> LoadCurrentPlaylistAsync(string directoryPath, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directoryPath);

        var path = Path.Combine(directoryPath, CurrentPlaylistFile);
        if (!File.Exists(path)) return null;

        try
        {
            await using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            var playlist = await JsonSerializer.DeserializeAsync<PlayList>(fs, _options, ct);
            if (playlist is null) return null;
            NormalizePlaylist(playlist);
            return playlist;
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            var brokenCopy = KeepBrokenCopy(path);
            throw new StorageException(
                $"Файл текущего видеоряда повреждён:\n{path}\n\nБудет начат пустой ряд. Прежний состав можно вернуть из архива." +
                (brokenCopy is null ? string.Empty : $"\n\nКопия повреждённого файла: {brokenCopy}"),
                path, ex)
            { BrokenCopyPath = brokenCopy };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new StorageException($"Не удалось открыть файл текущего видеоряда:\n{path}\n\n{ex.Message}", path, ex);
        }
    }

    public async Task<string> SaveCurrentPlaylistAsync(string directoryPath, PlayList playlist, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directoryPath);
        ArgumentNullException.ThrowIfNull(playlist);

        await AtomicWriteAsync(Path.Combine(directoryPath, CurrentPlaylistFile), playlist, keepBackup: true, ct);

        // Копия в архив: у каждой копии свой идентификатор, поэтому они не затирают друг друга
        var savedAt = playlist.SavedAt ?? DateTime.Now;
        var snapshot = new PlayList
        {
            Id = Guid.NewGuid(),
            ShowDate = playlist.ShowDate,
            TargetDuration = playlist.TargetDuration,
            AllowedDeviation = playlist.AllowedDeviation,
            Slots = playlist.Slots,
            Warnings = playlist.Warnings,
            SavedAt = savedAt
        };
        var archivePath = Path.Combine(directoryPath, PlaylistsFolder, $"{savedAt:yyyyMMdd_HHmmss}_{snapshot.Id:N}.json");
        await AtomicWriteAsync(archivePath, snapshot, keepBackup: false, ct);
        return archivePath;
    }

    // ---------------------------------------------------------------
    // Папки выгрузки
    // ---------------------------------------------------------------
    public async Task<ExportConfig> LoadExportConfigAsync(string directoryPath, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directoryPath);

        var path = Path.Combine(directoryPath, ExportFile);
        if (!File.Exists(path)) return new ExportConfig();

        try
        {
            await using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            var config = await JsonSerializer.DeserializeAsync<ExportConfig>(fs, _options, ct) ?? new ExportConfig();
            config.Targets ??= [];
            config.Targets.RemoveAll(t => t is null || string.IsNullOrWhiteSpace(t.FolderPath));
            foreach (var t in config.Targets)
            {
                t.Name ??= string.Empty;
                t.ExcludedVideoIds ??= [];
                t.ExtraVideoIds ??= [];
                if (string.IsNullOrWhiteSpace(t.Name))
                    t.Name = FolderName(t.FolderPath);
            }
            return config;
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            var brokenCopy = KeepBrokenCopy(path);
            var backup = path + BackupSuffix;
            throw new StorageException(
                $"Файл со списком папок выгрузки повреждён:\n{path}\n\nПапки нужно будет добавить заново." +
                (brokenCopy is null ? string.Empty : $"\n\nКопия повреждённого файла: {brokenCopy}"),
                path, ex)
            {
                BrokenCopyPath = brokenCopy,
                BackupFilePath = File.Exists(backup) ? backup : null
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new StorageException($"Не удалось открыть список папок выгрузки:\n{path}\n\n{ex.Message}", path, ex);
        }
    }

    public async Task SaveExportConfigAsync(string directoryPath, ExportConfig config, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directoryPath);
        ArgumentNullException.ThrowIfNull(config);

        await AtomicWriteAsync(Path.Combine(directoryPath, ExportFile), config, keepBackup: true, ct);
    }

    // ---------------------------------------------------------------
    // Архив рядов
    // ---------------------------------------------------------------
    public async Task<string> SavePlaylistAsync(string directoryPath, PlayList playlist, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directoryPath);
        ArgumentNullException.ThrowIfNull(playlist);

        var playlistsDir = Path.Combine(directoryPath, PlaylistsFolder);
        var fileName = $"{playlist.ShowDate:yyyyMMdd}_{playlist.Id:N}.json";
        var path = Path.Combine(playlistsDir, fileName);

        await AtomicWriteAsync(path, playlist, keepBackup: false, ct);

        // Если у ряда сменилась дата, старый файл с тем же идентификатором — дубль: удаляем
        try
        {
            foreach (var old in Directory.GetFiles(playlistsDir, $"*_{playlist.Id:N}.json"))
            {
                if (!string.Equals(Path.GetFullPath(old), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase))
                    File.Delete(old);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Не критично: ряд сохранён, останется только старый дубль
        }

        return path;
    }

    public async Task<PlaylistArchive> LoadPlaylistsAsync(
        string directoryPath,
        DateOnly? showDate = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directoryPath);

        var archive = new PlaylistArchive();
        var playlistsDir = Path.Combine(directoryPath, PlaylistsFolder);
        if (!Directory.Exists(playlistsDir)) return archive;

        var pattern = showDate is { } d ? $"{d:yyyyMMdd}_*.json" : "*.json";
        string[] files;
        try
        {
            files = Directory.GetFiles(playlistsDir, pattern);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new StorageException($"Не удалось прочитать папку архива:\n{playlistsDir}\n\n{ex.Message}", playlistsDir, ex);
        }

        foreach (var file in files)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                await using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
                var pl = await JsonSerializer.DeserializeAsync<PlayList>(fs, _options, ct);
                if (pl is null)
                {
                    archive.BrokenFiles.Add(file);
                    continue;
                }

                NormalizePlaylist(pl);
                archive.Entries.Add(new PlaylistArchiveEntry(pl, file));
            }
            catch (Exception ex) when (ex is JsonException or NotSupportedException or IOException or UnauthorizedAccessException)
            {
                // Повреждённый или занятый файл не мешает загрузке остальных рядов
                archive.BrokenFiles.Add(file);
            }
        }

        archive.Entries.Sort((a, b) => b.Playlist.ShowDate.CompareTo(a.Playlist.ShowDate));
        return archive;
    }

    // ---------------------------------------------------------------
    // Вспомогательное
    // ---------------------------------------------------------------
    private static List<Video> NormalizeCatalog(List<Video?>? items)
    {
        var result = new List<Video>();
        if (items is null) return result;

        foreach (var v in items)
        {
            if (v is null) continue; // пустые элементы после ручной правки файла

            v.FilePath ??= string.Empty;
            v.Title ??= string.Empty;
            if (string.IsNullOrWhiteSpace(v.Title) && !string.IsNullOrWhiteSpace(v.FilePath))
                v.Title = Path.GetFileNameWithoutExtension(v.FilePath);

            if (string.Equals(v.HelperTag, LegacyDurationUnknownTag, StringComparison.Ordinal))
                v.HelperTag = null; // признак «длительность неизвестна» теперь — Duration == 0

            if (v.Duration < TimeSpan.Zero)
                v.Duration = TimeSpan.Zero;

            result.Add(v);
        }

        return result;
    }

    private static void NormalizePlaylist(PlayList pl)
    {
        pl.Slots ??= [];
        pl.Slots.RemoveAll(s => s is null || s.Video is null);
        pl.Warnings ??= [];
        foreach (var s in pl.Slots)
        {
            s.Video.Title ??= string.Empty;
            s.Video.FilePath ??= string.Empty;
        }
        pl.Reindex();
    }

    /// <summary>Имя папки из пути (C:\\Экраны\\Экран 1 → «Экран 1»).</summary>
    public static string FolderName(string folderPath)
    {
        var trimmed = folderPath.TrimEnd('\\', '/');
        var cut = trimmed.LastIndexOfAny(['\\', '/']);
        var name = cut >= 0 ? trimmed[(cut + 1)..] : trimmed;
        return name.Length > 0 ? name : folderPath;
    }

    /// <summary>Откладывает копию повреждённого файла рядом с ним. Возвращает путь копии или null.</summary>
    private static string? KeepBrokenCopy(string path)
    {
        try
        {
            var copy = $"{path}.broken-{DateTime.Now:yyyyMMdd-HHmmss}";
            File.Copy(path, copy, overwrite: true);
            return copy;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private async Task AtomicWriteAsync<T>(string path, T value, bool keepBackup, CancellationToken ct)
    {
        var tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            await using (var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                await JsonSerializer.SerializeAsync(fs, value, _options, ct);
                await fs.FlushAsync(ct);
                fs.Flush(flushToDisk: true);
            }

            if (keepBackup && File.Exists(path))
            {
                // Предыдущая версия файла — на случай ошибки оператора или сбоя
                try { File.Copy(path, path + BackupSuffix, overwrite: true); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* без копии, но данные сохраняем */ }
            }

            File.Move(tmp, path, overwrite: true);
        }
        catch (Exception ex)
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { /* временный файл не критичен */ }

            if (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
                throw new StorageException($"Не удалось сохранить файл:\n{path}\n\n{ex.Message}", path, ex);

            throw;
        }
    }
}
