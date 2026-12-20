using MFZLib.Services;
using MFZLibCore.Classes.BaseClasses;

namespace MFZLib.Validation;

public static class CatalogValidator
{
    public static List<string> Validate(IEnumerable<Video> catalog)
    {
        var issues = new List<string>();

        foreach (var v in catalog)
        {
            if (v.PriorityGroup is 1 or 2 or 3 && v.EndDate is null)
                issues.Add($"[{v.Title}] группа {v.PriorityGroup}: не задана дата окончания.");

            if (v.EndDate is { } end && end < v.StartDate)
                issues.Add($"[{v.Title}] дата окончания раньше даты начала.");

            if (v.Duration <= TimeSpan.Zero ||
                string.Equals(v.HelperTag, VideoCatalogService.DurationUnknownTag, StringComparison.Ordinal))
                issues.Add($"[{v.Title}] не указана длительность.");
        }

        return issues;
    }
}