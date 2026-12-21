namespace MFZLibCore.Exceptions
{
    /// <summary>
    /// Ошибка чтения или записи файлов данных (catalog.json, settings.json, ряды).
    /// Message — готовый текст для пользователя на русском языке.
    /// </summary>
    public sealed class StorageException : Exception
    {
        public StorageException(string message, string filePath, Exception? inner = null)
            : base(message, inner)
        {
            FilePath = filePath;
        }

        /// <summary>Файл, с которым возникла проблема.</summary>
        public string FilePath { get; }

        /// <summary>Резервная копия предыдущей версии файла (catalog.json.bak), если она есть.</summary>
        public string? BackupFilePath { get; init; }

        /// <summary>Куда отложена копия повреждённого файла, если он был повреждён.</summary>
        public string? BrokenCopyPath { get; init; }
    }
}
