using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;

namespace ClipDrop.Core;

public sealed record ShareXReceipt(int Version, string Id, string Title, string Extension, int Length, string Sha256, DateTimeOffset ReceivedUtc);

// Producers write only immutable, owned payloads/receipts. The desktop session
// alone writes shelf.json. Acknowledgement follows successful state persistence.
public sealed class ShareXInbox
{
    public const int MaximumImageBytes = 64 * 1024 * 1024;
    public const int MaximumPending = 128;
    public const long MaximumPendingBytes = 256L * 1024 * 1024;
    private static readonly string[] Extensions = { ".png", ".jpg", ".jpeg", ".webp", ".bmp", ".gif", ".avif", ".heif" };
    private readonly string _root, _inbox, _assets, _mutexName;
    public string DirectoryPath => _inbox;
    public ShareXInbox(string root)
    {
        _root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)); _inbox = Path.Combine(_root, "sharex-inbox"); _assets = Path.Combine(_root, "assets", "sharex");
        _mutexName = "ClipDrop.ShareX." + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(_root.ToUpperInvariant())))[..24];
    }
    private T Locked<T>(Func<T> action)
    {
        using var mutex = new Mutex(false, _mutexName); var owned = false;
        try
        {
            try { owned = mutex.WaitOne(TimeSpan.FromSeconds(3)); } catch (AbandonedMutexException) { owned = true; }
            if (!owned) throw new IOException("ShareX intake is busy. Retry the action.");
            return action();
        }
        finally { if (owned) mutex.ReleaseMutex(); }
    }
    private void EnsureRoot()
    {
        if (!RestorePaths.Exists(_root)) Directory.CreateDirectory(_root);
        CheckPath(_root);
    }
    public bool IsPaused => File.Exists(Path.Combine(_root, "sharex-paused"));
    public void SetPaused(bool paused) => Locked(() => {
        EnsureRoot();
        var path = Path.Combine(_root, "sharex-paused");
        if (paused) SettingsBundle.WriteAtomic(path, Encoding.UTF8.GetBytes("Paused\n"));
        else if (File.Exists(path)) File.Delete(path);
        return true;
    });
    public ShareXReceipt Enqueue(byte[] bytes, string extension, string title, string sourceIdentity, Func<bool> enabled)
    {
        if (bytes.Length is < 1 or > MaximumImageBytes || !Extensions.Contains(extension))
            throw new InvalidDataException("Unsupported screenshot payload.");
        if (string.IsNullOrWhiteSpace(title) || string.IsNullOrEmpty(sourceIdentity) || sourceIdentity.Length > 65536)
            throw new InvalidDataException("Invalid screenshot source identity.");
        var hash = Convert.ToHexString(SHA256.HashData(bytes));
        var key = SHA256.HashData(Encoding.UTF8.GetBytes(sourceIdentity + "\n" + hash));
        var id = new Guid(key.AsSpan(0, 16)).ToString("N");
        var receipt = new ShareXReceipt(1, id, title.Length > 120 ? title[..120] : title, extension, bytes.Length, hash, DateTimeOffset.UtcNow);
        return Locked(() => {
            if (IsPaused || !enabled()) throw new InvalidOperationException("ShareX imports are paused. Enable them in ClipDrop settings.");
            EnsureRoot(); RestorePaths.EnsureDirectory(_root, _inbox); RestorePaths.EnsureDirectory(_root, _assets);
            CheckPath(_inbox); CheckPath(_assets);
            var path = ReceiptPath(id);
            if (File.Exists(path)) { var existing = Read(id); return existing.Receipt; }
            var pending = PendingIds(); long total = 0;
            foreach (var pendingId in pending)
            {
                try { total += ReadHeader(pendingId).Length; }
                catch (Exception ex) when (ex is InvalidDataException or JsonException or IOException)
                { total += MaximumImageBytes; } // Retain corrupt receipts with conservative backpressure.
            }
            if (pending.Length >= MaximumPending || total + bytes.Length > MaximumPendingBytes)
                throw new IOException("ShareX inbox is full. Open ClipDrop and resolve the intake error before retrying.");
            var asset = AssetPath(receipt);
            if (File.Exists(asset)) VerifyPayload(receipt, ReadBytes(asset, MaximumImageBytes));
            else SettingsBundle.WriteAtomic(asset, bytes, false);
            SettingsBundle.WriteAtomic(path, JsonSerializer.SerializeToUtf8Bytes(receipt), false);
            return receipt;
        });
    }
    public string[] PendingIds()
    {
        if (!Directory.Exists(_inbox)) return Array.Empty<string>();
        CheckPath(_inbox);
        var paths = Directory.EnumerateFiles(_inbox, "*.json").Take(MaximumPending + 1).ToArray();
        if (paths.Length > MaximumPending) throw new InvalidDataException("ShareX inbox exceeds its receipt limit.");
        return paths.Select(p => Path.GetFileNameWithoutExtension(p)).OrderBy(id => id, StringComparer.Ordinal).ToArray();
    }
    private string ReceiptPath(string id)
    {
        if (id.Length != 32 || !Guid.TryParseExact(id, "N", out _)) throw new InvalidDataException("Invalid ShareX receipt identity.");
        return Path.Combine(_inbox, id + ".json");
    }
    private ShareXReceipt ReadHeader(string id)
    {
        var receipt = JsonSerializer.Deserialize<ShareXReceipt>(ReadBytes(ReceiptPath(id), 8192))
            ?? throw new InvalidDataException("ShareX receipt is empty.");
        if (receipt.Version != 1 || receipt.Id != id || receipt.Title is null || receipt.Title.Length > 120 ||
            receipt.Length is < 1 or > MaximumImageBytes || !Extensions.Contains(receipt.Extension) ||
            receipt.Sha256 is null || receipt.Sha256.Length != 64 || !receipt.Sha256.All(Uri.IsHexDigit) || receipt.ReceivedUtc == default)
            throw new InvalidDataException("ShareX receipt is invalid. Its files have been preserved.");
        return receipt;
    }
    private string AssetPath(ShareXReceipt receipt) => Path.Combine(_assets, receipt.Id + receipt.Extension);
    public (ShareXReceipt Receipt, string Path, byte[] Bytes) Read(string id)
    {
        var receipt = ReadHeader(id); var path = AssetPath(receipt);
        var bytes = ReadBytes(path, MaximumImageBytes); VerifyPayload(receipt, bytes);
        return (receipt, path, bytes);
    }
    public void Acknowledge(string id) => Locked(() => {
        // Never remove a payload or the ShareX original. Receipt removal is the
        // final step, after the single writer has durably saved its canonical clip.
        CheckPath(_inbox); File.Delete(ReceiptPath(id)); return true;
    });
    private static void VerifyPayload(ShareXReceipt receipt, byte[] bytes)
    {
        if (bytes.Length != receipt.Length || Convert.ToHexString(SHA256.HashData(bytes)) != receipt.Sha256)
            throw new InvalidDataException("ShareX screenshot changed. Receipt and payload were preserved.");
    }
    private byte[] ReadBytes(string path, int maximum)
    {
        CheckPath(path);
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (file.Length > maximum) throw new InvalidDataException("ShareX file exceeds its size limit.");
        var bytes = new byte[checked((int)file.Length)]; file.ReadExactly(bytes); return bytes;
    }
    private void CheckPath(string path)
    {
        for (var part = path; part is not null; part = Path.GetDirectoryName(part))
        {
            if ((File.GetAttributes(part) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("ShareX managed storage cannot use redirected paths.");
            if (string.Equals(part, _root, StringComparison.OrdinalIgnoreCase)) return;
        }
        throw new InvalidDataException("ShareX managed path is outside its data folder.");
    }
}
