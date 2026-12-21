using MFZLibCore.Classes.BaseClasses;
using MFZLib.Enums;

namespace MFZLibCore.Classes
{
    /// <summary>
    /// Позиция в видеоряде: ролик и то, как он туда попал.
    /// </summary>
    public class PlayListSlot
    {
        public int Order { get; set; } // порядковый номер в ряду (начиная с 1, см. PlayList.Reindex)
        public Video Video { get; set; } = new(); // ролик; в файле ряда хранится его копия на момент сохранения
        public SlotSourceEnum Source { get; set; } // откуда взят: обязательный, группа 1–4, вручную
        public bool IsLockedByUser { get; set; } // зарезервировано: закрепление позиции пользователем (пока не используется)
    }
}
