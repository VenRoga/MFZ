using System.Windows;
using System.Windows.Controls;

namespace MFZ.Controls;

/// <summary>
/// Пункт бокового меню: значок, подпись и полоска слева у выбранного пункта (как в Windows 11).
/// Вид задаётся стилем в Themes/Theme.xaml.
/// </summary>
public sealed class NavButton : Button
{
    public static readonly DependencyProperty IconProperty = DependencyProperty.Register(
        nameof(Icon), typeof(string), typeof(NavButton), new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty IsSelectedProperty = DependencyProperty.Register(
        nameof(IsSelected), typeof(bool), typeof(NavButton), new PropertyMetadata(false));

    /// <summary>Символ шрифта Segoe Fluent Icons.</summary>
    public string Icon
    {
        get => (string)GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public bool IsSelected
    {
        get => (bool)GetValue(IsSelectedProperty);
        set => SetValue(IsSelectedProperty, value);
    }
}
