namespace MFZLib.Rules
{
    public class Settings
    {
        /// <summary>
        /// глобальные настройки 
        /// </summary>
        public TimeSpan TargetDuration { get; set; } = TimeSpan.FromMinutes(15); //сколько вообще надо минут
        public TimeSpan AllowedDeviation { get; set; } = TimeSpan.FromMinutes(2); //2 минуты можено  +=

        public int MinPerPriorityGroup { get; set; } = 1; //сколько можно выбрать роликов из каждой приоритетной группы (1,2,3,4) 
        public int MaxPerPriorityGroup { get; set; } = 2;

        public string ActiveDirectory { get; set; } = string.Empty; //активная директория откуда берем видео для плейлиста
        public List<string> Directories { get; set; } = []; //список директорий куда сохранять будем
    }
}
