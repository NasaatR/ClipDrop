using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using ClipDrop.Core;

namespace ClipDrop.Windows.Services;

// Opt-in local folder bridge. It watches saved images, not ShareX's clipboard,
// settings, uploader or database. The direct Action remains independently usable.
public sealed class ShareXFolderMonitor : IDisposable
{
    private readonly ShelfSession _session;
    private readonly Action _drain;
    private readonly DispatcherTimer _poll = new() { Interval = TimeSpan.FromSeconds(15) };
    private readonly DispatcherTimer _debounce = new() { Interval = TimeSpan.FromMilliseconds(700) };
    private FileSystemWatcher? _watch;
    private ShareXFolderTracker? _tracker;
    private Dictionary<string, (string Stamp, DateTimeOffset RetryUtc)> _failures = new(StringComparer.OrdinalIgnoreCase);
    private (bool Enabled, string Folder, DateTimeOffset? Since) _policy;
    private int _generation;
    private bool _processing, _again, _disposed, _ready;
    private string _lastStatus = "";
    private string _lastError = "";
    public ShareXFolderMonitor(ShelfSession session, Action drain)
    {
        _session = session; _drain = drain;
        _session.Changed += PolicyChanged;
        _poll.Tick += async (_, _) => await Scan();
        _debounce.Tick += async (_, _) => { _debounce.Stop(); await Scan(); };
        PolicyChanged(); _poll.Start();
    }
    public static string Status(string root)
    {
        try
        {
            var path = Path.Combine(root, "sharex-folder-status.txt");
            return File.Exists(path) && new FileInfo(path).Length < 16384 ? File.ReadAllText(path) : "Folder connection is not configured";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return "Folder status unavailable · retry in a moment"; }
    }
    private void StatusChanged(string text)
    {
        if (_lastStatus == text) return;
        _lastStatus = text;
        try { SettingsBundle.WriteAtomic(Path.Combine(_session.Root, "sharex-folder-status.txt"), System.Text.Encoding.UTF8.GetBytes(text)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _session.Diagnostics.Record("ShareX folder status", ex); }
    }
    private void PolicyChanged()
    {
        if (_disposed) return;
        var settings = _session.State.Settings;
        var policy = (settings.ShareXEnabled, settings.ShareXWatchFolder, settings.ShareXWatchSinceUtc);
        if (_policy == policy) return;
        _policy = policy; Interlocked.Increment(ref _generation);
        _watch?.Dispose(); _watch = null; _tracker = null; _failures = new(StringComparer.OrdinalIgnoreCase); _ready = false; _lastError = ""; _debounce.Stop();
        if (!_policy.Enabled) { StatusChanged("Folder connection paused"); return; }
        if (_policy.Folder.Length == 0 || _policy.Since is null) { StatusChanged("Choose the ShareX screenshots folder to connect it"); return; }
        _debounce.Start();
    }
    private void Schedule()
    {
        if (_disposed) return;
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.HasShutdownStarted) return;
        dispatcher.BeginInvoke(new Action(() => { if (!_disposed) { _debounce.Stop(); _debounce.Start(); } }));
    }
    public async Task Scan()
    {
        if (_disposed || !_policy.Enabled || _policy.Folder.Length == 0 || _policy.Since is null) return;
        if (_processing) { _again = true; return; }
        _processing = true; var generation = Volatile.Read(ref _generation); var policy = _policy;
        bool Current() => generation == Volatile.Read(ref _generation) && !_disposed;
        try
        {
            if (!_ready)
            {
                if (!_session.TrySave()) { StatusChanged("Folder connection waiting · settings could not be saved"); return; }
                if (!LocalPathGuard.TryNormalizeLocalPath(policy.Folder, out _) || policy.Folder.Length > 32767)
                    throw new InvalidDataException("Choose a local screenshots folder.");
                var folderStatus = LocalPathGuard.CheckSafeLocalEntry(policy.Folder, allowDirectory: true, out var folder, out var folderAttrs);
                if (folderStatus == LocalPathStatus.Unsafe)
                    throw new InvalidDataException("Choose the actual local screenshots folder, not a redirected link.");
                if (folderStatus != LocalPathStatus.Safe || (folderAttrs & FileAttributes.Directory) == 0)
                    throw new DirectoryNotFoundException("Screenshots folder is unavailable.");
                var relative = Path.GetRelativePath(folder, _session.Root);
                if (relative == "." || (!Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)))
                    throw new InvalidDataException("Choose the ShareX screenshots folder, outside ClipDrop data.");
                var inside = Path.GetRelativePath(_session.Root, folder);
                if (inside == "." || (!Path.IsPathRooted(inside) && inside != ".." && !inside.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)))
                    throw new InvalidDataException("ClipDrop managed assets cannot be used as a screenshot source.");
                var tracker = await Task.Run(() => new ShareXFolderTracker(_session.Root, folder, policy.Since.Value));
                if (!Current()) return;
                _tracker = tracker;
                _watch = new FileSystemWatcher(folder) { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size };
                _watch.Created += (_, _) => Schedule(); _watch.Changed += (_, _) => Schedule();
                _watch.Renamed += (_, _) => Schedule(); _watch.Error += (_, _) => Schedule();
                _watch.EnableRaisingEvents = true; _ready = true;
            }
            var accepted = 0; var failed = 0; var more = false; string? firstError = null;
            var trackerNow = _tracker!;
            var failuresNow = _failures;
            await Task.Run(() => {
                var candidates = trackerNow.Candidates(() => !Current());
                var pendingPaths = candidates.Select(c => c.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
                foreach (var stale in failuresNow.Keys.Where(k => !pendingPaths.Contains(k)).ToArray()) failuresNow.Remove(stale);
                var now = DateTimeOffset.UtcNow;
                var eligible = candidates.Where(c => !failuresNow.TryGetValue(c.Path, out var failure) || failure.Stamp != c.Stamp || failure.RetryUtc <= now).ToArray();
                more = eligible.Length > 32;
                var committed = new List<ShareXFileStamp>();
                foreach (var candidate in eligible.Take(32))
                {
                    if (!Current()) break;
                    try
                    {
                        _ = ShareXIntake.QueueFile(candidate.Path, _session.Root, Current, candidate);
                        // A receipt is already durable; journal failure cannot lose it.
                        committed.Add(candidate); failuresNow.Remove(candidate.Path); accepted++;
                    }
                    catch (Exception ex) when (ex is not OutOfMemoryException)
                    { failed++; firstError ??= ex.Message; failuresNow[candidate.Path] = (candidate.Stamp, now.AddMinutes(2)); }
                }
                if (committed.Count > 0) trackerNow.Accept(committed);
            });
            if (!Current()) return;
            if (accepted > 0) _drain();
            if (more) Schedule();
            if (failed == 0 && failuresNow.Count > 0) { failed = failuresNow.Count; firstError = "Some images are busy or unsupported; retrying without blocking other captures."; }
            _lastError = "";
            StatusChanged(failed > 0 ? $"{failed} file(s) waiting · {firstError} Original files kept; retry is automatic." :
                accepted > 0 ? $"{accepted} screenshot(s) queued · originals kept" : "Folder connected · waiting for new saved screenshots");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (!Current()) return;
            _ready = false; _watch?.Dispose(); _watch = null;
            var status = "Folder connection needs attention · " + ex.Message;
            StatusChanged(status);
            var key = ex.GetType().FullName + ":" + ex.Message;
            if (_lastError != key) { _lastError = key; _session.Diagnostics.Record("ShareX folder", ex); }
        }
        finally
        {
            _processing = false;
            if (!_disposed && _again && _policy.Enabled && _policy.Folder.Length > 0 && _policy.Since is not null)
            { _again = false; Schedule(); }
        }
    }
    public void Dispose()
    {
        _disposed = true; Interlocked.Increment(ref _generation); _poll.Stop(); _debounce.Stop();
        _watch?.Dispose(); _session.Changed -= PolicyChanged;
    }
}
