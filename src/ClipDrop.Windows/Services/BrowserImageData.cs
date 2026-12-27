using System;
using System.IO;
using System.Text;
using System.Windows;
using ClipDrop.Core;

namespace ClipDrop.Windows.Services;

public static class BrowserImageData
{
    private static readonly Encoding Utf8 = new UTF8Encoding(false, true);
    private static readonly Encoding Utf16 = new UnicodeEncoding(false, false, true);
    private static string? Decode(Encoding encoding, ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length > 1048576) return null;
        try
        {
            return Clean(encoding.GetString(bytes));
        }
        catch (DecoderFallbackException) { return null; }
    }

    private static string? Clean(string text)
    {
        if (text.Length > 1048576) return null;
        text = text.TrimEnd('\0');
        if (text.StartsWith('\uFEFF')) text = text[1..];
        return text.Contains('\0') ? null : text;
    }

    // Read the foreign OLE object on the STA. Only immutable URI/text leaves it.
    private static string? ReadFormat(IDataObject data, string format, Encoding encoding)
    {
        if (!data.GetDataPresent(format, false)) return null;
        var value = data.GetData(format, false);
        if (value is string text) return Clean(text);
        if (value is byte[] bytes) return Decode(encoding, bytes);
        if (value is not Stream stream) return null;
        try { return Decode(encoding, ImageFiles.ReadStream(stream, 1048576)); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or NotSupportedException) { return null; }
    }
    public static string? Text(IDataObject data) => data.GetData(DataFormats.UnicodeText) as string ?? data.GetData(DataFormats.Text) as string ??
        ReadFormat(data, "UniformResourceLocatorW", Utf16) ?? ReadFormat(data, "UniformResourceLocator", Utf8);
    public static ShelfItem? Read(IDataObject data) => Read(data, out _);
    internal static ShelfItem? Read(IDataObject data, out string? text)
    {
        text = Text(data);
        var candidate = ImageSourceHints.Find(ReadFormat(data, "HTML Format", Utf8), text);
        if (candidate is null) return null;
        var item = ShelfItem.FromText(candidate.AbsoluteUri); item.SourceUrl = candidate.AbsoluteUri; return item;
    }
}
