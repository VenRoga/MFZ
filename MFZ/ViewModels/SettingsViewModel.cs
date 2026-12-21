using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MFZ.Helpers;
using MFZ.Services;
using MFZLib.Rules;
using MFZLibCore.Exceptions;
using MFZLibCore.Services;

namespace MFZ.ViewModels;

/// <summary>Раздел «Настройки»: целевая длительность, допуск, число роликов из групп 1–3.</summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly PlaylistSessionService _session;
    private readonly ILogService _log;

    public SettingsViewModel(PlaylistSessionService session, ILogService log)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _log = log ?? throw new ArgumentNullException(nameof(log));

        SettingsFilePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MFZ", JsonMetaDataStorage.SettingsFile);

        Fill(session.Settings);
    }

    /// <summary>Настройки сохранены — применить к текущему ряду.</summary>
    public event Action? Saved;

    public string SettingsFilePath { get; }

    [ObservableProperty]
    private string _targetText = string.Empty;

    [ObservableProperty]
    private string _toleranceText = string.Empty;

    [ObservableProperty]
    private string _minPerGroupText = string.Empty;

    [ObservableProperty]
    private string _maxPerGroupText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasErrors))]
    private string _errorText = string.Empty;

    public bool HasErrors => ErrorText.Length > 0;

    [RelayCommand]
    private async Task SaveAsync()
    {
        var errors = new List<string>();
        var settings = _session.Settings.Clone();

        if (TimeFormat.TryParse(TargetText, out var target)) settings.TargetDuration = target;
        else errors.Add("Целевая длительность: введите в формате м:сс, например 15:00.");

        if (TimeFormat.TryParse(ToleranceText, out var tolerance)) settings.AllowedDeviation = tolerance;
        else errors.Add("Допуск: введите в формате м:сс, например 0:30.");

        if (int.TryParse(MinPerGroupText.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var min)) settings.MinPerPriorityGroup = min;
        else errors.Add("Минимум роликов из группы: введите целое число.");

        if (int.TryParse(MaxPerGroupText.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var max)) settings.MaxPerPriorityGroup = max;
        else errors.Add("Максимум роликов из группы: введите целое число.");

        if (errors.Count == 0)
            errors.AddRange(settings.Validate());

        if (errors.Count > 0)
        {
            ErrorText = string.Join(Environment.NewLine, errors);
            return;
        }

        try
        {
            await _session.SaveSettingsAsync(settings);
        }
        catch (StorageException ex)
        {
            _log.Error("Не удалось сохранить настройки", ex);
            ErrorText = ex.Message;
            return;
        }

        _log.Info($"Настройки изменены: цель {TimeFormat.Duration(settings.TargetDuration)}, допуск ±{TimeFormat.Duration(settings.AllowedDeviation)}, " +
                  $"роликов из группы 1–3: от {settings.MinPerPriorityGroup} до {settings.MaxPerPriorityGroup}");
        ErrorText = string.Empty;
        SavedText = "Сохранено";
        Saved?.Invoke();
    }

    /// <summary>Показать сохранённые значения (при открытии раздела и по «Отменить изменения»).</summary>
    [RelayCommand]
    public void Reload()
    {
        Fill(_session.Settings);
        ErrorText = string.Empty;
        SavedText = string.Empty;
    }

    /// <summary>Короткое «Сохранено» рядом с кнопкой.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSavedText))]
    private string _savedText = string.Empty;

    public bool HasSavedText => SavedText.Length > 0;

    // Отметка «Сохранено» исчезает, как только значение начали менять
    partial void OnTargetTextChanged(string value) => SavedText = string.Empty;
    partial void OnToleranceTextChanged(string value) => SavedText = string.Empty;
    partial void OnMinPerGroupTextChanged(string value) => SavedText = string.Empty;
    partial void OnMaxPerGroupTextChanged(string value) => SavedText = string.Empty;

    [RelayCommand]
    private void ResetDefaults()
    {
        Fill(new Settings());
        ErrorText = string.Empty;
        SavedText = string.Empty;
    }

    private void Fill(Settings s)
    {
        TargetText = TimeFormat.Duration(s.TargetDuration);
        ToleranceText = TimeFormat.Duration(s.AllowedDeviation);
        MinPerGroupText = s.MinPerPriorityGroup.ToString(CultureInfo.InvariantCulture);
        MaxPerGroupText = s.MaxPerPriorityGroup.ToString(CultureInfo.InvariantCulture);
    }
}
