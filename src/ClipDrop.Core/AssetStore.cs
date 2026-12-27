using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace ClipDrop.Core;

public sealed class AssetLease : IDisposable
{
    private AssetStore? _store;
    public string Path { get; }
    public bool Created { get; }
    internal AssetLease(AssetStore store, string path, bool created)
    {
        _store = store;
        Path = path;
        Created = created;
    }
    public void Dispose() => Interlocked.Exchange(ref _store, null)?.ReleaseLease(Path);
}

public sealed class AssetStore
{
    private readonly object _lifecycleGate = new();
    private readonly Dictionary<string, int> _activeLeases = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _uncommittedCreated = new(StringComparer.OrdinalIgnoreCase);

    public string Root { get; }
    public AssetStore(string root) { Root = Path.GetFullPath(root); Directory.CreateDirectory(Root); }

    public AssetLease AcquireLease(string path, bool created = false) =>
        AcquireLeaseInternal(path, created, trackUncommitted: created);

    private AssetLease AcquireLeaseInternal(string path, bool created, bool trackUncommitted)
    {
        var full = Path.GetFullPath(path);
        lock (_lifecycleGate)
        {
            _activeLeases[full] = _activeLeases.GetValueOrDefault(full) + 1;
            if (created && trackUncommitted) _uncommittedCreated.Add(full);
        }
        return new AssetLease(this, full, created);
    }

    private void CommitPath(string path)
    {
        var full = Path.GetFullPath(path);
        lock (_lifecycleGate) _uncommittedCreated.Remove(full);
    }

    internal void ReleaseLease(string fullPath)
    {
        lock (_lifecycleGate)
        {
            if (!_activeLeases.TryGetValue(fullPath, out var count)) return;
            if (count <= 1) _activeLeases.Remove(fullPath);
            else _activeLeases[fullPath] = count - 1;
        }
    }

    // Atomically releases a lease and deletes the file iff it was newly created
    // in this uncommitted cycle, is not referenced by state, and no other active lease remains.
    public bool ReleaseAndCleanupIfUnreferenced(AssetLease lease, Func<string, bool> isReferenced)
    {
        var full = Path.GetFullPath(lease.Path);
        lock (_lifecycleGate)
        {
            lease.Dispose();
            if (isReferenced(full))
            {
                _uncommittedCreated.Remove(full);
                return false;
            }
            if (_activeLeases.GetValueOrDefault(full) > 0) return false;
            if (!_uncommittedCreated.Contains(full)) return false;
            try
            {
                if (File.Exists(full)) File.Delete(full);
                _uncommittedCreated.Remove(full);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Keep in _uncommittedCreated so a subsequent cleanup pass retries once unlocked.
                return false;
            }
        }
    }

    public int CleanupPendingUncommitted(Func<string, bool> isReferenced)
    {
        var deleted = 0;
        lock (_lifecycleGate)
        {
            if (_uncommittedCreated.Count == 0) return 0;
            var pending = new List<string>(_uncommittedCreated);
            foreach (var full in pending)
            {
                if (isReferenced(full))
                {
                    _uncommittedCreated.Remove(full);
                    continue;
                }
                if (_activeLeases.GetValueOrDefault(full) > 0) continue;
                try
                {
                    if (File.Exists(full)) File.Delete(full);
                    _uncommittedCreated.Remove(full);
                    deleted++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Still locked; retain for a later retry.
                }
            }
        }
        return deleted;
    }

