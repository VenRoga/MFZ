using CommunityToolkit.Mvvm.ComponentModel;
using MFZ.Helpers;
using MFZLib.Enums;
using MFZLibCore.Classes;
using MFZLibCore.Classes.BaseClasses;

namespace MFZ.ViewModels;

/// <summary>Позиция видеоряда в конструкторе.</summary>
public sealed class SlotViewModel : ObservableObject, ITimelineSegment
{
    public SlotViewModel(PlayListSlot slot)
    {
        Slot = slot ?? throw new ArgumentNullException(nameof(slot));
    }

    public PlayListSlot Slot { get; }
    public Video Video => Slot.Video;

    public int Order => Slot.Order;
    public string Title => Video.Title;
    public TimeSpan Duration => Video.Duration;
    public string DurationText => Video.HasKnownDuration ? TimeFormat.Duration(Video.Duration) : "—";
    public int Group => Video.PriorityGroup;

    /// <summary>Вторая строка: «Группа 2 · показ до 31.12.2026».</summary>
    public string SubtitleText => $"Группа {Video.PriorityGroup} · " + (Video.EndDate is { } end
        ? $"показ до {TimeFormat.Date(end)}"
        : "без даты окончания");

    public bool IsMandatory => Video.IsMandatory;
    public bool IsManual => Slot.Source == SlotSourceEnum.ManualAdded;

    public string SourceText => Slot.Source switch
    {
        SlotSourceEnum.Mandatory => "обязательный",
        SlotSourceEnum.Group1 => "группа 1",
        SlotSourceEnum.Group2 => "группа 2",
        SlotSourceEnum.Group3 => "группа 3",
        SlotSourceEnum.Group4 => "добор",
        SlotSourceEnum.ManualAdded => "вручную",
        _ => string.Empty
    };

    /// <summary>Бейджи по ТЗ: 100% в ряд, Показывался, Вручную, вспомогательная пометка.</summary>
    public IReadOnlyList<string> Badges
    {
        get
        {
            var badges = new List<string>();
            if (Video.IsMandatory) badges.Add("100% в ряд");
            if (Video.HasBeenShown) badges.Add("Показывался");
            if (IsManual) badges.Add("Вручную");
            if (!string.IsNullOrWhiteSpace(Video.HelperTag)) badges.Add(Video.HelperTag!);
            return badges;
        }
    }

    public string ToolTipText => $"{Title}{Environment.NewLine}{Video.FilePath}{Environment.NewLine}Источник: {SourceText}";

    public void Refresh() => OnPropertyChanged(string.Empty);
}
