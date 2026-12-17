using MFZLibCore.Classes.BaseClasses;
using MFZLib.Enums;

namespace MFZLibCore.Classes
{
    /// <summary>
    /// представление слота плейлиста, содержащего видео и его источникй
    /// </summary>
    public class PlayListSlot
    {
        public int Order { get; set; } // порядок слота в плейлисте (начиная с 0)
        public Video Video { get; set; } = new(); // видео, которое будет показано в этом слоте
        public SlotSourceEnum Source { get; set; } // источник видео (например, из каталога, из обязательного списка и т.д.)
        public bool IsLockedByUser { get; set; } // если true, то слот заблокирован пользователем и не может быть изменен при автоматическом построении плейлиста, если false - слот может быть изменен при автоматическом построении плейлиста
    }
}