    public bool TryDeleteIfUnreferenced(string path, Func<string, bool> isReferenced)
    {
        var full = Path.GetFullPath(path);
        lock (_lifecycleGate)
        {
            if (isReferenced(full))
            {
                _uncommittedCreated.Remove(full);
                return false;
            }
            if (_activeLeases.GetValueOrDefault(full) > 0) return false;
            try
            {
                if (File.Exists(full)) File.Delete(full);
                _uncommittedCreated.Remove(full);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }
    }

    public string WriteImage(byte[] png, string extension = ".png") => WriteImage(png, extension, out _);
    public string WriteImage(byte[] png, string extension, out bool created)
    {
        using var lease = WriteImageCore(png, extension, trackUncommitted: false);
        created = lease.Created;
        return lease.Path;
    }

    public AssetLease WriteImageLeased(byte[] png, string extension = ".png") =>
        WriteImageCore(png, extension, trackUncommitted: true);

    private AssetLease WriteImageCore(byte[] png, string extension, bool trackUncommitted)
    {
        if (png is null || png.Length is 0 or > 64 * 1024 * 1024) throw new InvalidDataException("Invalid image asset size.");
        if (!MediaFiles.IsImage("image" + extension) || extension != Path.GetExtension(extension)) throw new InvalidDataException("Invalid image extension.");
        var hash = Convert.ToHexString(SHA256.HashData(png));
        var path = Path.Combine(Root, "img-" + hash + extension.ToLowerInvariant());
        // Acquire a lease BEFORE writing/verifying so concurrent uncommitted cleanup cannot delete this file.
        var lease = AcquireLease(path);
        try
        {
            var created = WriteVerified(path, hash, png);
            if (!trackUncommitted) CommitPath(path);
            if (!created) return lease;
            var createdLease = AcquireLeaseInternal(path, created: true, trackUncommitted);
            lease.Dispose();
            return createdLease;
        }
        catch
        {
            lease.Dispose();
            throw;
        }
    }

    public string WriteFigmaPng(byte[] bytes)
    {
        using var lease = WriteFigmaPngCore(bytes, trackUncommitted: false);
        return lease.Path;
    }

    public AssetLease WriteFigmaPngLeased(byte[] bytes) =>
        WriteFigmaPngCore(bytes, trackUncommitted: true);

    private AssetLease WriteFigmaPngCore(byte[] bytes, bool trackUncommitted)
    {
        var hash = Convert.ToHexString(SHA256.HashData(bytes));
        var path = Path.Combine(Root, "figma-" + hash + ".png");
        var lease = AcquireLease(path);
        try
        {
            var created = WriteVerified(path, hash, bytes);
            if (!trackUncommitted) CommitPath(path);
            if (!created) return lease;
            var createdLease = AcquireLeaseInternal(path, created: true, trackUncommitted);
            lease.Dispose();
            return createdLease;
        }
        catch
        {
            lease.Dispose();
            throw;
        }
    }

    public string WriteBlob(byte[] bytes)
    {
        using var lease = WriteBlobCore(bytes, out var hash, trackUncommitted: false);
        return hash;
    }

    public AssetLease WriteBlobLeased(byte[] bytes, out string hash) =>
        WriteBlobCore(bytes, out hash, trackUncommitted: true);

    private AssetLease WriteBlobCore(byte[] bytes, out string hash, bool trackUncommitted)
    {
        if (bytes.Length is 0 or > 64 * 1024 * 1024) throw new InvalidDataException("Invalid clipboard asset size.");
        hash = Convert.ToHexString(SHA256.HashData(bytes));
        var directory = Path.Combine(Root, "clipboard");
        RestorePaths.EnsureDirectory(Root, directory);
        var path = Path.Combine(directory, hash + ".bin");
        var lease = AcquireLease(path);
        try
        {
            var created = WriteVerified(path, hash, bytes);
            if (!trackUncommitted) CommitPath(path);
            if (!created) return lease;
            var createdLease = AcquireLeaseInternal(path, created: true, trackUncommitted);
            lease.Dispose();
            return createdLease;
        }
        catch
        {
            lease.Dispose();
            throw;
        }
    }

    private bool WriteVerified(string path, string hash, byte[] bytes)
    {
        RestorePaths.Check(Root);
        if (!RestorePaths.Exists(path))
        {
            var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    file.Write(bytes);
                try { File.Move(temporary, path); return true; }
                catch (IOException) when (File.Exists(path)) { } // verify the winning writer below
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
        RestorePaths.Check(path);
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                using var existing = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                if (existing.Length != bytes.Length || Convert.ToHexString(SHA256.HashData(existing)) != hash)
                    throw new InvalidDataException("Cached content has changed. Original preserved.");
                return false;
            }
            catch (IOException) when (attempt < 5)
            {
                Thread.Sleep(10 * (attempt + 1));
            }
        }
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
