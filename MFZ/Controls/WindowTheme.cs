using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace MFZ.Controls;

/// <summary>
/// Тёмный системный заголовок окна, чтобы он не выбивался из тёмной темы.
/// Windows 10 (20H1+) и Windows 11; на более старых системах просто ничего не меняется.
/// </summary>
public static class WindowTheme
{
    private const int DwmUseImmersiveDarkMode = 20;
    private const int DwmUseImmersiveDarkModeBefore20H1 = 19;
    private const int DwmCaptionColor = 35;              // только Windows 11
    private const int CaptionColor = 0x001B1406;         // #06141B в формате 0x00BBGGRR

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    public static void UseDarkTitleBar(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        window.SourceInitialized += (_, _) => Apply(window);
    }

    private static void Apply(Window window)
    {
        try
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;

            var on = 1;
            if (DwmSetWindowAttribute(hwnd, DwmUseImmersiveDarkMode, ref on, sizeof(int)) != 0)
                DwmSetWindowAttribute(hwnd, DwmUseImmersiveDarkModeBefore20H1, ref on, sizeof(int));

            var color = CaptionColor;
            DwmSetWindowAttribute(hwnd, DwmCaptionColor, ref color, sizeof(int));
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            // Оформление заголовка необязательно
        }
    }
}
