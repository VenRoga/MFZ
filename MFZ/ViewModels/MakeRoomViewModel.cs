using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MFZ.Helpers;
using MFZLib.Enums;
using MFZLibCore.Classes;
using MFZLibCore.Classes.BaseClasses;

namespace MFZ.ViewModels;

/// <summary>Позиция ряда в окне «Освободить место».</summary>
public sealed partial class MakeRoomItem : ObservableObject
{
    private readonly Action _changed;

    public MakeRoomItem(SlotViewModel slot, bool isChecked, Action changed)
    {
        Slot = slot;
        _isChecked = isChecked && !slot.IsMandatory;
        _changed = changed;
    }

    public SlotViewModel Slot { get; }
    public string Title => Slot.Title;
    public int Group => Slot.Group;
    public string DurationText => Slot.DurationText;

    /// <summary>«100% в ряд» убрать нельзя.</summary>
    public bool IsLocked => Slot.IsMandatory;
    public bool CanToggle => !Slot.IsMandatory;

    public string NoteText => Slot.IsMandatory ? "100% в ряд" : Slot.Video.HasBeenShown ? "показывался" : string.Empty;

    [ObservableProperty]
    private bool _isChecked;

    partial void OnIsCheckedChanged(bool value) => _changed();
}

/// <summary>
/// Новый ролик не помещается в норму. Программа заранее отмечает наименее приоритетные ролики;
/// пользователь соглашается или выбирает сам. Без отмеченных ролик добавляется как есть.
/// </summary>
public sealed partial class MakeRoomViewModel : ObservableObject
{
    private readonly HashSet<PlayListSlot> _suggested;
    private readonly TimeSpan _currentTotal;
    private readonly TimeSpan _target;
    private readonly TimeSpan _tolerance;

    public MakeRoomViewModel(
        Video incoming,
        IReadOnlyList<SlotViewModel> slots,
        IReadOnlyCollection<PlayListSlot> suggested,
        TimeSpan target,
        TimeSpan tolerance)
    {
        Incoming = incoming ?? throw new ArgumentNullException(nameof(incoming));
        _suggested = suggested.ToHashSet();
        _target = target;
        _tolerance = tolerance;
        _currentTotal = TimeSpan.FromTicks(slots.Sum(s => s.Duration.Ticks));

        Items = new ObservableCollection<MakeRoomItem>(
            slots.Select(s => new MakeRoomItem(s, _suggested.Contains(s.Slot), Recalculate)));

        HeaderText = $"«{incoming.Title}» не помещается в норму";
        ExplanationText =
            $"Сейчас в ряду {TimeFormat.Duration(_currentTotal)}, с новым роликом ({TimeFormat.Duration(incoming.Duration)}) " +
            $"будет {TimeFormat.Duration(_currentTotal + incoming.Duration)}, а норма — до {TimeFormat.Duration(target + tolerance)}. " +
            "Отмечены наименее приоритетные ролики — их уберём из ряда (в каталоге они останутся). Выбор можно изменить.";

        Recalculate();
    }

    /// <summary>Запрос на закрытие окна: true — добавить.</summary>
    public event Action<bool>? CloseRequested;

    public Video Incoming { get; }
    public string HeaderText { get; }
    public string ExplanationText { get; }
    public ObservableCollection<MakeRoomItem> Items { get; }

    public IReadOnlyList<SlotViewModel> SlotsToRemove => Items.Where(i => i.IsChecked).Select(i => i.Slot).ToList();

    [ObservableProperty]
    private string _resultText = string.Empty;

    [ObservableProperty]
    private string _resultStatusText = string.Empty;

    [ObservableProperty]
    private DurationStatusEnum _resultStatus;

    [ObservableProperty]
    private string _confirmText = string.Empty;

    [RelayCommand]
    private void AutoSelect()
    {
        foreach (var item in Items)
            item.IsChecked = item.CanToggle && _suggested.Contains(item.Slot.Slot);
    }

    [RelayCommand]
    private void Confirm() => CloseRequested?.Invoke(true);

    private void Recalculate()
    {
        // Вызывается и из конструктора элементов, когда списка ещё нет
        if (Items is null) return;

        var removed = TimeSpan.FromTicks(Items.Where(i => i.IsChecked).Sum(i => i.Slot.Duration.Ticks));
        var total = _currentTotal + Incoming.Duration - removed;
        var lower = _target - _tolerance;
        var upper = _target + _tolerance;

        ResultStatus = total > upper ? DurationStatusEnum.Overrun : total < lower ? DurationStatusEnum.Underrun : DurationStatusEnum.Normal;
        ResultText = $"{TimeFormat.Duration(total)} из {TimeFormat.Duration(_target)}";
        ResultStatusText = ResultStatus switch
        {
            DurationStatusEnum.Overrun => $"длиннее нормы на {TimeFormat.Duration(total - upper)}",
            DurationStatusEnum.Underrun => $"не хватает {TimeFormat.Duration(lower - total)} — можно будет добить",
            _ => "в норме"
        };

        var count = Items.Count(i => i.IsChecked);
        ConfirmText = count == 0 ? "Добавить без замены" : $"Убрать {RuText.Videos(count)} и добавить";
    }
}
