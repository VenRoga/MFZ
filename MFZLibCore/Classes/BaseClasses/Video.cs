namespace MFZLibCore.Classes.BaseClasses
{
    /// <summary>
    /// класс предтавления видео в JSON
    /// </summary>
    public class Video
    {
        public Guid Id { get; set; } = Guid.NewGuid(); // уникальный идентификатор видео
        public string Title { get; set; }
        public string FilePath { get; set; }
        public TimeSpan Duration { get; set; } // длительность видео

        public DateOnly StartDate { get; set; }
        public DateOnly? EndDate { get; set; }

        public int PriorityGroup { get; set; } // 1,2,3,4 - приоритетная группа видео (1 - самая высокая, 4 - самая низкая)

        public bool IsMandatory { get; set; } // если true, то видео обязательно должно быть включено в плейлист, если false - видео может быть включено в плейлист, но не обязательно

        public bool IsShown { get; set; } // если true, то видео уже было показано в плейлисте, если false - видео еще не было показано в плейлисте

        public string? HelperTag { get; set; } // вспомогательный тег для поиска видео по определенным критериям (например, по теме, жанру, автору и т.д.)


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
