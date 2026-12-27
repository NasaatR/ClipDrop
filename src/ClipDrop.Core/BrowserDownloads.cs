using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace ClipDrop.Core;

public sealed record BrowserDownload(string Path, DateTimeOffset CompletedUtc,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Site = null);

public enum BrowserCommitStatus { Applied, Duplicate, Superseded, ProfileLimit }
public readonly record struct BrowserReceipt(long Revision, BrowserCommitStatus Status)
{
    public bool Changed => Status == BrowserCommitStatus.Applied;
    public bool Duplicate => Status == BrowserCommitStatus.Duplicate;
    internal bool AsChange() => Status == BrowserCommitStatus.ProfileLimit
        ? throw new InvalidDataException("Too many connected browser profiles.") : Changed;
}

public sealed class BrowserCatalogBusyException : IOException
{
    internal BrowserCatalogBusyException() : base("Browser catalog busy.") { }
}

public sealed class BrowserDownloadMessage
{
    public int Version { get; set; }
    public string Type { get; set; } = "";
    public string ProfileId { get; set; } = "";
    public long Revision { get; set; }
    public DateTimeOffset CapturedUtc { get; set; }
    [JsonRequired]
    public BrowserDownload[] Files { get; set; } = Array.Empty<BrowserDownload>();
}

