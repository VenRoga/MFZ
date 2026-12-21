using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;

namespace MFZ.Converters;

/// <summary>Цвета групп 1–4 — одни и те же в списках и на шкале.</summary>
public static class GroupPalette
{
    // Приглушённые цвета под тёмную палитру: различимы между собой и не «кричат»
    public static readonly SolidColorBrush Group1 = Freeze(Color.FromRgb(0xE0, 0x8A, 0x7E)); // терракотовый
    public static readonly SolidColorBrush Group2 = Freeze(Color.FromRgb(0xE3, 0xB2, 0x6F)); // песочный
    public static readonly SolidColorBrush Group3 = Freeze(Color.FromRgb(0x86, 0xAE, 0xDD)); // голубой
    public static readonly SolidColorBrush Group4 = Freeze(Color.FromRgb(0x9B, 0xA8, 0xAB)); // серый из палитры
    public static readonly SolidColorBrush Unknown = Freeze(Color.FromRgb(0x4A, 0x5C, 0x6A));

    public static SolidColorBrush For(int group) => group switch
    {
        1 => Group1,
        2 => Group2,
        3 => Group3,
        4 => Group4,
        _ => Unknown
    };

    private static SolidColorBrush Freeze(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}

/// <summary>Номер группы → кисть цвета группы.</summary>
[ValueConversion(typeof(int), typeof(Brush))]
public sealed class GroupToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is int group ? GroupPalette.For(group) : GroupPalette.Unknown;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => Binding.DoNothing;
}
