namespace MFZLibCore.Classes;

/// <summary>
/// Папка выгрузки: сюда копируются ролики текущего видеоряда.
/// Во все папки идёт один ряд, но для каждой его можно немного изменить:
/// не выгружать отдельные ролики ряда и добавить ролики, которые нужны только здесь.
/// Правки хранятся как разница с рядом, поэтому сохраняются, когда ряд меняется.
/// </summary>
public class ExportTarget
{
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Название для списка, например «Экран 1». По умолчанию — имя папки.</summary>
    public string Name { get; set; } = string.Empty;

    public string FolderPath { get; set; } = string.Empty;

    /// <summary>Отмечена для выгрузки (галочка в списке папок).</summary>
    public bool IsEnabled { get; set; } = true;

    /// <summary>Ролики текущего ряда, которые в эту папку не выгружаются.</summary>
    public List<Guid> ExcludedVideoIds { get; set; } = [];

    /// <summary>Ролики только для этой папки: выгружаются после роликов ряда, в этом порядке.</summary>
    public List<Guid> ExtraVideoIds { get; set; } = [];

    /// <summary>Когда в папку выгружали последний раз.</summary>
    public DateTime? LastExportAt { get; set; }
}

/// <summary>Список папок выгрузки (exports.json в папке каталога).</summary>
public class ExportConfig
{
    public List<ExportTarget> Targets { get; set; } = [];
}

/// <summary>Ход выгрузки в одну папку: сколько байт уже скопировано.</summary>
public sealed record ExportProgress(string FileName, long BytesDone, long BytesTotal);

/// <summary>Итог выгрузки в одну папку.</summary>
public sealed class ExportFolderResult
{
    public ExportFolderResult(string folderPath)
    {
        FolderPath = folderPath;
    }

    public string FolderPath { get; }

    /// <summary>Записанные файлы (имена в папке).</summary>
    public List<string> Copied { get; } = [];

    /// <summary>Такой файл уже лежал в папке — повторно не копировался.</summary>
    public List<string> AlreadyThere { get; } = [];

    /// <summary>Имя было занято другим файлом — записан под именем с «(2)», «(3)»…</summary>
    public List<string> Renamed { get; } = [];

    /// <summary>Не удалось записать: «Название: причина».</summary>
    public List<string> Failed { get; } = [];

    /// <summary>Папка недоступна или на диске не хватает места — ничего не копировалось.</summary>
    public string? FolderError { get; set; }

    public bool Cancelled { get; set; }

    public bool IsSuccess => FolderError is null && Failed.Count == 0 && !Cancelled;
}
