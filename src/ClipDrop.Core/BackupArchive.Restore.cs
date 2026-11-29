using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;

namespace ClipDrop.Core;

// Metadata and assets are durable before the live shelf changes. Interrupted or
// cancelled preparations are intentionally retained, never time-cleaned. Only
// StateStore can commit this immutable preparation to its matching data root.
public sealed class PreparedBackupRestore : IDisposable
{
    private readonly List<(FileStream Stream, long Length)> _leases;
    private bool _disposed;
    internal byte[] Before { get; }
    internal byte[] After { get; }
    internal string Root { get; }
    public string RecoveryDirectory { get; }
    public BackupActionCounts Counts { get; }
    internal PreparedBackupRestore(string root, string directory, byte[] before, byte[] after, BackupActionCounts counts, List<(FileStream, long)>? leases = null)
    { Root = root; RecoveryDirectory = directory; Before = before; After = after; Counts = counts; _leases = leases ?? new(); }
    public bool Matches(byte[] current) => Before.AsSpan().SequenceEqual(current);
    public ShelfState ReadResult() => StateStore.ReadSnapshot(After);
    internal void CheckAssets()
    {
        if (_disposed) throw new InvalidOperationException("Restore preparation has already been closed.");
        foreach (var lease in _leases)
        {
            RestorePaths.EnsureDirectory(Root, Path.GetDirectoryName(lease.Stream.Name)!);
            RestorePaths.Check(lease.Stream.Name);
            if (lease.Stream.Length != lease.Length) throw new InvalidDataException("Prepared payload changed.");
        }
    }
    public void Dispose()
    {
        if (_disposed) return; _disposed = true;
        foreach (var lease in _leases) lease.Stream.Dispose();
    }
}

