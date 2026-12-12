using System;
using System.IO;
using System.Text;
using System.Security.Cryptography;

namespace ClipDrop.Core;

public sealed class AssetStore
{
    public string Root { get; }
    public AssetStore(string root) { Root = Path.GetFullPath(root); Directory.CreateDirectory(Root); }

    public string WriteImage(byte[] png, string extension = ".png")
    {
        if (!MediaFiles.IsImage("image" + extension) || extension != Path.GetExtension(extension)) throw new InvalidDataException("Invalid image extension.");
        RestorePaths.Check(Root);
        var path = Path.Combine(Root, Guid.NewGuid().ToString("N") + extension.ToLowerInvariant());
        using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
        file.Write(png);
        return path;
    }
    public string WriteFigmaPng(byte[] bytes)
    {
        var hash = Convert.ToHexString(SHA256.HashData(bytes));
        var path = Path.Combine(Root, "figma-" + hash + ".png");
        WriteVerified(path, hash, bytes);
        return path;
    }

    public string WriteBlob(byte[] bytes)
    {
        if (bytes.Length is 0 or > 64 * 1024 * 1024) throw new InvalidDataException("Invalid clipboard asset size.");
        var hash = Convert.ToHexString(SHA256.HashData(bytes));
        var directory = Path.Combine(Root, "clipboard");
        RestorePaths.EnsureDirectory(Root, directory);
        WriteVerified(Path.Combine(directory, hash + ".bin"), hash, bytes);
        return hash;
    }

    private void WriteVerified(string path, string hash, byte[] bytes)
    {
        RestorePaths.Check(Root);
        if (!RestorePaths.Exists(path))
        {
            var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    file.Write(bytes);
                try { File.Move(temporary, path); return; }
                catch (IOException) when (File.Exists(path)) { } // verify the winning writer below
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
        RestorePaths.Check(path);
        using var existing = File.OpenRead(path);
        if (existing.Length != bytes.Length || Convert.ToHexString(SHA256.HashData(existing)) != hash)
            throw new InvalidDataException("Cached content has changed. Original preserved.");
    }
    public byte[] ReadBlob(ClipboardFormatBlob blob)
    {
        if (blob.Hash is null || blob.Hash.Length != 64 || !System.Linq.Enumerable.All(blob.Hash, Uri.IsHexDigit) || blob.Length < 1 || blob.Length > 64 * 1024 * 1024)
            throw new InvalidDataException("Invalid clipboard asset.");
        RestorePaths.Check(Root);
        RestorePaths.Check(Path.Combine(Root, "clipboard"));
        var path = Path.Combine(Root, "clipboard", blob.Hash + ".bin");
        RestorePaths.Check(path);
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length != blob.Length) throw new InvalidDataException("Clipboard asset changed.");
        var bytes = new byte[blob.Length];
        stream.ReadExactly(bytes);
        if (!Convert.ToHexString(SHA256.HashData(bytes)).Equals(blob.Hash, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Clipboard asset changed.");
        return bytes;
    }

    public string ExportText(ShelfItem item)
    {
        var directory = Path.Combine(Root, "exports");
        RestorePaths.EnsureDirectory(Root, directory);
        // Identity is validated before becoming part of a path.
        if (!Guid.TryParse(item.Id, out var id)) throw new InvalidDataException("Invalid item identity.");
        var link = item.Kind == ItemKind.Link;
        string payload;
        if (link)
        {
            var trimmed = (item.Content ?? "").Trim();
            if (trimmed.Contains('\r') || trimmed.Contains('\n') || !Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) ||
                uri.Scheme is not ("http" or "https"))
                throw new InvalidDataException("Invalid link content.");
            payload = "[InternetShortcut]\r\nURL=" + trimmed + "\r\n";
        }
        else payload = item.Content ?? "";
        var path = Path.Combine(directory, id.ToString("N") + (link ? ".url" : ".txt"));
        var bytes = SnapshotJson.Utf8.GetBytes(payload);
        if (RestorePaths.Exists(path))
        {
            RestorePaths.Check(path);
            using var current = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (current.Length == bytes.Length && Matches(current, bytes)) return path;
        }
        SettingsBundle.WriteAtomic(path, bytes);
        return path;
    }
    private static bool Matches(Stream stream, ReadOnlySpan<byte> expected)
    {
        Span<byte> block = stackalloc byte[4096];
        while (!expected.IsEmpty)
        {
            var part = block[..Math.Min(expected.Length, block.Length)];
            stream.ReadExactly(part);
            if (!part.SequenceEqual(expected[..part.Length])) return false;
            expected = expected[part.Length..];
        }
        return true;
    }
    // No timed cleanup: another application may still be reading an exported file.
    // Removing an item never deletes a source file or an exported clipboard payload.
}
