using System;
using System.Globalization;

namespace ClipDrop.Core;

public readonly record struct RgbColor(byte R, byte G, byte B)
{
    public string Hex => $"#{R:X2}{G:X2}{B:X2}";
}
public readonly record struct HsvColor(double Hue, double Saturation, double Value);

public static class ColorValues
{
    public static bool TryParse(string? input, out RgbColor color)
    {
        color = default; var text = (input ?? "").Trim();
        if (text.StartsWith('#')) text = text[1..];
        if (text.Length == 3 && IsHex(text)) text = $"{text[0]}{text[0]}{text[1]}{text[1]}{text[2]}{text[2]}";
        if (text.Length == 6 && IsHex(text) && uint.TryParse(text, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var rgb))
        { color = new((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb); return true; }
        text = (input ?? "").Trim();
        if (!text.StartsWith("rgb(", StringComparison.OrdinalIgnoreCase) || !text.EndsWith(')')) return false;
        var channels = text[4..^1].Split(',');
        if (channels.Length != 3 || !byte.TryParse(channels[0].Trim(), out var r) || !byte.TryParse(channels[1].Trim(), out var g) || !byte.TryParse(channels[2].Trim(), out var b)) return false;
        color = new(r, g, b); return true;
    }
    private static bool IsHex(string value)
    { foreach (var c in value) if (!Uri.IsHexDigit(c)) return false; return true; }
    public static HsvColor ToHsv(RgbColor color)
    {
        var r = color.R / 255d; var g = color.G / 255d; var b = color.B / 255d;
        var max = Math.Max(r, Math.Max(g, b)); var min = Math.Min(r, Math.Min(g, b)); var delta = max - min;
        var hue = delta == 0 ? 0 : max == r ? 60 * ((g - b) / delta % 6) : max == g ? 60 * ((b - r) / delta + 2) : 60 * ((r - g) / delta + 4);
        return new(hue < 0 ? hue + 360 : hue, max == 0 ? 0 : delta / max, max);
    }
    public static RgbColor FromHsv(HsvColor hsv)
    {
        var hue = double.IsFinite(hsv.Hue) ? (hsv.Hue % 360 + 360) % 360 : 0;
        var s = double.IsFinite(hsv.Saturation) ? Math.Clamp(hsv.Saturation, 0, 1) : 0;
        var v = double.IsFinite(hsv.Value) ? Math.Clamp(hsv.Value, 0, 1) : 0;
        var chroma = v * s; var x = chroma * (1 - Math.Abs(hue / 60 % 2 - 1)); var m = v - chroma;
        var (r, g, b) = hue switch { < 60 => (chroma, x, 0d), < 120 => (x, chroma, 0d), < 180 => (0d, chroma, x), < 240 => (0d, x, chroma), < 300 => (x, 0d, chroma), _ => (chroma, 0d, x) };
        byte Channel(double value) => (byte)Math.Clamp(Math.Round((value + m) * 255, MidpointRounding.AwayFromZero), 0, 255);
        return new(Channel(r), Channel(g), Channel(b));
    }
}
