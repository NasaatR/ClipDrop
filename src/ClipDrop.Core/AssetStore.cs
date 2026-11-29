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
        var path = Path.Combine(Root, Guid.NewGuid().ToString("N") + extension.ToLowerInvariant());
        using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
        file.Write(png);
        return path;
    }
    public string WriteFigmaPng(byte[] bytes)
    {
        var hash = Convert.ToHexString(SHA256.HashData(bytes));
        var path = Path.Combine(Root, "figma-" + hash + ".png");
        if (File.Exists(path)) return path;

        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temporary, bytes);
            try { File.Move(temporary, path); }
            catch (IOException) when (File.Exists(path)) { }
        }
        finally { File.Delete(temporary); }
        return path;
    }

    public string WriteBlob(byte[] bytes)
    {
        var hash = Convert.ToHexString(SHA256.HashData(bytes));
        var directory = Path.Combine(Root, "clipboard"); Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, hash + ".bin");
        if (!File.Exists(path))
        {
            var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllBytes(temporary, bytes);
                try { File.Move(temporary, path, false); }
                catch (IOException) when (File.Exists(path)) { }
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
        return hash;
    }
    public byte[] ReadBlob(ClipboardFormatBlob blob)
    {
        if (blob.Hash is null || blob.Hash.Length != 64 || !System.Linq.Enumerable.All(blob.Hash, Uri.IsHexDigit) || blob.Length < 1 || blob.Length > 64 * 1024 * 1024)
            throw new InvalidDataException("Invalid clipboard asset.");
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
        Directory.CreateDirectory(directory);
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
        var bytes = new UTF8Encoding(false).GetBytes(payload);
        var current = File.Exists(path) ? File.ReadAllBytes(path) : null;
        if (current is null || !current.AsSpan().SequenceEqual(bytes))
            SettingsBundle.WriteAtomic(path, bytes);
        return path;
    }
    // No timed cleanup: another application may still be reading an exported file.
    // Removing an item never deletes a source file or an exported clipboard payload.
}
