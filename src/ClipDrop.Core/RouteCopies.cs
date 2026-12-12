using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;

namespace ClipDrop.Core;

public sealed record RoutingResult(int Copied, int Pending, string? FirstIssue);

// File I/O is deliberately separate from both the native host and the WPF
// dispatcher. A replay has the same path + completion identity across profiles.
// A receipt is committed before the next publish can start. If interrupted
// after publish, the recorded collision slot identifies the file to verify.
public static class RouteCopies
{
    private const int Capacity = 2 * BrowserDownloads.MaximumProfiles * BrowserDownloads.MaximumEntries;
    private const int LastSlot = 9999;
    private const int Done = -1;
    private static string Digest(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    private static string Key(BrowserDownload item) =>
        Digest(Path.GetFullPath(item.Path).ToUpperInvariant() + "\n" + item.CompletedUtc.UtcTicks.ToString(CultureInfo.InvariantCulture));

    private static void CheckLocal(string path)
    {
        if (!SiteRouting.LocalSyntax(path) || !Path.IsPathFullyQualified(path))
            throw new InvalidDataException("A local path is required.");
        if (OperatingSystem.IsWindows() && new DriveInfo(Path.GetPathRoot(path)!).DriveType is not (DriveType.Fixed or DriveType.Removable))
            throw new InvalidDataException("A local drive is required.");
        // Walk from the root so even intermediate junctions are rejected before
        // consulting anything through them.
        var parts = new Stack<string>();
        for (string? part = Path.GetFullPath(path); part is not null; part = Path.GetDirectoryName(part))
            parts.Push(part);
        while (parts.TryPop(out var component)) RestorePaths.Check(component);
    }

    public static void CheckFolder(string folder)
    {
        CheckLocal(folder);
        if (!Directory.Exists(folder)) throw new InvalidDataException("Choose an existing folder.");
    }

    public static RoutingResult Process(string dataRoot, IReadOnlyList<SiteRoute> routes, DateTimeOffset? since,
        IReadOnlyList<BrowserDownload> candidates, CancellationToken cancellation = default)
    {
        cancellation.ThrowIfCancellationRequested();
        if (since is null || routes.Count == 0) return new(0, 0, null);
        SiteRouting.Validate(routes);
        if (candidates.Count > Capacity / 2 || since < DateTimeOffset.UnixEpoch)
            throw new InvalidDataException("Invalid site routing batch.");
        var now = DateTimeOffset.UtcNow;
        var batch = candidates.Where(f => f.CompletedUtc > since.Value && f.CompletedUtc <= now &&
            MediaFiles.IsImage(f.Path) && !RecentDownloads.IsTemporary(Path.GetFileName(f.Path)) &&
            SiteRouting.LocalSyntax(f.Path) && Path.IsPathFullyQualified(f.Path) && SiteRouting.Match(routes, f.Site) != null)
            .OrderBy(f => f.CompletedUtc).ThenBy(f => f.Path, StringComparer.OrdinalIgnoreCase).ToArray();
        if (batch.Length == 0) return new(0, 0, null);

        var root = Path.GetFullPath(dataRoot);
        CheckFolder(root);
        using var mutex = new Mutex(false, "ClipDrop.RouteCopies." + Digest(root.ToUpperInvariant())[..24]);
        bool owned;
        try { owned = mutex.WaitOne(TimeSpan.FromSeconds(3)); }
        catch (AbandonedMutexException) { owned = true; }
        if (!owned) throw new IOException("Site routing is busy.");
        try { return CopyBatch(root, routes, batch, cancellation); }
        finally { mutex.ReleaseMutex(); }
    }

    private static RoutingResult CopyBatch(string root, IReadOnlyList<SiteRoute> routes, BrowserDownload[] batch, CancellationToken token)
    {
        var path = Path.Combine(root, "site-routing-v1.json");
        var receipts = new Dictionary<string, int>();
        if (RestorePaths.Exists(path))
        {
            RestorePaths.Check(path);
            using var document = SnapshotJson.Open(SettingsBundle.ReadBounded(path, 1024 * 1024), 2);
            receipts = document.RootElement.Deserialize<Dictionary<string, int>>() ??
                throw new InvalidDataException("Empty site routing history.");
            if (receipts.Count > Capacity || receipts.Any(p => p.Key.Length != 64 || !p.Key.All(Uri.IsHexDigit) ||
                p.Value is < Done or > LastSlot))
                throw new InvalidDataException("Invalid site routing history.");
        }

        // Twice the maximum active catalog. Rotate only inactive confirmations,
        // never a pending transaction or a receipt still visible to this scan.
        var active = batch.Select(Key).ToHashSet(StringComparer.Ordinal);
        var required = receipts.Count + active.Count(id => !receipts.ContainsKey(id)) - Capacity;
        if (required > 0)
        {
            foreach (var old in receipts.Where(p => p.Value == Done && !active.Contains(p.Key)).Take(required).ToArray())
                receipts.Remove(old.Key);
            if (receipts.Count + active.Count(id => !receipts.ContainsKey(id)) > Capacity)
                throw new IOException("Site routing history is full.");
        }
        void Persist() => SettingsBundle.WriteAtomic(path, JsonSerializer.SerializeToUtf8Bytes(receipts));
        var nextSlot = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var copied = 0; var pending = 0;
        string? issue = null;
        try
        {
            foreach (var file in batch)
            {
                token.ThrowIfCancellationRequested();
                var id = Key(file);
                var resumed = receipts.TryGetValue(id, out var slot);
                if (resumed && slot == Done) continue;
                var rule = SiteRouting.Match(routes, file.Site)!;
                try
                {
                    Copy(file, rule, resumed ? slot : null, nextSlot, index => { receipts[id] = index; Persist(); }, token);
                    receipts[id] = Done;
                    copied++;
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
                {
                    pending++;
                    issue ??= ex switch
                    {
                        DirectoryNotFoundException => "Check the destination folder",
                        FileNotFoundException => "Check the original image",
                        UnauthorizedAccessException => "Check folder permissions",
                        InvalidDataException => "Check the image and the local folder",
                        _ => "Check free space and close files in use"
                    };
                }
            }
        }
        finally { if (copied > 0) Persist(); }
        return new(copied, pending, issue);
    }

    private static void Copy(BrowserDownload item, SiteRoute rule, int? pending, Dictionary<string, int> nextSlot, Action<int> reserve, CancellationToken token)
    {
        CheckFolder(rule.Folder);
        CheckLocal(item.Path);
        var info = new FileInfo(item.Path);
        if ((info.Attributes & (FileAttributes.Directory | FileAttributes.System | FileAttributes.Device | FileAttributes.Hidden)) != 0 ||
            info.Length == 0 || info.LastWriteTimeUtc > item.CompletedUtc.UtcDateTime.AddSeconds(5))
            throw new InvalidDataException("The original image is empty, protected or has changed.");
        using var source = new FileStream(item.Path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var name = SiteRouting.FileName(rule.Template, item.Site!, info.Name, item.CompletedUtc);
        var stem = Path.GetFileNameWithoutExtension(name);
        string Target(int index) => Path.Combine(rule.Folder, index == 0 ? name :
            stem + " (" + index.ToString(CultureInfo.InvariantCulture) + ")" + Path.GetExtension(name));

        if (pending.HasValue && RestorePaths.Exists(Target(pending.Value)))
        {
            var existing = Target(pending.Value);
            CheckLocal(existing);
            using var target = new FileStream(existing, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (source.Length == target.Length && SHA256.HashData(source).AsSpan().SequenceEqual(SHA256.HashData(target)))
                return;
            throw new InvalidDataException("An interrupted copy has changed. Both files were preserved.");
        }
        var temporary = Path.Combine(rule.Folder, ".clipdrop-" + Guid.NewGuid().ToString("N") + ".tmp");
        token.ThrowIfCancellationRequested();
        // Keep platform copy semantics, including Windows attachment metadata.
        // Only our completed staging file can be removed or renamed.
        File.Copy(item.Path, temporary, false);
        var staged = true;
        try
        {
            var baseName = Target(0);
            for (var index = pending ?? nextSlot.GetValueOrDefault(baseName); index <= LastSlot; index++)
            {
                token.ThrowIfCancellationRequested();
                var destination = Target(index);
                if (RestorePaths.Exists(destination)) continue;
                reserve(index);
                CheckFolder(rule.Folder);
                token.ThrowIfCancellationRequested();
                try
                {
                    File.Move(temporary, destination, false);
                    staged = false;
                    nextSlot[baseName] = index + 1;
                    return;
                }
                catch (IOException) when (RestorePaths.Exists(destination)) { }
            }
            throw new IOException("No free filename in the selected folder.");
        }
        finally
        {
            if (staged)
            {
                try { CheckLocal(temporary); File.Delete(temporary); }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { }
            }
        }
    }
}
