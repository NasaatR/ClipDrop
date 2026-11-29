using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace ClipDrop.Windows.Services;

public static class DwmWindowChrome
{
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaUseImmersiveDarkModeLegacy = 19;
    private const int DwmwaBorderColor = 34;
    private const int DwmwaCaptionColor = 35;
    private const int DwmwaTextColor = 36;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    public static void Attach(Window window)
    {
        window.SourceInitialized += (_, _) => Apply(window);
        if (PresentationSource.FromVisual(window) is not null) Apply(window);
    }

    public static void Apply(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return;
        var surface = ReadColor(window, "Surface", Color.FromRgb(17, 17, 17));
        var ink = ReadColor(window, "Ink", Color.FromRgb(255, 255, 255));
        var stroke = ReadColor(window, "Stroke", Color.FromRgb(55, 55, 55));
        var dark = Appearance.Luminance(surface) <= .179 ? 1 : 0;
        try
        {
            _ = DwmSetWindowAttribute(handle, DwmwaUseImmersiveDarkMode, ref dark, sizeof(int));
            _ = DwmSetWindowAttribute(handle, DwmwaUseImmersiveDarkModeLegacy, ref dark, sizeof(int));
            if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
            {
                var caption = ColorRef(surface);
                var text = ColorRef(ink);
                var border = ColorRef(stroke);
                _ = DwmSetWindowAttribute(handle, DwmwaCaptionColor, ref caption, sizeof(int));
                _ = DwmSetWindowAttribute(handle, DwmwaTextColor, ref text, sizeof(int));
                _ = DwmSetWindowAttribute(handle, DwmwaBorderColor, ref border, sizeof(int));
            }
        }
        catch (EntryPointNotFoundException) { }
        catch (DllNotFoundException) { }
    }

    private static Color ReadColor(FrameworkElement element, string key, Color fallback)
    {
        if (element.TryFindResource(key) is SolidColorBrush local) return local.Color;
        if (Application.Current?.TryFindResource(key) is SolidColorBrush app) return app.Color;
        return fallback;
    }

    private static int ColorRef(Color color) => color.R | (color.G << 8) | (color.B << 16);
}
