namespace MFZLib.Enums
{
    /// <summary>
    /// Состояние хронометража ряда относительно целевой длительности и допуска.
    /// </summary>
    public enum DurationStatusEnum
    {
        Normal,    // В норме: в пределах цель ± допуск
        Underrun,  // Недобор: короче нижней границы
        Overrun    // Перебор: длиннее верхней границы
    }
}
