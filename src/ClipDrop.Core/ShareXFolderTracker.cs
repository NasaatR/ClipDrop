using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace ClipDrop.Core;

public sealed record ShareXFileStamp(string Path, long Length, long ModifiedTicks)
{
    public string Stamp => Length + ":" + ModifiedTicks;
    public string SourceIdentity => System.IO.Path.GetFullPath(Path).ToUpperInvariant() + "\n" + ModifiedTicks;
    public static ShareXFileStamp Read(string path)
    {
        var status = LocalPathGuard.CheckSafeLocalEntry(path, allowDirectory: false, out var normalized, out _);
        if (status == LocalPathStatus.Unsafe) throw new InvalidDataException("Redirected screenshot files are unsupported.");
        if (status == LocalPathStatus.Missing) throw new FileNotFoundException("Screenshot is unavailable.", path);
        var file = new FileInfo(normalized);
        return new(file.FullName, file.Length, file.LastWriteTimeUtc.Ticks);
    }
}

// Remember accepted file versions independently of clip deletion. Reopening
// ClipDrop must never resurrect an intentionally removed screenshot.
public sealed class ShareXFolderTracker
{
    private static readonly System.Collections.Generic.HashSet<string> ScreenshotExtensions = new(StringComparer.OrdinalIgnoreCase) {
        ".png", ".jpg", ".jpeg", ".jfif", ".webp", ".bmp", ".gif", ".avif", ".heic", ".heif"
    };
    private sealed class Journal
    {
        public int Version { get; set; } = 1;
        public string Folder { get; set; } = "";
        public DateTimeOffset SinceUtc { get; set; }
        public Dictionary<string, string> Accepted { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }
    private readonly string _journalPath;
    private readonly Journal _journal;
    public string Folder => _journal.Folder;
    public DateTimeOffset SinceUtc => _journal.SinceUtc;
    public ShareXFolderTracker(string dataRoot, string folder, DateTimeOffset sinceUtc)
    {
        _journalPath = Path.Combine(dataRoot, "sharex-folder-journal.json");
        _journal = new Journal { Folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)), SinceUtc = sinceUtc };
        if (!File.Exists(_journalPath)) return;
        using var input = File.OpenRead(_journalPath);
        if (input.Length > 32 * 1024 * 1024) throw new InvalidDataException("ShareX folder journal is too large; its recovery file was kept.");
        var previous = JsonSerializer.Deserialize<Journal>(input) ?? throw new InvalidDataException("ShareX folder journal is empty.");
        if (previous.Version != 1 || previous.Folder is null || previous.Accepted is null || previous.Accepted.Count > 50000 ||
            previous.Accepted.Any(p => p.Key.Length > 32767 || p.Value is null || p.Value.Length > 80))
            throw new InvalidDataException("ShareX folder journal is invalid; its recovery file was kept.");
        if (string.Equals(previous.Folder, _journal.Folder, StringComparison.OrdinalIgnoreCase) && previous.SinceUtc == sinceUtc)
        {
            var accepted = new Dictionary<string, string>(previous.Accepted.Count, StringComparer.OrdinalIgnoreCase);
            foreach (var pair in previous.Accepted)
                if (!accepted.TryAdd(pair.Key, pair.Value))
                    throw new InvalidDataException("ShareX folder journal has duplicate paths; its recovery file was kept.");
            _journal.Accepted = accepted;
        }
    }
    public ShareXFileStamp[] Candidates(Func<bool>? cancelled = null)
    {
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint, MaxRecursionDepth = 32 };
        var folderStatus = LocalPathGuard.CheckSafeLocalEntry(Folder, allowDirectory: true, out var safeFolder, out var folderAttrs);
        if (folderStatus == LocalPathStatus.Unsafe) throw new InvalidDataException("Choose the actual local screenshots folder, not a redirected link.");
        if (folderStatus != LocalPathStatus.Safe || (folderAttrs & FileAttributes.Directory) == 0)
            throw new DirectoryNotFoundException("Screenshots folder is unavailable.");
        var result = new List<ShareXFileStamp>(); var count = 0;
        foreach (var path in Directory.EnumerateFiles(safeFolder, "*", options))
        {
            if (cancelled?.Invoke() == true) return Array.Empty<ShareXFileStamp>();
            if (++count > 50000) throw new IOException("Screenshots folder exceeds 50,000 files. Select a smaller capture folder or use the direct ShareX Action.");
            if (!ScreenshotExtensions.Contains(Path.GetExtension(path))) continue;
            try
            {
                var stamp = ShareXFileStamp.Read(path);
                if (stamp.ModifiedTicks >= SinceUtc.UtcTicks && stamp.Length > 0 &&
                    (!_journal.Accepted.TryGetValue(stamp.Path, out var accepted) || accepted != stamp.Stamp)) result.Add(stamp);
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException or IOException or UnauthorizedAccessException or InvalidDataException) { } // Transient, locked, renamed or redirected files are skipped without aborting the rest of the scan.
        }
        return result.OrderBy(p => p.ModifiedTicks).ThenBy(p => p.Path, StringComparer.OrdinalIgnoreCase).ToArray();
    }
    public void Accept(ShareXFileStamp stamp) => Accept(new[] { stamp });
    public void Accept(System.Collections.Generic.IReadOnlyList<ShareXFileStamp> stamps)
    {
        var next = new Dictionary<string, string>(_journal.Accepted, StringComparer.OrdinalIgnoreCase);
        foreach (var stamp in stamps)
        {
            var relative = Path.GetRelativePath(Folder, stamp.Path);
            if (Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                throw new InvalidDataException("Screenshot is outside the selected folder.");
            next[stamp.Path] = stamp.Stamp;
        }
        if (next.Count > 50000)
            throw new IOException("ShareX folder journal is full. Choose a new screenshot folder or use the direct Action.");
        var snapshot = new Journal { Folder = Folder, SinceUtc = SinceUtc, Accepted = next };
        SettingsBundle.WriteAtomic(_journalPath, JsonSerializer.SerializeToUtf8Bytes(snapshot));
        _journal.Accepted = next;
    }
}
