using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace ClipDrop.Core;

public sealed record DownloadFile(string Path, string Name, long Length, DateTimeOffset AddedUtc)
{
    public string? Site { get; init; }
}
public sealed record DownloadSnapshot(DownloadFile[] Files, string? Notice = null, bool Settling = false)
{
    // Bounded menu only. Uninspected entries may no longer be on disk.
    public int AdditionalEntries { get; init; }
}

// A view of one folder, never an import, browser-history reader or file mutator.
public static class RecentDownloads
{
    public const int Maximum = 40;
    private static readonly string[] TemporarySuffixes = { ".crdownload", ".part", ".partial", ".tmp", ".download", ".opdownload" };
    public static bool IsTemporary(string name) => name.StartsWith('.') ||
        TemporarySuffixes.Any(suffix => name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));

    public static DownloadSnapshot Scan(string folder, CancellationToken cancellation = default, DateTimeOffset? now = null)
    {
        var clock = now ?? DateTimeOffset.UtcNow;
        var ready = new SortedSet<DownloadFile>(Comparer<DownloadFile>.Create((a, b) => {
            var stamp = a.AddedUtc.CompareTo(b.AddedUtc);
            return stamp != 0 ? stamp : StringComparer.OrdinalIgnoreCase.Compare(a.Path, b.Path);
        }));
        var settling = false; var visited = 0; var limited = false;
        try
        {
            if (LocalPathGuard.CheckSafeLocalEntry(folder, allowDirectory: true, out var safeFolder, out var folderAttrs) != LocalPathStatus.Safe ||
                (folderAttrs & FileAttributes.Directory) == 0)
                return new(Array.Empty<DownloadFile>(), "Folder unavailable · choose a folder in Settings");
            var options = new EnumerationOptions { RecurseSubdirectories = false, IgnoreInaccessible = true,
                AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint };
            foreach (var path in Directory.EnumerateFiles(safeFolder, "*", options))
            {
                cancellation.ThrowIfCancellationRequested();
                if (++visited > 50000) { limited = true; break; }
                if (IsTemporary(System.IO.Path.GetFileName(path))) continue;
                try
                {
                    var info = new FileInfo(path);
                    if (!info.Exists || info.Length == 0 || File.Exists(path + ".part") || File.Exists(path + ".crdownload")) continue;
                    var added = new DateTimeOffset(info.CreationTimeUtc > info.LastWriteTimeUtc ? info.CreationTimeUtc : info.LastWriteTimeUtc);
                    var age = clock - added;
                    if (age >= TimeSpan.Zero && age < TimeSpan.FromMilliseconds(800)) { settling = true; continue; }
                    if (added > clock) added = clock;
                    var entry = new DownloadFile(path, info.Name, info.Length, added);
                    ready.Add(entry); if (ready.Count > Maximum) ready.Remove(ready.Min!);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            // Check only the small newest set. Shared reads reject active Windows
            // writers without reading the payload or locking it after this scan.
            var files = ready.Reverse().Where(file => {
                cancellation.ThrowIfCancellationRequested();
                if (!LocalPathGuard.TryCheckSafeLocalEntry(file.Path, allowDirectory: false, out var safePath, out _)) return false;
                try { using var input = new FileStream(safePath, FileMode.Open, FileAccess.Read, FileShare.Read); return input.Length == file.Length; }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
            }).ToArray();
            return new(files, limited ? "Large folder · showing recent files from the scanned entries" : null, settling);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        { return new(Array.Empty<DownloadFile>(), "Folder unavailable · retry or choose another folder"); }
    }
}
