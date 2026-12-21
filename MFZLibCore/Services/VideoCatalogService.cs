using System.Text;
using MFZLibCore.Classes;
using MFZLibCore.Classes.BaseClasses;
using MFZLibCore.Interfaces;

namespace MFZLibCore.Services;

/// <summary>
/// Разбор видеофайлов для каталога. Длительность читается
/// </summary>
public class VideoCatalogService : IVideoCatalogService
{
    private const string Mp4Extension = ".mp4";
    // Импорт
    public Task<CatalogImportResult> ImportFilesAsync(IEnumerable<string> filePaths, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(filePaths);

        // Чтение заголовков — работа с диском, поэтому не в потоке интерфейса
        return Task.Run(() => ImportCore(filePaths, ct), ct);
    }

    public Task<CatalogImportResult> ImportFolderAsync(
        string folderPath,
        bool recursive,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folderPath);

        return Task.Run(() =>
        {
            if (!Directory.Exists(folderPath))
            {
                var empty = new CatalogImportResult();
                empty.Missing.Add(folderPath);
                return empty;
            }

            var options = new EnumerationOptions
            {
                RecurseSubdirectories = recursive,
                IgnoreInaccessible = true, // папки без прав доступа пропускаются, а не прерывают импорт
                AttributesToSkip = FileAttributes.Hidden | FileAttributes.System
            };

            return ImportCore(Directory.EnumerateFiles(folderPath, "*", options), ct);
        }, ct);
    }

    public bool IsSupportedFile(string filePath)
        => string.Equals(Path.GetExtension(filePath), Mp4Extension, StringComparison.OrdinalIgnoreCase);

    private CatalogImportResult ImportCore(IEnumerable<string> filePaths, CancellationToken ct)
    {
        var result = new CatalogImportResult();
        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var file in filePaths)
        {
            ct.ThrowIfCancellationRequested();

            if (string.IsNullOrWhiteSpace(file))
                continue;

            string fullPath;
            try
            {
                fullPath = Path.GetFullPath(file);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                result.Missing.Add(file);
                continue;
            }

            if (!seenPaths.Add(fullPath))
                continue;

            if (!IsSupportedFile(fullPath))
            {
                result.Unsupported.Add(fullPath);
                continue;
            }

            if (!File.Exists(fullPath))
            {
                result.Missing.Add(fullPath);
                continue;
            }

            result.Videos.Add(CreateVideo(fullPath));
        }

        return result;
    }

    private static Video CreateVideo(string file)
    {
        // Неизвестная длительность хранится как TimeSpan.Zero. Такой ролик не попадает в автосборку, пока не укажут длительность вручную
        var duration = TryReadMp4Duration(file);
        if (duration is { } d && d <= TimeSpan.Zero)
            duration = null;

        return new Video
        {
            Id = Guid.NewGuid(),
            Title = Path.GetFileNameWithoutExtension(file),
            FilePath = file,
            Duration = duration ?? TimeSpan.Zero,
            StartDate = DateOnly.FromDateTime(DateTime.Today),
            EndDate = null,
            PriorityGroup = 4,
            IsMandatory = false,
            HasBeenShown = false,
            HelperTag = null
        };
    }

    // Чтение длительности
    public TimeSpan? ReadDuration(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return null;

        var duration = TryReadMp4Duration(filePath);
        if (duration is { } d && d <= TimeSpan.Zero)
            return null;

        return duration;
    }

    private static TimeSpan? TryReadMp4Duration(string filePath)
    {
        try
        {
            using var fs = File.OpenRead(filePath);
            using var br = new BinaryReader(fs);

            while (fs.Position + 8 <= fs.Length)
            {
                long boxStart = fs.Position;
                uint size32 = ReadUInt32BE(br);
                string type = ReadFourCC(br);

                if (!TryResolveBoxBounds(fs.Length, boxStart, size32, br, out long headerSize, out long boxEnd))
                    return null;

                if (boxEnd - boxStart < headerSize)
                    return null;

                if (type == "moov")
                {
                    while (fs.Position + 8 <= boxEnd)
                    {
                        long childStart = fs.Position;
                        uint childSize32 = ReadUInt32BE(br);
                        string childType = ReadFourCC(br);

                        if (!TryResolveBoxBounds(boxEnd, childStart, childSize32, br, out long childHeader, out long childEnd))
                            return null;

                        if (childEnd - childStart < childHeader)
                            return null;

                        if (childType == "mvhd")
                        {
                            if (childEnd - fs.Position < 4)
                                return null;

                            byte version = br.ReadByte();
                            br.ReadBytes(3); // флаги

                            uint timescale;
                            double durationSeconds;

                            if (version == 1)
                            {
                                if (childEnd - fs.Position < 28)
                                    return null;

                                br.ReadBytes(16); // creation + modification 
                                timescale = ReadUInt32BE(br);
                                ulong duration = ReadUInt64BE(br);
                                if (timescale == 0 || duration == ulong.MaxValue) return null; // MaxValue — «длительность не задана»
                                durationSeconds = duration / (double)timescale;
                            }
                            else
                            {
                                if (childEnd - fs.Position < 16)
                                    return null;

                                br.ReadBytes(8); // creation + modification 
                                timescale = ReadUInt32BE(br);
                                uint duration = ReadUInt32BE(br);
                                if (timescale == 0 || duration == uint.MaxValue) return null; // MaxValue — «длительность не задана»
                                durationSeconds = duration / (double)timescale;
                            }

                            return TimeSpan.FromSeconds(durationSeconds);
                        }

                        fs.Seek(childEnd, SeekOrigin.Begin);
                    }

                    return null;
                }

                fs.Seek(boxEnd, SeekOrigin.Begin);
            }

            return null;
        }
        catch
        {
            return null;
        }
    }

    private static bool TryResolveBoxBounds(
        long containerEnd,
        long boxStart,
        uint size32,
        BinaryReader br,
        out long headerSize,
        out long boxEnd)
    {
        boxEnd = 0;

        if (size32 == 1)
        {
            ulong size64 = ReadUInt64BE(br);
            headerSize = 16;
            if (size64 < (ulong)headerSize)
                return false;

            long remaining = containerEnd - boxStart;
            boxEnd = size64 > (ulong)remaining ? containerEnd : boxStart + (long)size64;
            return true;
        }

        if (size32 == 0)
        {
            headerSize = 8;
            boxEnd = containerEnd;
            return true;
        }

        headerSize = 8;
        if (size32 < headerSize)
            return false;

        long maxRemaining = containerEnd - boxStart;
        boxEnd = size32 > maxRemaining ? containerEnd : boxStart + size32;
        return true;
    }

    // Чтение
    private static string ReadFourCC(BinaryReader br)
    {
        var b = br.ReadBytes(4);
        if (b.Length < 4) throw new EndOfStreamException();
        return Encoding.ASCII.GetString(b);
    }

    private static uint ReadUInt32BE(BinaryReader br)
    {
        var b = br.ReadBytes(4);
        if (b.Length < 4) throw new EndOfStreamException();
        return ((uint)b[0] << 24) | ((uint)b[1] << 16) | ((uint)b[2] << 8) | b[3];
    }

    private static ulong ReadUInt64BE(BinaryReader br)
    {
        ulong hi = ReadUInt32BE(br);
        ulong lo = ReadUInt32BE(br);
        return (hi << 32) | lo;
    }
}