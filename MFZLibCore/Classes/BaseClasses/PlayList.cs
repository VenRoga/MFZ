using System.Text.Json.Serialization;
using MFZLib.Enums;
using MFZLib.Rules;

namespace MFZLibCore.Classes.BaseClasses
{
    /// <summary>
    /// Видеоряд на дату показа (файл в папке playlists).
    /// </summary>
    public class PlayList
    {
        public Guid Id { get; set; } = Guid.NewGuid(); // уникальный идентификатор ряда
        public DateOnly ShowDate { get; set; } // дата, на которую проверяется ряд (для текущего ряда — сегодня)
        public TimeSpan TargetDuration { get; set; } = Settings.DefaultTargetDuration; // целевая длительность
        public TimeSpan AllowedDeviation { get; set; } = Settings.DefaultAllowedDeviation; // допуск ±

        public List<PlayListSlot> Slots { get; set; } = []; // ролики ряда по порядку

        public List<string> Warnings { get; set; } = []; // предупреждения на момент формирования/сохранения

        public DateTime? SavedAt { get; set; } // когда ряд сохранён (местное время)

        // Вычисляемые свойства в JSON не пишутся: они пересчитываются из Slots

        [JsonIgnore]
        public TimeSpan TotalDuration => TimeSpan.FromTicks(Slots.Sum(s => s.Video.Duration.Ticks));

        [JsonIgnore]
        public TimeSpan Deviation => TotalDuration - TargetDuration; // < 0 — ряд короче цели

        [JsonIgnore]
        public TimeSpan LowerBound => TargetDuration - AllowedDeviation;

        [JsonIgnore]
        public TimeSpan UpperBound => TargetDuration + AllowedDeviation;

        [JsonIgnore]
        public bool IsWithinTolerance => Deviation.Duration() <= AllowedDeviation;

        [JsonIgnore]
        public DurationStatusEnum Status =>
            TotalDuration > UpperBound ? DurationStatusEnum.Overrun
            : TotalDuration < LowerBound ? DurationStatusEnum.Underrun
            : DurationStatusEnum.Normal;

        public void Reindex()
        {
            for (int i = 0; i < Slots.Count; i++)
                Slots[i].Order = i + 1;
        }
    }
}
