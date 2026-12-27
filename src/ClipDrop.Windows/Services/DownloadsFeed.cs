using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using ClipDrop.Core;

namespace ClipDrop.Windows.Services;

public sealed class DownloadsFeed : IDisposable
{
    [DllImport("shell32.dll")] private static extern int SHGetKnownFolderPath(in Guid id, uint flags, IntPtr token, out IntPtr path);
    public static string DefaultFolder()
    {
        var pointer = IntPtr.Zero;
        try
        {
            var id = new Guid("374DE290-123F-4565-9164-39C4925E467B");
            if (SHGetKnownFolderPath(in id, 0, IntPtr.Zero, out pointer) == 0)
                return Marshal.PtrToStringUni(pointer) ?? "";
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        }
        finally { if (pointer != IntPtr.Zero) Marshal.FreeCoTaskMem(pointer); }
    }
    private static readonly SemaphoreSlim Workers = new(1);
    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _debounce, _recovery;
    private readonly CancellationTokenSource _stop = new();
    private FileSystemWatcher? _watcher;
    private volatile bool _disposed;
    private bool _running, _again;
    private int _watchGeneration;
    private int _settleRetries, _backoff;
    private int _queued, _reconnect;
    public string Folder { get; }
    public bool IsChrome { get; }
    public DownloadSnapshot Snapshot { get; private set; } = new(Array.Empty<DownloadFile>(), "Loading recent files…");
    public event Action? Changed;
    // A lower-ranked entry may have changed without affecting the visible 40.
    internal event Action? Refreshed;
    public DownloadsFeed(string folder, Dispatcher dispatcher, bool chrome = false)
    {
        Folder = folder; IsChrome = chrome; _dispatcher = dispatcher;
        _debounce = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromMilliseconds(chrome ? 250 : 1000) };
        _debounce.Tick += (_, _) => { _debounce.Stop(); _ = Refresh(); };
        _recovery = new DispatcherTimer(DispatcherPriority.Background, dispatcher);
        _recovery.Tick += (_, _) => { _recovery.Stop(); RequestRefresh(); };
        RequestRefresh();
    }
    private FileSystemWatcher? CreateWatcher()
    {
        FileSystemWatcher? watcher = null;
        try
        {
            var status = LocalPathGuard.CheckSafeLocalEntry(Folder, allowDirectory: true, out var safeFolder, out var attrs);
            if (status == LocalPathStatus.Unsafe) return null;
            if (status == LocalPathStatus.Missing && IsChrome)
            {
                if (!LocalPathGuard.TryNormalizeLocalPath(Folder, out var normalized)) return null;
                var ancestor = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(normalized));
                while (!string.IsNullOrEmpty(ancestor) && !Directory.Exists(ancestor))
                    ancestor = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(ancestor));
                if (string.IsNullOrEmpty(ancestor) ||
                    LocalPathGuard.CheckSafeLocalEntry(ancestor, allowDirectory: true, out _, out var ancestorAttrs) != LocalPathStatus.Safe ||
                    (ancestorAttrs & FileAttributes.Directory) == 0)
                    return null;
                Directory.CreateDirectory(normalized);
                status = LocalPathGuard.CheckSafeLocalEntry(normalized, allowDirectory: true, out safeFolder, out attrs);
            }
            if (status != LocalPathStatus.Safe || (attrs & FileAttributes.Directory) == 0) return null;
            watcher = new FileSystemWatcher(safeFolder) { IncludeSubdirectories = false,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size };
            watcher.Changed += OnFile; watcher.Created += OnFile; watcher.Deleted += OnFile; watcher.Renamed += OnFile;
            watcher.Error += (_, _) => Queue(reconnect: true);
            watcher.EnableRaisingEvents = true; return watcher;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        { watcher?.Dispose(); return null; }
    }
    private void OnFile(object sender, FileSystemEventArgs e)
    {
        if (IsChrome)
        {
            if ((e.Name ?? "").EndsWith(".json", StringComparison.OrdinalIgnoreCase) ||
                e is RenamedEventArgs change && (change.OldName ?? "").EndsWith(".json", StringComparison.OrdinalIgnoreCase)) Queue();
            return;
        }
        if (RecentDownloads.IsTemporary(e.Name ?? "") &&
            (e is not RenamedEventArgs renamed || RecentDownloads.IsTemporary(renamed.OldName ?? ""))) return;
        Queue();
    }
    private void Queue(bool reconnect = false)
    {
        if (_disposed || _dispatcher.HasShutdownStarted) return;
        if (reconnect) Interlocked.Exchange(ref _reconnect, 1);
        if (Interlocked.Exchange(ref _queued, 1) == 1) return;
        _dispatcher.BeginInvoke(() => {
            Interlocked.Exchange(ref _queued, 0);
            if (_disposed) return;
            if (Interlocked.Exchange(ref _reconnect, 0) == 1) { _watchGeneration++; _watcher?.Dispose(); _watcher = null; }
            _settleRetries = 0; RequestRefresh();
        }, DispatcherPriority.Background);
    }
    public void RequestRefresh()
    {
        if (_disposed) return;
        _recovery.Stop();
        if (_running) { _again = true; return; }
        if (!_debounce.IsEnabled) _debounce.Start();
    }
    private async Task Refresh()
    {
        if (_disposed || _running) return;
        _running = true;
        try
        {
            var token = _stop.Token;
            var watch = _watcher is null;
            var generation = _watchGeneration;
            var result = await Task.Run(async () => {
                await Workers.WaitAsync(token);
                try
                {
                    var watcher = watch ? CreateWatcher() : null;
                    try { return (Snapshot: IsChrome ? BrowserDownloads.Scan(Folder, token) : RecentDownloads.Scan(Folder, token), Watcher: watcher); }
                    catch { watcher?.Dispose(); throw; }
                }
                finally { Workers.Release(); }
            }, token);
            if (_disposed || generation != _watchGeneration) { result.Watcher?.Dispose(); return; }
            if (_watcher is null) _watcher = result.Watcher; else result.Watcher?.Dispose();
            var snapshot = result.Snapshot;
            if (Snapshot.Notice != snapshot.Notice || Snapshot.Settling != snapshot.Settling ||
                Snapshot.AdditionalEntries != snapshot.AdditionalEntries || !System.Linq.Enumerable.SequenceEqual(Snapshot.Files, snapshot.Files))
            { Snapshot = snapshot; Changed?.Invoke(); }
            if (!_disposed) Refreshed?.Invoke();
            if (snapshot.Settling && _settleRetries++ < 3) _again = true;
            if (!snapshot.Settling) _settleRetries = 0;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        { if (_disposed) return; Snapshot = new(Array.Empty<DownloadFile>(), "Downloads unavailable · reconnect in Settings", true); Changed?.Invoke(); }
        finally
        {
            _running = false;
            if (_disposed) _stop.Dispose();
            else if (_again) { _again = false; RequestRefresh(); }
            // A missing watcher cannot report its own recovery. Back off until
            // folder access returns or a locked Chrome file can be inspected.
            else if (_watcher is null || IsChrome && Snapshot.Settling)
            {
                _recovery.Interval = TimeSpan.FromSeconds(Math.Min(30, 1 << _backoff));
                _backoff = Math.Min(5, _backoff + 1);
                _recovery.Start();
            }
            else _backoff = 0;
        }
    }
    public void Dispose()
    {
        if (_disposed) return; _disposed = true;
        _debounce.Stop(); _recovery.Stop(); _watcher?.Dispose(); _stop.Cancel();
        if (!_running) _stop.Dispose();
        // A blocked filesystem call keeps its one worker; cancellation never
        // creates replacement threads or publishes into a disposed view.
    }
}