public static partial class BackupArchive
{
    public static PreparedBackupRestore PrepareRestore(string dataRoot, string path, byte[] currentSnapshot,
        BackupPreview inspected, BackupActionPreview plan, Action<BackupProgress>? progress = null, CancellationToken cancellation = default)
    {
        // Reuse one full verification for both choice validation and staging.
        currentSnapshot = currentSnapshot.ToArray();
        cancellation.ThrowIfCancellationRequested();
        CheckCurrentSnapshot(currentSnapshot, inspected);
        var verified = VerifyContents(path, cancellation);
        var checkedPlan = ValidatePlan(currentSnapshot, inspected, plan, verified, cancellation);
        if (checkedPlan.Add + checkedPlan.Replace + checkedPlan.Restore == 0)
            throw new InvalidOperationException("Choose at least one clip to restore.");
        var current = StateStore.ReadSnapshot(currentSnapshot);
        if (current.Items.Count + checkedPlan.Add + checkedPlan.Restore > 5000)
            throw new InvalidOperationException("Library limit reached (5000 clips). Skip some clips or free space first.");
        var selected = checkedPlan.Clips.Where(a => a.Action != BackupPlannedAction.Keep).Select(a => a.Id).ToHashSet(StringComparer.Ordinal);
        var incoming = verified.State.Items.Where(i => selected.Contains(i.Id)).ToArray();
        var receiptIds = current.Items.Concat(current.Trash.Select(t => t.Item)).Where(i => !selected.Contains(i.Id) && i.CaptureOrigin == "ShareX")
            .Select(i => i.CaptureReceiptId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (incoming.Any(i => i.CaptureOrigin == "ShareX" && receiptIds.Contains(i.CaptureReceiptId)))
            throw new InvalidDataException("A selected ShareX receipt already belongs to another current clip. Skip that clip before restoring.");
        var references = References(verified.SourceRoot, new ShelfState { Items = incoming.ToList() });
        var root = Path.GetFullPath(dataRoot);
        var transaction = Guid.NewGuid().ToString("N");
        var recovery = Path.Combine(root, "recovery", "restores", transaction);
        RestorePaths.EnsureDirectory(root, recovery);
        RestorePaths.WriteNew(Path.Combine(recovery, "before.json"), currentSnapshot);
        var assetDirectory = Path.Combine(root, "assets", "restored", transaction);
        RestorePaths.EnsureDirectory(root, assetDirectory);
        var destinations = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var blobs = incoming.Where(i => i.Clipboard is not null).SelectMany(i => i.Clipboard!.Formats)
            .Select(b => "assets/clipboard/" + b.Hash + ".bin").ToHashSet(StringComparer.OrdinalIgnoreCase);
        var leases = new List<(FileStream, long)>();
        try
        {
        long bytes = 0; var done = 0;
        // Reopened ZIP bytes are untrusted: bound its directory and recheck each
        // selected stream against the fully verified immutable manifest.
        using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            PreflightDirectory(file, cancellation); file.Position = 0;
            using var archive = new ZipArchive(file, ZipArchiveMode.Read);
            if (archive.Entries.Select(e => e.FullName).Distinct(StringComparer.OrdinalIgnoreCase).Count() != archive.Entries.Count)
                throw new InvalidDataException("Duplicate backup entries.");
            foreach (var reference in references)
            {
                cancellation.ThrowIfCancellationRequested();
                var expected = verified.Entries[reference.Name];
                var entry = archive.GetEntry(expected.Name) ?? throw new InvalidDataException("Restore payload disappeared.");
                if (entry.Length != expected.Length) throw new InvalidDataException("Restore payload length changed.");
                // Fresh generated filenames avoid archive-controlled Windows
                // device names, separators, long paths and extension collisions.
                var extension = Path.GetExtension(reference.Name);
                if (extension.Length > 16 || !extension.All(c => char.IsAsciiLetterOrDigit(c) || c == '.')) extension = ".bin";
                var staged = Path.Combine(assetDirectory, Guid.NewGuid().ToString("N") + extension);
                using (var input = entry.Open())
                using (var output = new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.WriteThrough))
                {
                    if (!CopyHash(input, output, expected.Length, cancellation).Equals(expected.Sha256, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("Restore payload checksum changed.");
                    output.Flush(true);
                }
                var destination = staged;
                if (blobs.Contains(reference.Name))
                {
                    var directory = Path.Combine(root, "assets", "clipboard"); RestorePaths.EnsureDirectory(root, directory);
                    destination = Path.Combine(directory, expected.Sha256.ToUpperInvariant() + ".bin");
                    void VerifyExistingBlob()
                    {
                        RestorePaths.Check(destination);
                        var existing = new FileStream(destination, FileMode.Open, FileAccess.Read, FileShare.Read);
                        leases.Add((existing, expected.Length));
                        if (existing.Length != expected.Length || !CopyHash(existing, null, expected.Length, cancellation).Equals(expected.Sha256, StringComparison.OrdinalIgnoreCase))
                            throw new InvalidDataException("An existing clipboard payload is damaged. It was kept unchanged.");
                        File.Delete(staged); // only this new, unused staging file
                    }
                    if (RestorePaths.Exists(destination)) VerifyExistingBlob();
                    else
                    {
                        try { File.Move(staged, destination); } // no overwrite of live content
                        catch (IOException) when (RestorePaths.Exists(destination)) { VerifyExistingBlob(); }
                    }
                }
                // On the Windows target, retain deny-write/deny-delete handles
                // from verification until commit. Large assets need no second
                // synchronous UI-thread hash pass or copy during metadata commit.
                if (leases.Count == 0 || leases[^1].Item1.Name != destination)
                    leases.Add((new FileStream(destination, FileMode.Open, FileAccess.Read, FileShare.Read), expected.Length));
                destinations.Add(reference.Name, destination);
                bytes += expected.Length; progress?.Invoke(new("Preparing", ++done, references.Length, bytes));
            }
        }
        foreach (var item in incoming)
        {
            if (item.OwnedAsset)
            {
                var name = Path.GetRelativePath(verified.SourceRoot, item.FilePath!).Replace(Path.DirectorySeparatorChar, '/');
                item.FilePath = destinations[name];
            }
            if (item.Clipboard is not null)
                foreach (var blob in item.Clipboard.Formats) blob.Hash = blob.Hash.ToUpperInvariant();
            // Membership belongs to CURRENT panels. New clips appear in Library;
            // selected Trash clips recover only their existing current memberships.
            item.HistoryOnly = false; item.IsPinned = false; item.PinOrder = 0;
        }
        var replacement = incoming.ToDictionary(i => i.Id, StringComparer.Ordinal);
        current.Items = current.Items.Select(i => replacement.GetValueOrDefault(i.Id, i)).ToList();
        var active = current.Items.Select(i => i.Id).ToHashSet(StringComparer.Ordinal);
        current.Items.AddRange(incoming.Where(i => !active.Contains(i.Id)));
        current.Trash.RemoveAll(t => selected.Contains(t.Item.Id));
        PanelSets.ApplyActive(current);
        // Canonical capture keeps the normal serializer/schema contract and
        // rejects receipt collisions, invalid stacks and future data before commit.
        var after = StateStore.EncodeSnapshot(current);
        _ = StateStore.ReadSnapshot(after);
        cancellation.ThrowIfCancellationRequested();
        RestorePaths.WriteNew(Path.Combine(recovery, "after.json"), after);
        return new(root, recovery, currentSnapshot.ToArray(), after, new(checkedPlan.Add, checkedPlan.Replace, checkedPlan.Restore, checkedPlan.Keep), leases);
        }
        catch { foreach (var lease in leases) lease.Item1.Dispose(); throw; }
    }

    public static PreparedBackupRestore PrepareUndo(PreparedBackupRestore restored, byte[] currentSnapshot)
    {
        if (!restored.After.AsSpan().SequenceEqual(currentSnapshot))
            throw new InvalidOperationException("Library changed since restoration. Undo is unavailable to preserve newer changes.");
        var recovery = Path.Combine(restored.Root, "recovery", "restores", Guid.NewGuid().ToString("N"));
        RestorePaths.EnsureDirectory(restored.Root, recovery);
        RestorePaths.WriteNew(Path.Combine(recovery, "before.json"), restored.After);
        RestorePaths.WriteNew(Path.Combine(recovery, "after.json"), restored.Before);
        return new(restored.Root, recovery, restored.After.ToArray(), restored.Before.ToArray(), restored.Counts);
    }
}
