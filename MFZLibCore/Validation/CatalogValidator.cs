using MFZLibCore.Classes.BaseClasses;

namespace MFZLibCore.Validation;

/// <summary>
/// проверяет видео на правильность
/// </summary>
public static class CatalogValidator
{
    public static List<string> ValidateVideo(Video v, bool checkFileExists = false)
    {
        ArgumentNullException.ThrowIfNull(v);
        var issues = new List<string>();

        if (string.IsNullOrWhiteSpace(v.Title))
            issues.Add("не задано название");

        if (v.PriorityGroup is < 1 or > 4)
            issues.Add($"недопустимая группа {v.PriorityGroup} (допустимо 1–4)");

        if (v.PriorityGroup is 1 or 2 or 3 && v.EndDate is null)
            issues.Add($"группа {v.PriorityGroup}: не задана дата окончания показа");

        if (v.EndDate is { } end && end < v.StartDate)
            issues.Add("дата окончания раньше даты начала");

        if (!v.HasKnownDuration)
            issues.Add("не указана длительность");

        if (string.IsNullOrWhiteSpace(v.FilePath))
            issues.Add("не указан файл");
        else if (checkFileExists && !File.Exists(v.FilePath))
            issues.Add("файл не найден на диске");

        return issues;
    }

    public static List<string> Validate(IEnumerable<Video> catalog, bool checkFileExists = false)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        var issues = new List<string>();
        var ids = new HashSet<Guid>();
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var v in catalog)
        {
            foreach (var issue in ValidateVideo(v, checkFileExists))
                issues.Add($"[{v.Title}] {issue}.");

            if (!ids.Add(v.Id))
                issues.Add($"[{v.Title}] повторяющийся идентификатор {v.Id}.");

            if (!string.IsNullOrWhiteSpace(v.FilePath) && !paths.Add(v.FilePath))
                issues.Add($"[{v.Title}] файл уже есть в каталоге под другой карточкой.");
        }

        return issues;
    }
}
