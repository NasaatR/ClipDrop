using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using ClipDrop.Core;

internal static class ColorModelChecks
{
    public static void Run(string root, Action<bool, string> check)
    {
        check(ColorValues.TryParse(" #aBc ", out var shortColor) && shortColor.Hex == "#AABBCC" &&
            ColorValues.TryParse("a1b2c3", out var plain) && plain.Hex == "#A1B2C3" &&
            ColorValues.TryParse("rgb(18, 52, 86)", out var rgb) && rgb.Hex == "#123456" &&
            ColorValues.TryParse("rgb(18 52 86)", out var rgbSpaces) && rgbSpaces.Hex == "#123456" &&
            ColorValues.TryParse("hsl(210, 67%, 34%)", out var hsl) && hsl.Hex == "#1D5791" &&
            ColorValues.TryParse("hsl(210deg 67% 34%)", out var hslSpaces) && hslSpaces.Hex == "#1D5791" &&
            ColorValues.TryParse("hsl(0, 100%, 50%)", out var hslRed) && hslRed.Hex == "#FF0000" &&
            ColorValues.TryParse("hsl(0, 0%, 100%)", out var hslWhite) && hslWhite.Hex == "#FFFFFF",
            "Clipboard color parsing accepts HEX, RGB (comma/space), and HSL formats without changing canonical storage");
        check(new[] { "", "#12", "#12345678", "#GG0000", "rgb(256,0,0)", "rgb(1,2)", "hsl(0, 120%, 50%)", "hsl(0, 50, 50%)", "hsl(0, 50%, -1%)", "red", "background: #123456" }.All(value => !ColorValues.TryParse(value, out _)),
            "Invalid, alpha, out-of-range HSL and unrelated clipboard text cannot silently become an RGB color");
        var hslExact = true;
        for (var r = 0; r <= 255; r += 51) for (var g = 0; g <= 255; g += 51) for (var b = 0; b <= 255; b += 51)
        { var original = new RgbColor((byte)r, (byte)g, (byte)b); hslExact &= ColorValues.FromHsl(ColorValues.ToHsl(original)) == original; }
        check(hslExact && ColorValues.FormatHsl(new RgbColor(255, 0, 0)) == "hsl(0, 100%, 50%)",
            "RGB samples roundtrip cleanly through HSL and format consistently");
        var exact = true;
        for (var r = 0; r <= 255; r += 17) for (var g = 0; g <= 255; g += 17) for (var b = 0; b <= 255; b += 17)
        { var original = new RgbColor((byte)r, (byte)g, (byte)b); exact &= ColorValues.FromHsv(ColorValues.ToHsv(original)) == original; }
        check(exact, "4096 RGB samples roundtrip exactly through the visual HSV editor");
        check(ColorValues.FromHsv(new(0, 1, 1)).Hex == "#FF0000" && ColorValues.FromHsv(new(120, 1, 1)).Hex == "#00FF00" &&
            ColorValues.FromHsv(new(240, 1, 1)).Hex == "#0000FF" && ColorValues.FromHsv(new(360, 0, 1)).Hex == "#FFFFFF" &&
            ColorValues.FromHsv(new(-120, 1, 1)).Hex == "#0000FF", "Hue wraps correctly at spectrum edges; gray and primary colors retain exact channel values");
        check(ColorValues.FromHsv(new(double.NaN, double.PositiveInfinity, double.NegativeInfinity)).Hex == "#000000" &&
            ColorValues.FromHsv(new(720, 2, 2)).Hex == "#FF0000", "Color conversion handles nonfinite or out-of-domain coordinates without invalid channels");
        var fresh = new ShelfSettings();
        check(ThemeColors.Resolve(fresh)["SharedBackground"] == "#111111" && ThemeColors.Resolve(fresh)["DownloadsBackground"] == "#111111" &&
            !ThemeColors.IsLight("#111111") && ThemeColors.IsLight("#F5F5F5"), "Fresh Graphite uses near-black consistently while Paper retains its pure neutral light background");
        fresh.SharedBackgroundColor = "#1E1E1E"; fresh.DockColor = "#224466"; fresh.LibraryPalette = "Light";
        var store = new StateStore(Path.Combine(root, "theme21")); var state = store.Load(); state.Settings = fresh; store.Save(state);
        var old = new StateStore(store.Root).Load().Settings;
        check(old.SharedBackgroundColor == "#1E1E1E" && old.DockColor == "#224466" && old.LibraryPalette == "Light" && old.HasColorOverrides,
            "A new default palette never rewrites explicit existing background or surface overrides");
        var resolved = ThemeColors.Resolve(old);
        check(resolved["DockBackground"] == ThemeColors.Neutral("#224466") && resolved["DownloadsBackground"] == ThemeColors.Neutral("#224466") && resolved["LibraryBackground"] == "#F5F5F5",
            "Resolved appearance copies describe the actually inherited and overridden surface colors");
        old.DockTop = 133; old.ShareXEnabled = true; old.SetSharedBackground("#123456");
        check(!old.HasColorOverrides && ThemeColors.Resolve(old).Where(p => p.Key.EndsWith("Background", StringComparison.Ordinal)).All(p => p.Value == ThemeColors.Neutral("#123456")) && old.DockTop == 133 && old.ShareXEnabled,
            "Editing a global background links all surfaces while preserving positions and capture policy");
        old.DockPalette = "Midnight"; old.LibraryColor = "#F5F5F5"; old.SetSharedAccent("#2563EB");
        check(!old.HasColorOverrides && ThemeColors.Resolve(old).Where(p => p.Key.Contains("Accent", StringComparison.Ordinal)).All(p => p.Value == ThemeColors.Neutral("#2563EB")), "Editing a global accent restores shared color scope for every surface");
        old.SetSharedTheme("Light");
        check(!old.HasColorOverrides && old.SharedBackgroundColor == "" && ThemeColors.Resolve(old)["SharedBackground"] == "#F5F5F5", "App theme changes clear background overrides and restore linked inheritance");
        old.AccentColor = ""; old.SharedBackgroundColor = "#FFFFFF"; old.Theme = "Dark";
        check(ThemeColors.Resolve(old)["Accent"] == "#242424", "Auto accent resolves from the effective background luminance as strict R=G=B neutral");
        check(ColorValues.TryParse(ThemeColors.Background("Dark"), out var darkRgb) && darkRgb.R == darkRgb.G && darkRgb.G == darkRgb.B &&
            ColorValues.TryParse(ThemeColors.Background("Light"), out var lightRgb) && lightRgb.R == lightRgb.G && lightRgb.G == lightRgb.B &&
            ColorValues.TryParse(ThemeColors.LightAutoAccent, out var accentRgb) && accentRgb.R == accentRgb.G && accentRgb.G == accentRgb.B,
            "Graphite and Paper default palettes enforce strict R=G=B monochrome");
        var bytes = AppearanceBundle.Export(old, store.Root, "2.1 Preview", false);
        var package = JsonSerializer.Deserialize<AppearancePackage>(bytes)!;
        check(package.ResolvedColors["DownloadsBackground"] == "#FFFFFF" && package.Style.SharedBackgroundColor == "#FFFFFF" &&
            package.Persistence == "Pending" && !Encoding.UTF8.GetString(bytes).Contains("HasColorOverrides", StringComparison.Ordinal),
            "Appearance JSON preserves exact token values plus effective colors without persisting computed UI state");
        check(SettingsBundle.Decode(SettingsBundle.Export(old, store.Root)).Settings.SharedBackgroundColor == "#FFFFFF", "Full settings export/import remains compatible with color-scope helper properties");
    }
}
