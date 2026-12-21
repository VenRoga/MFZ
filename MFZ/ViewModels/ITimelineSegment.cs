namespace MFZ.ViewModels;

/// <summary>Сегмент шкалы видеоряда (TimelineBarControl).</summary>
public interface ITimelineSegment
{
    string Title { get; }
    TimeSpan Duration { get; }
    int Group { get; }
    bool IsMandatory { get; }
}
