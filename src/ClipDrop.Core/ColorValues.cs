using System;
using System.Globalization;

namespace ClipDrop.Core;

public readonly record struct RgbColor(byte R, byte G, byte B)
{
    public string Hex => $"#{R:X2}{G:X2}{B:X2}";
    public string RgbString => $"rgb({R}, {G}, {B})";
}
public readonly record struct HsvColor(double Hue, double Saturation, double Value);
public readonly record struct HslColor(double Hue, double Saturation, double Lightness);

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
        if (text.StartsWith("rgb(", StringComparison.OrdinalIgnoreCase) && text.EndsWith(')'))
        {
            var body = text[4..^1];
            var channels = body.Contains(',')
                ? body.Split(',')
                : body.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (channels.Length != 3 ||
                !byte.TryParse(channels[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var r) ||
                !byte.TryParse(channels[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var g) ||
                !byte.TryParse(channels[2].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var b)) return false;
            color = new(r, g, b); return true;
        }
        if (text.StartsWith("hsl(", StringComparison.OrdinalIgnoreCase) && text.EndsWith(')'))
        {
            var body = text[4..^1];
            var channels = body.Contains(',')
                ? body.Split(',')
                : body.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (channels.Length != 3) return false;
            var hText = channels[0].Trim();
            if (hText.EndsWith("deg", StringComparison.OrdinalIgnoreCase)) hText = hText[..^3].Trim();
            var sText = channels[1].Trim();
            var lText = channels[2].Trim();
            if (!sText.EndsWith('%') || !lText.EndsWith('%')) return false;
            if (!double.TryParse(hText, NumberStyles.Float, CultureInfo.InvariantCulture, out var h) || !double.IsFinite(h) ||
                !double.TryParse(sText[..^1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var s) || !double.IsFinite(s) || s < 0 || s > 100 ||
                !double.TryParse(lText[..^1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var l) || !double.IsFinite(l) || l < 0 || l > 100) return false;
            color = FromHsl(new(h, s / 100d, l / 100d)); return true;
        }
        return false;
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
    public static HslColor ToHsl(RgbColor color)
    {
        var r = color.R / 255d; var g = color.G / 255d; var b = color.B / 255d;
        var max = Math.Max(r, Math.Max(g, b)); var min = Math.Min(r, Math.Min(g, b)); var delta = max - min;
        var l = (max + min) / 2d;
        var s = delta == 0 ? 0d : delta / (1d - Math.Abs(2d * l - 1d));
        var hue = delta == 0 ? 0 : max == r ? 60 * ((g - b) / delta % 6) : max == g ? 60 * ((b - r) / delta + 2) : 60 * ((r - g) / delta + 4);
        return new(hue < 0 ? hue + 360 : hue, Math.Clamp(s, 0, 1), Math.Clamp(l, 0, 1));
    }
    public static RgbColor FromHsl(HslColor hsl)
    {
        var hue = double.IsFinite(hsl.Hue) ? (hsl.Hue % 360 + 360) % 360 : 0;
        var s = double.IsFinite(hsl.Saturation) ? Math.Clamp(hsl.Saturation, 0, 1) : 0;
        var l = double.IsFinite(hsl.Lightness) ? Math.Clamp(hsl.Lightness, 0, 1) : 0;
        var chroma = (1d - Math.Abs(2d * l - 1d)) * s;
        var x = chroma * (1d - Math.Abs(hue / 60d % 2d - 1d));
        var m = l - chroma / 2d;
        var (r, g, b) = hue switch { < 60 => (chroma, x, 0d), < 120 => (x, chroma, 0d), < 180 => (0d, chroma, x), < 240 => (0d, x, chroma), < 300 => (x, 0d, chroma), _ => (chroma, 0d, x) };
        byte Channel(double value) => (byte)Math.Clamp(Math.Round((value + m) * 255, MidpointRounding.AwayFromZero), 0, 255);
        return new(Channel(r), Channel(g), Channel(b));
    }
    public static string FormatHsl(RgbColor color)
    {
        var hsl = ToHsl(color);
        return string.Create(CultureInfo.InvariantCulture, $"hsl({Math.Round(hsl.Hue):0}, {Math.Round(hsl.Saturation * 100):0}%, {Math.Round(hsl.Lightness * 100):0}%)");
    }
}
