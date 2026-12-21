using System.Globalization;
using System.Text;
using MFZLibCore.Classes;
using MFZLibCore.Classes.BaseClasses;

namespace MFZLibCore.Services;

/// <summary>
/// Выгрузка видеоряда в папки: копии роликов с номерами по порядку показа (01_Название.mp4, 02_…).
/// Файлы в папке не удаляются и не перезаписываются: такой же файл пропускается,
/// а если имя занято другим файлом — новый записывается как «01_Название (2).mp4».
/// </summary>
public sealed class PlaylistExportService
{
    private const int BufferSize = 1 << 20; // 1 МБ
    private const int MaxTitleLength = 100;
    private static readonly char[] WindowsInvalidChars = ['<', '>', ':', '"', '/', '\\', '|', '?', '*'];

    /// <summary>Состав ряда для папки: ролики ряда без исключённых, затем ролики только для этой папки.</summary>
    public static List<Video> Compose(ExportTarget target, IReadOnlyList<Video> playlist, IEnumerable<Video> catalog)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(playlist);
        ArgumentNullException.ThrowIfNull(catalog);

        var excluded = target.ExcludedVideoIds.ToHashSet();
        var result = playlist.Where(v => !excluded.Contains(v.Id)).ToList();
        var present = result.Select(v => v.Id).ToHashSet();

        var byId = new Dictionary<Guid, Video>();
        foreach (var v in catalog)
            byId.TryAdd(v.Id, v);

        foreach (var id in target.ExtraVideoIds)
        {
            // Ролика нет в каталоге (убран) — пропускаем; повтор не выгружаем дважды
            if (byId.TryGetValue(id, out var video) && present.Add(id))
                result.Add(video);
        }

