using System.Collections.Generic;

namespace ClipDrop.Core;

public static class ThemeColors
{
    public const string DarkBackground = "#111111";
    public const string LightBackground = "#F5F5F5";
    public const string LightAutoAccent = "#242424";
    public static string Background(string theme) => theme == "Light" ? LightBackground : theme == "Midnight" ? "#080808" : DarkBackground;
    // Keep imported RGB values round-trippable. Project only the displayed
    // palette and ResolvedColors, including legacy per-surface overrides.
    public static byte Gray(byte r, byte g, byte b) => (byte)((2126 * r + 7152 * g + 722 * b + 5000) / 10000);
    public static string Neutral(string hex)
    {
        if (!ColorValues.TryParse(hex, out var rgb)) return DarkBackground;
        var y = Gray(rgb.R, rgb.G, rgb.B);
        return new RgbColor(y, y, y).Hex;
    }
    public static string ResolvedBackground(AppearanceStyle style, bool? dock = null)
    {
        var custom = style.BackgroundFor(dock);
        var palette = dock is null ? style.Theme : dock.Value ? style.DockPalette : style.LibraryPalette;
        return AppearanceStyle.TryColor(custom, out var normalized) && normalized.Length > 0 ? Neutral(normalized) : Background(palette == "Shared" ? style.Theme : palette);
    }
    public static bool IsLight(string hex)
    {
        if (!ColorValues.TryParse(hex, out var rgb)) return false;
        static double Channel(byte value) { var c = value / 255d; return c <= .04045 ? c / 12.92 : System.Math.Pow((c + .055) / 1.055, 2.4); }
        return .2126 * Channel(rgb.R) + .7152 * Channel(rgb.G) + .0722 * Channel(rgb.B) > .179;
    }
    public static Dictionary<string, string> Resolve(AppearanceStyle style)
    {
        string Accent(string background) => AppearanceStyle.TryColor(style.AccentColor, out var value) && value.Length > 0 ? Neutral(value) : IsLight(background) ? LightAutoAccent : "#FFFFFF";
        var shared = ResolvedBackground(style); var dock = ResolvedBackground(style, true); var library = ResolvedBackground(style, false);
        return new() { ["SharedBackground"] = shared, ["DockBackground"] = dock, ["DownloadsBackground"] = dock,
            ["LibraryBackground"] = library, ["Accent"] = Accent(shared), ["DockAccent"] = Accent(dock),
            ["DownloadsAccent"] = Accent(dock), ["LibraryAccent"] = Accent(library) };
    }
}
