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
    private readonly ConcurrentDictionary<string, Entry> _cache = new();
    private readonly ConcurrentDictionary<string, Lazy<Task<BitmapSource?>>> _pending = new();
    private readonly ConcurrentDictionary<string, Lazy<Task<string?>>> _stamps = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _images = new(2);
    private long _accessTick;
    public async Task<BitmapSource?> Get(string path)
    {
        // Shared windows/recycled rows validate a path through one in-flight stat.
        // Do not cache stat results over time: a replaced file must be detected.
        var lookup = _stamps.GetOrAdd(path, key => new Lazy<Task<string?>>(() => Task.Run(() => {
            try { var file = new FileInfo(key); return file.Exists ? $"{key}|{file.Length}|{file.LastWriteTimeUtc.Ticks}" : null; }
            catch (Exception ex) when (ex is not OutOfMemoryException) { return null; }
        }), LazyThreadSafetyMode.ExecutionAndPublication));
        string? stamp;
        try { stamp = await lookup.Value; }
        finally { ((ICollection<KeyValuePair<string, Lazy<Task<string?>>>>)_stamps).Remove(new(path, lookup)); }
        if (stamp is null) return null;
        var now = DateTimeOffset.UtcNow;
        if (_cache.TryGetValue(stamp, out var cached) && cached.Expires > now)
        {
            Volatile.Write(ref cached.LastAccess, Interlocked.Increment(ref _accessTick));
            return cached.Image;
        }
        var pending = _pending.GetOrAdd(stamp, _ => new Lazy<Task<BitmapSource?>>(() => Load(path), LazyThreadSafetyMode.ExecutionAndPublication));
        try
        {
            var image = await pending.Value;
            if (_cache.Count >= 128) TrimCache(now);
            _cache[stamp] = new Entry(image, image is null ? now.AddSeconds(10) : DateTimeOffset.MaxValue, Interlocked.Increment(ref _accessTick));
            return image;
        }
        finally { ((ICollection<KeyValuePair<string, Lazy<Task<BitmapSource?>>>>)_pending).Remove(new(stamp, pending)); }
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
        if (MediaFiles.IsVideo(path)) return await ShellThumbnails.Get(path);
        await _images.WaitAsync();
        try
        {
            return await Task.Run(() => {
                try
                {
                    if (new FileInfo(path).Length > ImageFiles.MaximumBytes) return null;
                    using var input = File.OpenRead(path);
                    return ImageFiles.Load(ImageFiles.ReadStream(input), 160);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                { return null; }
            });
        }
        finally { _images.Release(); }
    }
}
