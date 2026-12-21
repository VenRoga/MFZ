using System.Text.Json.Serialization;

namespace MFZLibCore.Classes.BaseClasses
{
    /// <summary>
    /// Карточка видео в каталоге (catalog.json). В ТЗ — VideoItem.
    /// </summary>
    public class Video
    {
        public Guid Id { get; set; } = Guid.NewGuid(); // уникальный идентификатор видео
        public string Title { get; set; } = string.Empty; // отображаемое название
        public string FilePath { get; set; } = string.Empty; // полный путь к файлу на диске
        public TimeSpan Duration { get; set; } // длительность; TimeSpan.Zero — длительность не известна

        public DateOnly StartDate { get; set; } // с какого числа показывать
        public DateOnly? EndDate { get; set; } // по какое число; обязательна для групп 1–3, для группы 4 может быть пустой

        public int PriorityGroup { get; set; } = 4; // 1, 2, 3 или 4 (1 — самая высокая)

        public bool IsMandatory { get; set; } // «100% включить в видеоряд»

        public bool HasBeenShown { get; set; } // «показывался»: ставится автоматически при формировании и сохранении ряда

        public string? HelperTag { get; set; } // вспомогательная пометка/комментарий для фильтрации и ручной проверки

        /// <summary>Длительность известна (больше нуля). Не сохраняется в JSON.</summary>
        [JsonIgnore]
        public bool HasKnownDuration => Duration > TimeSpan.Zero;

        public bool IsActiveOn(DateOnly date)
        {
            if (date < StartDate)
                return false;

            if (EndDate is { } end && date > end)
                return false;

            return true;
        }

        public bool HasValidDatesForGroup()
        {
            if (PriorityGroup is 1 or 2 or 3 && EndDate is null)
                return false;

            return EndDate is null || EndDate.Value >= StartDate;
        }
    }
}
