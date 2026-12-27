using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using ClipDrop.Core;

namespace ClipDrop.Windows.Services;

// Separate bounded STA workers: slow icon handlers cannot block input or starve
// the video thumbnail queue. Frozen bitmaps are shared by all display copies.
public static class ShellFileIcons
{
    public static volatile bool UseMonochromeIcons;
    public sealed record Icon(BitmapSource ColorImage, bool IsGeneric, BitmapSource MonochromeImage)
    {
        public BitmapSource Image => UseMonochromeIcons ? MonochromeImage : ColorImage;
    }
    private sealed record Request(string Path, bool PerFile, TaskCompletionSource<Icon?> Completion);
    private sealed class Entry
    {
        public Icon? Icon { get; }
        public DateTimeOffset Expires { get; }
        public long LastAccess;
        public Entry(Icon? icon, DateTimeOffset expires, long access)
        { Icon = icon; Expires = expires; LastAccess = access; }
    }
    private static readonly BlockingCollection<Request> Queue = new(32);
    private static readonly ConcurrentDictionary<string, Entry> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, Lazy<Task<Icon?>>> Pending = new(StringComparer.OrdinalIgnoreCase);
    private static readonly object ShellInitGate = new();
    private static int _genericIndex = int.MinValue;
    private static long _accessTick;
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] private struct FileInfoNative
    {
        public IntPtr Icon; public int Index; public uint Attributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string DisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string TypeName;
    }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern UIntPtr SHGetFileInfo(string path, uint attributes, out FileInfoNative info, uint size, uint flags);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr icon);
    [DllImport("ole32.dll")] private static extern int CoInitializeEx(IntPtr reserved, uint mode);
    [DllImport("ole32.dll")] private static extern void CoUninitialize();
    static ShellFileIcons()
    {
        for (var i = 0; i < 2; i++)
        {
            var thread = new Thread(Work) { IsBackground = true, Name = "ClipDrop file icons " + i };
            thread.SetApartmentState(ApartmentState.STA); thread.Start();
        }
    }
    internal static bool ShouldUsePerFile(string path, bool typeOnly)
    {
        if (typeOnly || !LocalPathGuard.TryNormalizeLocalPath(path, out var normalized) || normalized.Length >= 260)
            return false;
        // Never parse .lnk shortcuts via SHGetFileInfo: embedded UNC IconLocation
        // paths trigger outbound SMB/WebDAV NTLM authentication without a click.
        var extension = Path.GetExtension(normalized).ToLowerInvariant();
        return extension is ".exe" or ".ico";
    }
    private static bool IsSafeLocalPerFile(string path) =>
        LocalPathGuard.TryCheckSafeLocalEntry(path, allowDirectory: false, out _, out _);
    public static async Task<Icon?> Get(string path, bool typeOnly = false)
    {
        var extension = Path.GetExtension(path).ToLowerInvariant();
        var perFile = ShouldUsePerFile(path, typeOnly);
        var key = perFile ? "file:" + path : "type:" + extension;
        var now = DateTimeOffset.UtcNow;
        if (Cache.TryGetValue(key, out var entry) && entry.Expires > now)
        {
            Volatile.Write(ref entry.LastAccess, Interlocked.Increment(ref _accessTick));
            return entry.Icon;
        }
        var lazy = Pending.GetOrAdd(key, _ => new Lazy<Task<Icon?>>(
            () => LoadOnce(key, perFile ? path : "file" + extension, perFile), LazyThreadSafetyMode.ExecutionAndPublication));
        try { return await lazy.Value.ConfigureAwait(false); }
        finally { ((ICollection<KeyValuePair<string, Lazy<Task<Icon?>>>>)Pending).Remove(new(key, lazy)); }
    }
    private static async Task<Icon?> LoadOnce(string key, string path, bool perFile)
    {
        var icon = await RequestIcon(path, perFile).ConfigureAwait(false);
        var now = DateTimeOffset.UtcNow;
        if (Cache.Count >= 256) TrimCache(now);
        Cache[key] = new(icon, now.AddMinutes(icon is null ? .2 : perFile ? 1 : 10), Interlocked.Increment(ref _accessTick));
        return icon;
    }
    private static void TrimCache(DateTimeOffset now)
    {
        foreach (var pair in Cache)
            if (pair.Value.Expires <= now) Cache.TryRemove(pair.Key, out _);
        if (Cache.Count < 256) return;
        foreach (var pair in Cache.OrderBy(e => Volatile.Read(ref e.Value.LastAccess)).Take(Cache.Count - 192).ToArray())
            Cache.TryRemove(pair.Key, out _);
    }
    private static async Task<Icon?> RequestIcon(string path, bool perFile)
    {
        var completion = new TaskCompletionSource<Icon?>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!Queue.TryAdd(new(path, perFile, completion))) return null;
        try { return await completion.Task.WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false); }
        catch (TimeoutException) { completion.TrySetCanceled(); return null; }
    }
    private static void Work()
    {
        var initialized = CoInitializeEx(IntPtr.Zero, 2) >= 0;
        try
        {
            // Serialize one-time Shell image list initialization across the STA icon
            // workers so concurrent cold-start SHGetFileInfo calls do not return null.
            int generic;
            lock (ShellInitGate)
            {
                if (_genericIndex == int.MinValue)
                {
                    var index = -1;
                    try { index = Read("file.clipdrop-unregistered-type", false)?.Index ?? -1; }
                    catch (Exception ex) when (ex is not OutOfMemoryException) { }
                    _genericIndex = index;
                }
                generic = _genericIndex;
            }
            foreach (var request in Queue.GetConsumingEnumerable())
            {
                if (request.Completion.Task.IsCompleted) continue;
                try
                {
                    var value = Read(request.Path, request.PerFile);
                    request.Completion.TrySetResult(value is null ? null : new Icon(value.Value.Color, value.Value.Index == generic, value.Value.Monochrome));
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                { request.Completion.TrySetResult(null); }
            }
        }
        finally { if (initialized) CoUninitialize(); }
    }
    private static (BitmapSource Color, BitmapSource Monochrome, int Index)? Read(string path, bool perFile)
    {
        if (perFile && !IsSafeLocalPerFile(path))
        {
            perFile = false;
            path = "file" + Path.GetExtension(path).ToLowerInvariant();
        }
        var info = new FileInfoNative();
        try
        {
            // USEFILEATTRIBUTES looks up associations without opening every document.
            if (SHGetFileInfo(path, 0x80, out info, (uint)Marshal.SizeOf<FileInfoNative>(), 0x100u | (perFile ? 0u : 0x10u)) == UIntPtr.Zero || info.Icon == IntPtr.Zero) return null;
            var image = Imaging.CreateBitmapSourceFromHIcon(info.Icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            image.Freeze();
            return (image, IconAssets.NeutralIcon(image), info.Index);
        }
        finally { if (info.Icon != IntPtr.Zero) DestroyIcon(info.Icon); }
    }
}