// A separate, disposable catalog. Never opens Chrome's History database, writes
// shelf.json, imports payloads or records browsing/source URLs.
public static class BrowserDownloads
{
    public const string HostName = "com.nasaat.clipdrop.downloads";
    public const string ExtensionId = "iedbmkchlbjjabmopniipnffmdjdpmmn";
    public const string Origin = "chrome-extension://" + ExtensionId + "/";
    public const int MaximumBytes = 512 * 1024, MaximumEntries = 200, MaximumProfiles = 16;
    // Do not persist ignored URL fields, ambiguous keys or coerced revision strings.
    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase, MaxDepth = 8,
        AllowDuplicateProperties = false, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };
    public const long MaxRevision = 9_007_199_254_740_991L; // JavaScript safe integer

    private static readonly HashSet<string> ReservedDeviceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$", "CLOCK$",
        "COM0", "LPT0", "COM¹", "COM²", "COM³", "LPT¹", "LPT²", "LPT³",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    public static bool HasReservedDeviceSegment(string path)
    {
        foreach (var segment in path.Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var trimmed = segment.TrimEnd(' ', '.');
            if (trimmed.Length == 0) continue;
            var dot = trimmed.IndexOf('.');
            var stem = dot >= 0 ? trimmed[..dot].TrimEnd(' ') : trimmed;
            if (ReservedDeviceNames.Contains(stem)) return true;
        }
        return false;
    }

    // Validate Windows syntax independently of the OS running the tests. Never probe
    // remote/device namespaces, stream suffixes or ambiguous normalized segments.
    public static bool IsLocalWindowsPath(string? path)
    {
        if (path is not { Length: >= 4 and <= 4096 } || !char.IsAsciiLetter(path[0]) ||
            path[1] != ':' || path[2] is not ('\\' or '/') || HasReservedDeviceSegment(path)) return false;
        var start = 3;
        for (var i = 3; i <= path.Length; i++)
        {
            if (i == path.Length || path[i] is '\\' or '/')
            {
                if (i == start || path[i - 1] is ' ' or '.') return false;
                start = i + 1;
                continue;
            }
            if (char.IsControl(path[i]) || path[i] is '<' or '>' or ':' or '"' or '|' or '?' or '*') return false;
            if (char.IsSurrogate(path[i]))
            {
                if (!char.IsSurrogatePair(path, i)) return false;
                i++;
            }
        }
        return true;
    }

    // Only the optional opt-in site field crosses the routing boundary. It is
    // already normalized by Chrome. No URLs, IPs, ports, credentials or paths.
    public static bool IsValidSite(string? site)
    {
        if (site is not { Length: >= 3 and <= 253 }) return false;
        var labels = site.Split('.');
        return labels.Length > 1 && !labels[^1].All(char.IsAsciiDigit) &&
            labels.All(label => label.Length is > 0 and <= 63 && label[0] != '-' && label[^1] != '-' &&
                label.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-'));
    }

    public static void Validate(BrowserDownloadMessage message)
    {
        if (message.Version != 1 || message.Type != "downloads" || message.ProfileId is not { Length: 36 } || !Guid.TryParseExact(message.ProfileId, "D", out _) ||
            message.Revision is <= 0 or > MaxRevision || message.CapturedUtc < DateTimeOffset.UnixEpoch || message.CapturedUtc > DateTimeOffset.UtcNow.AddMinutes(5) ||
            message.Files is null || message.Files.Length > MaximumEntries || message.Files.Any(f => f is null ||
                f.Site is not null && !IsValidSite(f.Site) ||
                string.IsNullOrWhiteSpace(f.Path) || f.Path.Length > 4096 || f.Path.Any(char.IsControl) ||
                f.CompletedUtc < DateTimeOffset.UnixEpoch || f.CompletedUtc > message.CapturedUtc.AddMinutes(5)))
            throw new InvalidDataException("Invalid browser downloads message.");
    }

    private static readonly UTF8Encoding WireEncoding = new(false, true);

    // Check the whole payload, including JSON fields that might not be decoded
    // by a reader. Transport framing never inherits the console code page.
    private static void CheckWireBytes(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length is 0 or > MaximumBytes) throw new InvalidDataException("Browser message exceeds its limit.");
        if (bytes.StartsWith(Encoding.UTF8.Preamble)) throw new InvalidDataException("Unexpected byte order mark.");
        try { _ = WireEncoding.GetCharCount(bytes); }
        catch (DecoderFallbackException e) { throw new InvalidDataException("Malformed UTF-8.", e); }
    }

    public static async Task<byte[]> ReadFrame(Stream input, CancellationToken cancellation)
    {
        var header = new byte[4]; await input.ReadExactlyAsync(header, cancellation);
        var length = BinaryPrimitives.ReadUInt32LittleEndian(header);
        if (length is 0 or > MaximumBytes) throw new InvalidDataException("Browser message exceeds its limit.");
        var bytes = new byte[length]; await input.ReadExactlyAsync(bytes, cancellation);
        CheckWireBytes(bytes);
        return bytes;
    }
    public static async Task WriteFrame(Stream output, ReadOnlyMemory<byte> bytes, CancellationToken cancellation)
    {
        CheckWireBytes(bytes.Span); // reject before emitting even the header
        var header = new byte[4]; BinaryPrimitives.WriteUInt32LittleEndian(header, (uint)bytes.Length);
        await output.WriteAsync(header, cancellation); await output.WriteAsync(bytes, cancellation); await output.FlushAsync(cancellation);
    }
    public static BrowserDownloadMessage Decode(byte[] bytes)
    {
        CheckWireBytes(bytes);
        var message = JsonSerializer.Deserialize<BrowserDownloadMessage>(bytes, Json) ?? throw new InvalidDataException("Missing browser message.");
        Validate(message); return message;
    }
    // The host accepts only the same drive-qualified, completed paths as Chrome.
    // Scan still filters individual invalid rows from pre-upgrade catalogs.
    public static bool SaveFromChrome(string folder, byte[] bytes) => CommitFromChrome(folder, bytes).AsChange();

    // A replay of the exact committed frame is a positive acknowledgement.
    // A different message at the same revision is never acknowledged as saved.
    public static BrowserReceipt CommitFromChrome(string folder, byte[] bytes)
    {
        var message = Decode(bytes);
        foreach (var file in message.Files)
        {
            var name = file.Path[(1 + Math.Max(file.Path.LastIndexOf('/'), file.Path.LastIndexOf('\\')))..];
            if (!IsLocalWindowsPath(file.Path) || RecentDownloads.IsTemporary(name))
                throw new InvalidDataException("Invalid completed download path.");
        }
        return SaveValidated(folder, message, bytes);
    }
    public static bool Save(string folder, byte[] bytes) => SaveValidated(folder, Decode(bytes), bytes).AsChange();

    private static BrowserReceipt SaveValidated(string folder, BrowserDownloadMessage message, byte[] bytes)
    {
        // Keep the entire check/admit/replace critical section on one thread.
        // Direct callers, independent Chrome profiles and short-lived hosts share it.
        using var mutex = new Mutex(false, @"Local\NasaatR.ClipDrop.BrowserDownloads");
        bool owned;
        try { owned = mutex.WaitOne(3000); }
        catch (AbandonedMutexException) { owned = true; }
        if (!owned) throw new BrowserCatalogBusyException();
        try { return SaveLocked(folder, message, bytes); }
        finally { mutex.ReleaseMutex(); }
    }

    private static BrowserReceipt SaveLocked(string folder, BrowserDownloadMessage message, byte[] bytes)
    {
        Directory.CreateDirectory(folder);
        RestorePaths.Check(folder);
        var path = System.IO.Path.Combine(folder, message.ProfileId.ToLowerInvariant() + ".json");
        if (RestorePaths.Exists(path))
        {
            RestorePaths.Check(path);
            // Never replace a newer snapshot after a delayed native process.
            try
            {
                var current = ReadBounded(path);
                var previous = Decode(current);
                if (previous.ProfileId.Equals(message.ProfileId, StringComparison.OrdinalIgnoreCase) &&
                    previous.Revision >= message.Revision)
                    return new(previous.Revision, current.AsSpan().SequenceEqual(bytes)
                        ? BrowserCommitStatus.Duplicate : BrowserCommitStatus.Superseded);
            }
            catch (Exception ex) when (ex is InvalidDataException or JsonException) { /* disposable catalog: a valid fresh sync repairs it */ }
        }
        else if (Directory.EnumerateFiles(folder, "*.json").Take(MaximumProfiles).Count() >= MaximumProfiles)
            return new(0, BrowserCommitStatus.ProfileLimit);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            RestorePaths.WriteNew(temporary, bytes); // flush the staged contents before atomic publication
            File.Move(temporary, path, true);
        }
        catch
        {
            try { File.Delete(temporary); }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
            throw;
        }
        return new(message.Revision, BrowserCommitStatus.Applied);
    }
    private static byte[] ReadBounded(string path)
    {
        RestorePaths.Check(path);
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        var length = stream.Length;
        if (length is 0 or > MaximumBytes) throw new InvalidDataException("Browser catalog exceeds its limit.");
        var bytes = GC.AllocateUninitializedArray<byte>((int)length);
        stream.ReadExactly(bytes);
        if (stream.ReadByte() != -1) throw new InvalidDataException("Browser catalog changed.");
        return bytes;
    }
    // Routing needs all profile entries, not only the first screen of ready
    // files. Callers must still validate availability and safety before use.
    public static BrowserDownload[] ReadCandidates(string folder, CancellationToken cancellation = default) =>
        ReadCatalog(folder, cancellation, true, out _, out _);

    // A caller that can surface partial availability may process healthy
    // profiles while retrying the damaged or temporarily unreadable ones.
    public static BrowserDownload[] ReadCandidates(string folder, out bool damaged, CancellationToken cancellation = default) =>
        ReadCatalog(folder, cancellation, false, out _, out damaged);

    private static BrowserDownload[] ReadCatalog(string folder, CancellationToken cancellation, bool strict,
        out int profiles, out bool damaged)
    {
        profiles = 0; damaged = false;
        cancellation.ThrowIfCancellationRequested();
        var folderStatus = LocalPathGuard.CheckSafeLocalEntry(folder, allowDirectory: true, out var safeFolder, out var folderAttrs);
        if (folderStatus == LocalPathStatus.Missing) return [];
        if (folderStatus == LocalPathStatus.Unsafe || (folderAttrs & FileAttributes.Directory) == 0)
            throw new InvalidDataException("Chrome catalog folder is redirected or invalid.");
        var candidates = new Dictionary<string, BrowserDownload>(StringComparer.OrdinalIgnoreCase);
        RestorePaths.Check(safeFolder);
        foreach (var path in Directory.EnumerateFiles(safeFolder, "*.json").Take(MaximumProfiles))
        {
            cancellation.ThrowIfCancellationRequested();
            try
            {
                var message = Decode(ReadBounded(path));
                if (!string.Equals(System.IO.Path.GetFileNameWithoutExtension(path), message.ProfileId, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Browser profile mismatch.");
                profiles++;
                foreach (var entry in message.Files)
                {
                    if (OperatingSystem.IsWindows() && !IsLocalWindowsPath(entry.Path)) continue;
                    var key = OperatingSystem.IsWindows() ? entry.Path.Replace('/', '\\') : entry.Path;
                    if (!candidates.TryGetValue(key, out var previous) || previous.CompletedUtc < entry.CompletedUtc)
                        candidates[key] = entry with { Path = key };
                }
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException)
            {
                if (strict) throw;
                damaged = true;
            }
        }
        return candidates.Values.OrderByDescending(f => f.CompletedUtc).ThenBy(f => f.Path, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public static DownloadSnapshot Scan(string folder, CancellationToken cancellation = default)
    {
        try
        {
            var candidates = ReadCatalog(folder, cancellation, false, out var profiles, out var damaged);
            var ready = new List<DownloadFile>();
            var remaining = candidates.Length; var settling = false;
            foreach (var file in candidates)
            {
                cancellation.ThrowIfCancellationRequested();
                if (ready.Count == RecentDownloads.Maximum) break;
                remaining--;
                if (!LocalPathGuard.TryCheckSafeLocalEntry(file.Path, allowDirectory: false, out var safePath, out var attrs) ||
                    HasReservedDeviceSegment(safePath) ||
                    RecentDownloads.IsTemporary(System.IO.Path.GetFileName(safePath)) ||
                    (attrs & (FileAttributes.Directory | FileAttributes.System | FileAttributes.Device | FileAttributes.ReparsePoint)) != 0) continue;
                try
                {
                    var name = System.IO.Path.GetFileName(safePath);
                    // Chrome says completed; verify availability now, including a
                    // zero-byte completed file, without reading its contents.
                    using var stream = new FileStream(safePath, FileMode.Open, FileAccess.Read, FileShare.Read);
                    ready.Add(new(safePath, name, stream.Length, file.CompletedUtc) { Site = file.Site });
                }
                catch (IOException) { settling = true; } // another process may still be closing the finished download
                catch (Exception ex) when (ex is UnauthorizedAccessException or ArgumentException or NotSupportedException) { }
            }
            return new(ready.ToArray(), damaged ? "Some Chrome data is unavailable · open the companion and Sync now" :
                profiles == 0 ? "Connect Chrome to show downloads from every folder" : null, settling || damaged)
                { AdditionalEntries = remaining };
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        { return new(Array.Empty<DownloadFile>(), "Chrome data unavailable · open the companion and Sync now", true); }
    }
}
