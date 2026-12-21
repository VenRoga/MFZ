using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using MFZ.Helpers;
using MFZLibCore.Classes.BaseClasses;
using MFZLibCore.Validation;

namespace MFZ.ViewModels;

/// <summary>
/// Строка каталога. Обёртка над карточкой Video для отображения; данные меняются через редактор.
/// </summary>
public sealed class VideoRowViewModel : ObservableObject
{
    private bool _fileMissing;

    public VideoRowViewModel(Video video)
    {
        Video = video ?? throw new ArgumentNullException(nameof(video));
        Refresh(recheckFile: true);
    }

    public Video Video { get; }

    public string Title => Video.Title;
    public string DurationText => Video.HasKnownDuration ? TimeFormat.Duration(Video.Duration) : "не указана";
    public int Group => Video.PriorityGroup;
    public string StartText => TimeFormat.Date(Video.StartDate);
    public string EndText => Video.EndDate is { } end ? TimeFormat.Date(end) : "—";
    public bool IsMandatory => Video.IsMandatory;
    public string MandatoryText => Video.IsMandatory ? "да" : string.Empty;
    public bool HasBeenShown => Video.HasBeenShown;
    public string ShownText => Video.HasBeenShown ? "да" : string.Empty;
    public string HelperTag => Video.HelperTag ?? string.Empty;
    public string FilePath => Video.FilePath;

    /// <summary>«с 01.12.2026 по 31.12.2026» или «с 01.12.2026, без окончания».</summary>
    public string PeriodText => Video.EndDate is { } end
        ? $"{TimeFormat.Date(Video.StartDate)} – {TimeFormat.Date(end)}"
        : $"с {TimeFormat.Date(Video.StartDate)}, без окончания";

    /// <summary>Вторая строка: «Группа 2 · 01.12.2026 – 31.12.2026».</summary>
    public string SubtitleText => $"Группа {Video.PriorityGroup} · {PeriodText}";

    /// <summary>Отметки строки: 100% в ряд, показывался, пометка.</summary>
    public IReadOnlyList<string> Badges
    {
        get
        {
            var badges = new List<string>();
            if (Video.IsMandatory) badges.Add("100% в ряд");
            if (Video.HasBeenShown) badges.Add("Показывался");
            if (!string.IsNullOrWhiteSpace(Video.HelperTag)) badges.Add(Video.HelperTag!);
            return badges;
        }
    }

    /// <summary>Замечания по карточке (по одному на строку) или пустая строка.</summary>
    public string IssuesText { get; private set; } = string.Empty;

    public bool HasIssues => IssuesText.Length > 0;

    public bool IsActiveOn(DateOnly date) => Video.IsActiveOn(date);

    /// <summary>
    /// Обновить отображение после изменения карточки.
    /// Наличие файла на диске проверяется только по запросу: на сетевых дисках это медленно.
    /// </summary>
    public void Refresh(bool recheckFile = false)
    {
        if (recheckFile)
            _fileMissing = !string.IsNullOrWhiteSpace(Video.FilePath) && !File.Exists(Video.FilePath);

        var issues = CatalogValidator.ValidateVideo(Video, checkFileExists: false);
        if (_fileMissing)
            issues.Add("файл не найден на диске");

        IssuesText = string.Join(Environment.NewLine, issues.Select(i => "• " + i));
        OnPropertyChanged(string.Empty); // обновить все привязки строки
    }
}