        return result;
    }

    /// <summary>Имя файла в папке: номер задаёт порядок показа — «01_Название.mp4».</summary>
    public static string FileNameFor(int position, int count, Video video)
    {
        ArgumentNullException.ThrowIfNull(video);

        var digits = Math.Max(2, Math.Max(count, position).ToString(CultureInfo.InvariantCulture).Length);
        var title = string.IsNullOrWhiteSpace(video.Title)
            ? Path.GetFileNameWithoutExtension(video.FilePath)
            : video.Title;

        var extension = Path.GetExtension(video.FilePath);
        if (string.IsNullOrWhiteSpace(extension)) extension = ".mp4";

        return $"{position.ToString("D" + digits, CultureInfo.InvariantCulture)}_{Sanitize(title)}{extension.ToLowerInvariant()}";
    }

    /// <summary>
    /// Скопировать ролики в папку. Ошибка одного файла не останавливает остальные.
    /// При отмене недокопированный файл удаляется, уже записанные остаются.
    /// </summary>
    public async Task<ExportFolderResult> ExportAsync(
        string folderPath,
        IReadOnlyList<Video> videos,
        IProgress<ExportProgress>? progress = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folderPath);
        ArgumentNullException.ThrowIfNull(videos);

        var result = new ExportFolderResult(folderPath);
        if (!Directory.Exists(folderPath))
        {
            result.FolderError = "папка не найдена или недоступна (отключён диск или нет сети)";
            return result;
        }

        var plan = videos
            .Select((video, i) => (Video: video, Name: FileNameFor(i + 1, videos.Count, video), Length: LengthOf(video.FilePath)))
            .ToList();
        var total = plan.Sum(p => p.Length ?? 0);

        // Хватит ли места: считаем только то, чего в папке ещё нет
        var needed = plan
            .Where(p => p.Length is { } len && !SameFileExists(Path.Combine(folderPath, p.Name), len))
            .Sum(p => p.Length!.Value);
        if (FreeSpace(folderPath) is { } free && free < needed)
        {
            result.FolderError = $"не хватает места на диске: нужно {Size(needed)}, свободно {Size(free)}";
            return result;
        }

        long done = 0;
        foreach (var (video, name, length) in plan)
        {
            if (ct.IsCancellationRequested)
            {
                result.Cancelled = true;
                break;
            }

            if (length is null)
            {
                result.Failed.Add($"{video.Title}: исходный файл не найден ({video.FilePath})");
                continue;
            }

            var destination = Path.Combine(folderPath, name);
            if (File.Exists(destination))
            {
                if (SameFileExists(destination, length.Value))
                {
                    result.AlreadyThere.Add(name);
                    done += length.Value;
                    progress?.Report(new ExportProgress(name, done, total));
                    continue;
                }

                destination = FreeName(destination);
            }

            try
            {
                var start = done;
                await CopyAsync(video.FilePath, destination,
                    copied => progress?.Report(new ExportProgress(Path.GetFileName(destination), start + copied, total)), ct);

                done += length.Value;
                result.Copied.Add(Path.GetFileName(destination));
                if (!string.Equals(Path.GetFileName(destination), name, StringComparison.Ordinal))
                    result.Renamed.Add(Path.GetFileName(destination));
            }
            catch (OperationCanceledException)
            {
                result.Cancelled = true;
                break;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                result.Failed.Add($"{video.Title}: {ex.Message}");
            }
        }

        return result;
    }

    // ---------------------------------------------------------------
    // Вспомогательное
    // ---------------------------------------------------------------

    /// <summary>Копирование через временный файл: в папке не остаётся недописанных роликов.</summary>
    private static async Task CopyAsync(string source, string destination, Action<long> onProgress, CancellationToken ct)
    {
        var temp = $"{destination}.{Guid.NewGuid():N}.part";
        try
        {
            await using (var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize,
                             FileOptions.Asynchronous | FileOptions.SequentialScan))
            await using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, BufferSize,
                             FileOptions.Asynchronous))
            {
                var buffer = new byte[BufferSize];
                long copied = 0;
                int read;
                while ((read = await input.ReadAsync(buffer, ct)) > 0)
                {
                    await output.WriteAsync(buffer.AsMemory(0, read), ct);
                    copied += read;
                    onProgress(copied);
                }

                await output.FlushAsync(ct);
            }

            // Без перезаписи: если файл с таким именем появился за это время — ошибка, а не потеря чужого файла
            File.Move(temp, destination, overwrite: false);
        }
        catch
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch { /* временный файл не критичен */ }
            throw;
        }
    }

    private static long? LengthOf(string path)
    {
        try
        {
            var info = new FileInfo(path);
            return info.Exists ? info.Length : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    private static bool SameFileExists(string path, long length)
    {
        try
        {
            var info = new FileInfo(path);
            return info.Exists && info.Length == length;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>«01_Новости.mp4» → «01_Новости (2).mp4», «(3)»… — первое свободное имя.</summary>
    private static string FreeName(string path)
    {
        var dir = Path.GetDirectoryName(path) ?? string.Empty;
        var name = Path.GetFileNameWithoutExtension(path);
        var ext = Path.GetExtension(path);
        for (var i = 2; ; i++)
        {
            var candidate = Path.Combine(dir, $"{name} ({i}){ext}");
            if (!File.Exists(candidate)) return candidate;
        }
    }

    private static long? FreeSpace(string folderPath)
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(folderPath));
            if (string.IsNullOrEmpty(root) || root.StartsWith(@"\\", StringComparison.Ordinal))
                return null; // сетевая папка: свободное место так не узнать

            return new DriveInfo(root).AvailableFreeSpace;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    private static string Sanitize(string title)
    {
        var invalid = Path.GetInvalidFileNameChars().Concat(WindowsInvalidChars).ToHashSet();
        var sb = new StringBuilder(title.Length);
        foreach (var c in title.Trim())
            sb.Append(invalid.Contains(c) || char.IsControl(c) ? '_' : c);

        var clean = sb.ToString().Trim().TrimEnd('.', ' ');
        if (clean.Length > MaxTitleLength)
            clean = clean[..MaxTitleLength].TrimEnd('.', ' ');

        return clean.Length == 0 ? "video" : clean;
    }

    private static string Size(long bytes)
    {
        var ru = CultureInfo.GetCultureInfo("ru-RU");
        return bytes >= 1L << 30
            ? (bytes / (double)(1L << 30)).ToString("0.0", ru) + " ГБ"
            : (bytes / (double)(1L << 20)).ToString("0", ru) + " МБ";
    }
}
