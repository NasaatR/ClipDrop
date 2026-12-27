using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using ClipDrop.Core;
namespace ClipDrop.Windows.Services;

public sealed class ThumbnailCache
{
    public static ThumbnailCache Shared { get; } = new();
    private sealed class Entry
    {
        public BitmapSource? Image { get; }
        public DateTimeOffset Expires { get; }
        public long LastAccess;
        public Entry(BitmapSource? image, DateTimeOffset expires, long access)
        { Image = image; Expires = expires; LastAccess = access; }
    }
    private readonly ConcurrentDictionary<string, Entry> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _metadata = new(4);
    private readonly ConcurrentDictionary<string, Lazy<Task<BitmapSource?>>> _pending = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, Lazy<Task<string?>>> _stamps = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _images = new(2);
    private long _accessTick;
    private async Task<string?> Stamp(string path)
    {
        await _metadata.WaitAsync().ConfigureAwait(false);
        try
        {
            return await Task.Run(() => {
                if (!LocalPathGuard.TryCheckSafeLocalEntry(path, allowDirectory: false, out var normalized, out _)) return null;
                var file = new FileInfo(normalized);
                return file.Exists ? $"{normalized}|{file.Length}|{file.LastWriteTimeUtc.Ticks}" : null;
            }).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return null; }
        finally { _metadata.Release(); }
    }

    public async Task<BitmapSource?> Get(string path)
    {
        // Shared windows/recycled rows validate a path through one in-flight stat.
        // Do not cache stat results over time: a replaced file must be detected.
        var lookup = _stamps.GetOrAdd(path, key => new Lazy<Task<string?>>(
            () => Stamp(key), LazyThreadSafetyMode.ExecutionAndPublication));
        string? stamp;
        try { stamp = await lookup.Value.ConfigureAwait(false); }
        finally { ((ICollection<KeyValuePair<string, Lazy<Task<string?>>>>)_stamps).Remove(new(path, lookup)); }
        if (stamp is null) return null;
        var now = DateTimeOffset.UtcNow;
        if (_cache.TryGetValue(stamp, out var cached) && cached.Expires > now)
        {
            Volatile.Write(ref cached.LastAccess, Interlocked.Increment(ref _accessTick));
            return cached.Image;
        }
        var pending = _pending.GetOrAdd(stamp, _ => new Lazy<Task<BitmapSource?>>(
            () => LoadOnce(path, stamp), LazyThreadSafetyMode.ExecutionAndPublication));
        try { return await pending.Value.ConfigureAwait(false); }
        finally { ((ICollection<KeyValuePair<string, Lazy<Task<BitmapSource?>>>>)_pending).Remove(new(stamp, pending)); }
    }
    private async Task<BitmapSource?> LoadOnce(string path, string stamp)
    {
        // Only the producer publishes and evicts, even with multiple mirrored docks.
        var image = await Load(path).ConfigureAwait(false);
        var now = DateTimeOffset.UtcNow;
        if (_cache.Count >= 128) TrimCache(now);
        _cache[stamp] = new Entry(image, image is null ? now.AddSeconds(10) : DateTimeOffset.MaxValue,
            Interlocked.Increment(ref _accessTick));
        return image;
    }
    private void TrimCache(DateTimeOffset now)
    {
        foreach (var pair in _cache)
            if (pair.Value.Expires <= now) _cache.TryRemove(pair.Key, out _);
        if (_cache.Count < 128) return;
        foreach (var pair in _cache.OrderBy(e => Volatile.Read(ref e.Value.LastAccess)).Take(_cache.Count - 96).ToArray())
            _cache.TryRemove(pair.Key, out _);
    }
    private async Task<BitmapSource?> Load(string path)
    {
        if (!LocalPathGuard.TryCheckSafeLocalEntry(path, allowDirectory: false, out var normalized, out _)) return null;
        if (MediaFiles.IsVideo(normalized)) return await ShellThumbnails.Get(normalized);
        await _images.WaitAsync().ConfigureAwait(false);
        try
        {
            return await Task.Run(() => {
                try
                {
                    if (!LocalPathGuard.TryCheckSafeLocalEntry(normalized, allowDirectory: false, out var safePath, out _)) return null;
                    byte[] bytes;
                    using (var input = new FileStream(safePath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                    {
                        if (input.Length > ImageFiles.MaximumBytes) return null;
                        bytes = ImageFiles.ReadStream(input);
                    }
                    return ImageFiles.Load(bytes, 160);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                { return null; }
            });
        }
        finally { _images.Release(); }
    }
}
