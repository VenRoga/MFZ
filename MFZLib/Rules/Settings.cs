namespace MFZLib.Rules
{
    /// <summary>
    /// Глобальные настройки сборки видеоряда (файл settings.json).
    /// </summary>
    public class Settings
    {
        public static readonly TimeSpan DefaultTargetDuration = TimeSpan.FromMinutes(15);
        public static readonly TimeSpan DefaultAllowedDeviation = TimeSpan.FromMinutes(2);
        public const int DefaultMinPerPriorityGroup = 1;
        public const int DefaultMaxPerPriorityGroup = 2;

        /// <summary>Наибольшее число роликов из одной группы, которое можно задать в настройках.</summary>
        public const int MaxAllowedPerPriorityGroup = 10;

        public TimeSpan TargetDuration { get; set; } = DefaultTargetDuration; // целевая длительность ряда
        public TimeSpan AllowedDeviation { get; set; } = DefaultAllowedDeviation; // допуск ± от целевой длительности

        public int MinPerPriorityGroup { get; set; } = DefaultMinPerPriorityGroup; // минимум роликов из каждой группы 1, 2, 3
        public int MaxPerPriorityGroup { get; set; } = DefaultMaxPerPriorityGroup; // максимум роликов из каждой группы 1, 2, 3

        public string ActiveDirectory { get; set; } = string.Empty; // последняя открытая папка каталога (открывается при запуске)
        public List<string> Directories { get; set; } = []; // зарезервировано: список папок каталогов (пока не используется)

        /// <summary>
        /// Проверка значений. Пустой список — настройки корректны.
        /// </summary>
        public List<string> Validate()
        {
            var errors = new List<string>();

            if (TargetDuration <= TimeSpan.Zero)
                errors.Add("Целевая длительность должна быть больше нуля.");

            if (AllowedDeviation < TimeSpan.Zero)
                errors.Add("Допуск не может быть отрицательным.");
            else if (TargetDuration > TimeSpan.Zero && AllowedDeviation >= TargetDuration)
                errors.Add("Допуск должен быть меньше целевой длительности.");

            if (MinPerPriorityGroup < 1)
                errors.Add("Из каждой группы 1–3 должен входить хотя бы один ролик (минимум не меньше 1).");

            if (MaxPerPriorityGroup < MinPerPriorityGroup)
                errors.Add("Максимум роликов из группы не может быть меньше минимума.");

            if (MaxPerPriorityGroup > MaxAllowedPerPriorityGroup)
                errors.Add($"Максимум роликов из группы — не больше {MaxAllowedPerPriorityGroup}.");

            return errors;
        }

        /// <summary>
        /// Заменяет недопустимые значения (например, после ручной правки settings.json) значениями по умолчанию.
        /// Возвращает true, если что-то пришлось исправить.
        /// </summary>
        public bool Normalize()
        {
            var changed = false;

            if (TargetDuration <= TimeSpan.Zero)
            {
                TargetDuration = DefaultTargetDuration;
                changed = true;
            }

            if (AllowedDeviation < TimeSpan.Zero || AllowedDeviation >= TargetDuration)
            {
                AllowedDeviation = DefaultAllowedDeviation < TargetDuration ? DefaultAllowedDeviation : TimeSpan.Zero;
                changed = true;
            }

            if (MinPerPriorityGroup < 1 || MinPerPriorityGroup > MaxAllowedPerPriorityGroup)
            {
                MinPerPriorityGroup = DefaultMinPerPriorityGroup;
                changed = true;
            }

            if (MaxPerPriorityGroup < MinPerPriorityGroup || MaxPerPriorityGroup > MaxAllowedPerPriorityGroup)
            {
                MaxPerPriorityGroup = Math.Max(MinPerPriorityGroup, DefaultMaxPerPriorityGroup);
                changed = true;
            }

            ActiveDirectory ??= string.Empty;
            Directories ??= [];

            return changed;
        }

        public Settings Clone() => new()
        {
            TargetDuration = TargetDuration,
            AllowedDeviation = AllowedDeviation,
            MinPerPriorityGroup = MinPerPriorityGroup,
            MaxPerPriorityGroup = MaxPerPriorityGroup,
            ActiveDirectory = ActiveDirectory,
            Directories = [.. Directories]
        };
    }
}
