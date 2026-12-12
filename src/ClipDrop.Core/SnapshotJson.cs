using System;
using System.IO;
using System.Text;
using System.Text.Json;

namespace ClipDrop.Core;

// Clipboard text is UTF-16. Files and native messages are UTF-8. Never turn
// malformed bytes or unpaired surrogates into a different filename or setting.
public static class SnapshotJson
{
    internal static readonly UTF8Encoding Utf8 = new(false, true);

    public static byte[] EncodeClipboard(string text)
    {
        if (text.Length > SettingsBundle.MaximumBytes || Utf8.GetByteCount(text) > SettingsBundle.MaximumBytes)
            throw new InvalidDataException("Settings snapshot exceeds 64 MB.");
        return Utf8.GetBytes(text);
    }

    internal static JsonDocument Open(byte[] bytes, int depth = 20)
    {
        ReadOnlyMemory<byte> data = bytes;
        if (data.Span.StartsWith(Encoding.UTF8.Preamble)) data = data[Encoding.UTF8.Preamble.Length..];
        // JsonDocument delays decoding strings. Also check bytes in ignored fields.
        if (!System.Text.Unicode.Utf8.IsValid(data.Span))
            throw new InvalidDataException("Invalid UTF-8 in the saved JSON.");
        return JsonDocument.Parse(data, new JsonDocumentOptions { MaxDepth = depth, AllowDuplicateProperties = false });
    }
}
