using System.Globalization;

namespace MFZ.Helpers;

/// <summary>
/// Отображение и ввод длительности и дат в интерфейсе.
/// Длительность вводится как «м:сс», «ч:мм:сс» или числом секунд.
/// </summary>
public static class TimeFormat
{
    /// <summary>«1:05», «14:58», «1:02:03». Округление до целых секунд.</summary>
    public static string Duration(TimeSpan t)
    {
        var rounded = RoundToSeconds(t.Duration());
        return rounded.TotalHours >= 1
            ? rounded.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture)
            : rounded.ToString(@"m\:ss", CultureInfo.InvariantCulture);
    }

    /// <summary>Со знаком: «+0:12», «−0:45», «0:00».</summary>
    public static string Signed(TimeSpan t)
    {
        var rounded = RoundToSeconds(t);
        if (rounded == TimeSpan.Zero) return "0:00";
        return (rounded < TimeSpan.Zero ? "−" : "+") + Duration(rounded);
    }

    public static string Date(DateOnly d) => d.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);

    public static string DateWithDay(DateOnly d)
        => d.ToString("dd.MM.yyyy, ddd", CultureInfo.GetCultureInfo("ru-RU"));

    /// <summary>«Понедельник, 21 декабря 2026».</summary>
    public static string LongDate(DateOnly d)
    {
        var text = d.ToString("dddd, d MMMM yyyy", CultureInfo.GetCultureInfo("ru-RU"));
        return text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];
    }

    /// <summary>
    /// Разбор длительности: «90» (секунды), «1:30», «01:30», «1:02:03», «1:30,5».
    /// </summary>
    public static bool TryParse(string? text, out TimeSpan value)
    {
        value = TimeSpan.Zero;
        if (string.IsNullOrWhiteSpace(text)) return false;

        var parts = text.Trim().Split(':');
        if (parts.Length > 3) return false;

        // Секунды могут быть дробными: «30,5» или «30.5»
        if (!double.TryParse(parts[^1].Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var seconds))
            return false;

        int minutes = 0, hours = 0;
        if (parts.Length >= 2 && !int.TryParse(parts[^2], NumberStyles.None, CultureInfo.InvariantCulture, out minutes))
            return false;
        if (parts.Length == 3 && !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out hours))
            return false;

        if (parts.Length >= 2 && seconds >= 60) return false; // «1:75» — ошибка ввода
        if (parts.Length == 3 && minutes >= 60) return false;

        var totalSeconds = hours * 3600.0 + minutes * 60.0 + seconds;
        if (totalSeconds > TimeSpan.MaxValue.TotalSeconds / 2) return false;

        value = TimeSpan.FromSeconds(totalSeconds);
        return true;
    }

    private static TimeSpan RoundToSeconds(TimeSpan t)
        => TimeSpan.FromSeconds(Math.Round(t.TotalSeconds, MidpointRounding.AwayFromZero));
}
