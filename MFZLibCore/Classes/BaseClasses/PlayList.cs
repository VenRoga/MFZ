namespace MFZLibCore.Classes.BaseClasses
{
    /// <summary>
    /// представлеение видеоряда
    /// </summary>
    public class PlayList
    {
        public Guid Id { get; set; } = Guid.NewGuid(); // уникальный идентификатор плейлиста
        public DateOnly ShowDate { get; set; } // дата показа плейлиста
        public TimeSpan TargetDuration { get; set; } = TimeSpan.FromMinutes(15); //сколько вообще надо минут
        public TimeSpan AllowedDeviation { get; set; } = TimeSpan.FromSeconds(30); //сколько можно отклониться от целевой длительности

        public List<PlayListSlot> Slots { get; set; } = []; //список слотов плейлиста, каждый слот содержит видео и его источник

        public List<string> Warnings { get; set; } = []; // список предупреждений, которые могут возникнуть при построении плейлиста (например, если не удалось найти видеофайл)

        public TimeSpan TotalDuration => TimeSpan.FromTicks(Slots.Sum(s => s.Video.Duration.Ticks)); // общая длительность всех видео в плейлисте
        public TimeSpan Deviation => TotalDuration - TargetDuration; // отклонение от целевой длительности (может быть отрицательным, если плейлист короче целевой длительности)

        public bool IsWithinTolerance => Deviation.Duration() <= AllowedDeviation; // проверка, находится ли отклонение в пределах допустимого диапазона

        public void Reindex()
        {
            for (int i = 0; i < Slots.Count; i++)
                Slots[i].Order = i + 1;
        }
    }
}
