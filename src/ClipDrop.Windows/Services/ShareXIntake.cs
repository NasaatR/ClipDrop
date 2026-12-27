using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using ClipDrop.Core;
using SkiaSharp;

namespace ClipDrop.Windows.Services;

public static class ShareXIntake
{
    public static string DataRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NasaatR", "ClipDrop");
    public const string Arguments = "--import-sharex \"$input\"";
    public static string Status(string root)
    {
        try
        {
            var path = Path.Combine(root, "sharex-status.txt");
            return File.Exists(path) && new FileInfo(path).Length < 16384 ? File.ReadAllText(path) : "No ShareX receipts yet";
        }
        catch (IOException) { return "ShareX status is temporarily unavailable"; }
        catch (UnauthorizedAccessException) { return "ShareX status is unavailable"; }
    }
    public static void SetStatus(string root, string message)
    {
        SettingsBundle.WriteAtomic(Path.Combine(root, "sharex-status.txt"), System.Text.Encoding.UTF8.GetBytes(DateTimeOffset.Now.ToString("g") + " · " + message));
    }
    public static void ValidateImage(byte[] bytes)
    {
        using var input = new MemoryStream(bytes, false);
        using var codec = SKCodec.Create(input) ?? throw new InvalidDataException("Unsupported or invalid screenshot image.");
        if (codec.EncodedFormat.ToString().ToLowerInvariant() is not ("png" or "jpeg" or "webp" or "bmp" or "gif" or "avif" or "heif"))
            throw new InvalidDataException("Choose a PNG, JPEG, WebP, BMP, GIF, AVIF or HEIF screenshot.");
        if (codec.Info.Width <= 0 || codec.Info.Height <= 0 || (long)codec.Info.Width * codec.Info.Height > 64_000_000)
            throw new InvalidDataException("Screenshot exceeds the 64 megapixel limit.");
        // Decode before accepting: a truncated image/header alone is not a receipt.
        using var bitmap = new SKBitmap(codec.Info.WithColorType(SKColorType.Bgra8888).WithAlphaType(SKAlphaType.Premul));
        if (codec.GetPixels(bitmap.Info, bitmap.GetPixels()) != SKCodecResult.Success)
            throw new InvalidDataException("Screenshot decoding did not complete.");
    }
    public static ShareXReceipt QueueFile(string path, string root, Func<bool> enabled, ShareXFileStamp? expected = null)
    {
        if (!LocalPathGuard.TryNormalizeLocalPath(path, out _) || path.Length > 32767)
            throw new InvalidDataException("ShareX requires a fully qualified local image path.");
        var inbox = new ShareXInbox(root);
        if (inbox.IsPaused || !enabled()) throw new InvalidOperationException("ShareX imports are paused.");
        var status = LocalPathGuard.CheckSafeLocalEntry(path, allowDirectory: false, out var safePath, out _);
        if (status == LocalPathStatus.Unsafe)
            throw new InvalidDataException("ShareX requires a direct local image path without network shares or links.");
        if (status == LocalPathStatus.Missing)
            throw new FileNotFoundException("Screenshot is unavailable.", path);
        byte[]? bytes = null; ShareXFileStamp? before = null;
        for (var attempt = 0; attempt < 3; attempt++)
        {
            if (inbox.IsPaused || !enabled()) throw new InvalidOperationException("ShareX imports are paused.");
            try
            {
                before = ShareXFileStamp.Read(safePath);
                if (expected is not null && before != expected) throw new IOException("Screenshot is still changing; retrying its new version.");
                using var input = new FileStream(safePath, FileMode.Open, FileAccess.Read, FileShare.Read);
                if (input.Length is < 1 or > ShareXInbox.MaximumImageBytes) throw new InvalidDataException("Screenshot must be between 1 byte and 64 MB.");
                bytes = new byte[checked((int)input.Length)]; input.ReadExactly(bytes);
                if (ShareXFileStamp.Read(safePath) != before) { bytes = null; throw new IOException("Screenshot changed during intake; original preserved."); }
                break;
            }
            catch (IOException) when (attempt < 2) { Thread.Sleep(100 * (attempt + 1)); }
        }
        if (bytes is null || before is null) throw new IOException("Screenshot is unavailable.");
        ValidateImage(bytes);
        return inbox.Enqueue(bytes, ImageFiles.Extension(bytes), Path.GetFileName(safePath), before.SourceIdentity, enabled);
    }
    public static int Receive(string[] args, string? rootOverride = null, Action? launch = null)
    {
        var root = rootOverride ?? DataRoot;
        try
        {
            if (args.Length != 2 || args[0] != "--import-sharex") throw new ArgumentException("Use --import-sharex followed by one saved image path.");
            var path = args[1];
            if (!LocalPathGuard.TryNormalizeLocalPath(path, out _) || path.Length > 32767)
                throw new InvalidDataException("ShareX requires a fully qualified local image path.");
            bool Enabled()
            {
                var shelf = Path.Combine(root, "shelf.json");
                for (var attempt = 0; attempt < 5; attempt++)
                {
                    try
                    {
                        if (!File.Exists(shelf) || new FileInfo(shelf).Length > 256L * 1024 * 1024) return false;
                        using var doc = JsonDocument.Parse(File.ReadAllBytes(shelf));
                        return doc.RootElement.ValueKind == JsonValueKind.Object &&
                            doc.RootElement.TryGetProperty("Settings", out var settings) &&
                            settings.ValueKind == JsonValueKind.Object &&
                            settings.TryGetProperty("ShareXEnabled", out var flag) &&
                            flag.ValueKind == JsonValueKind.True;
                    }
                    catch (IOException) when (attempt < 4) { Thread.Sleep(40); }
                }
                return false;
            }
            var inbox = new ShareXInbox(root);
            if (inbox.IsPaused || !Enabled()) return 3; // No source read or private spool while paused.
            var receipt = QueueFile(path, root, Enabled);
            try { SetStatus(root, "Queued screenshot · waiting for library persistence"); }
            catch (Exception statusError) when (statusError is IOException or UnauthorizedAccessException) { Console.Error.WriteLine("ShareX queued; status update failed: " + statusError.GetType().Name); }
            try
            {
                if (launch is not null) launch();
                else
                {
                    var start = new ProcessStartInfo(Environment.ProcessPath ?? throw new InvalidOperationException("ClipDrop executable path is unavailable.")) { UseShellExecute = false, CreateNoWindow = true };
                    start.ArgumentList.Add("--sharex-background"); Process.Start(start)?.Dispose();
                }
            }
            catch (Exception ex)
            {
                SetStatus(root, "Screenshot queued safely · open ClipDrop to finish delivery (" + ex.GetType().Name + ")");
            }
            _ = receipt; return 0;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Console.Error.WriteLine("ClipDrop ShareX: " + ex.GetType().Name + ": " + ex.Message);
            try { Directory.CreateDirectory(root); SetStatus(root, "ShareX intake failed · " + ex.GetType().Name + ". Retry the action; original file unchanged."); }
            catch (Exception statusError) when (statusError is IOException or UnauthorizedAccessException) { Console.Error.WriteLine("ShareX error status: " + statusError.Message); }
            return 1;
        }
    }
}

// Watcher callbacks and explicit requests meet on the UI dispatcher. Every
// caller should observe completion of the work it requested, including a pass
// requested while an earlier scan was awaiting disk or image validation.
internal sealed class ShareXScan
{
    private Task? _active;
    private bool _again;

    public Task Request(Func<Task> scan)
    {
        if (_active is { IsCompleted: false }) { _again = true; return _active; }
        return _active = Run(scan);
    }

    private async Task Run(Func<Task> scan)
    {
        // Publish the shared task before a scan can call back into the session.
        await Task.Yield();
        do { _again = false; await scan(); } while (_again);
    }
}

public sealed class ShareXMonitor : IDisposable
{
    private readonly ShelfSession _session;
    private readonly ShareXInbox _inbox;
    private readonly ShareXFolderMonitor _folder;
    private readonly Action<byte[]> _validateImage;
    private readonly DispatcherTimer _retry = new() { Interval = TimeSpan.FromSeconds(15) };
    private readonly FileSystemWatcher _watch;
    private readonly ShareXScan _receipts = new();
    private bool _enabled, _disposed;
    private readonly System.Collections.Generic.HashSet<string> _reported = new();
    public ShareXMonitor(ShelfSession session) : this(session, null) { }
    internal ShareXMonitor(ShelfSession session, Action<byte[]>? validateImage)
    {
        _session = session; _inbox = new ShareXInbox(session.Root); _validateImage = validateImage ?? ShareXIntake.ValidateImage;
        if (_inbox.IsPaused && session.State.Settings.ShareXEnabled)
        { session.State.Settings.ShareXEnabled = false; session.ChangeSettings(); }
        Directory.CreateDirectory(_inbox.DirectoryPath);
        _watch = new FileSystemWatcher(_inbox.DirectoryPath, "*.json") { NotifyFilter = NotifyFilters.FileName, EnableRaisingEvents = true };
        _watch.Created += OnReceipt; _watch.Renamed += OnReceipt; _watch.Error += (_, _) => Schedule();
        _session.Changed += PolicyChanged;
        _retry.Tick += (_, _) => Schedule(); _retry.Start();
        _enabled = !session.State.Settings.ShareXEnabled; PolicyChanged();
        _folder = new ShareXFolderMonitor(session, Schedule);
    }
    private void OnReceipt(object sender, FileSystemEventArgs e) => Schedule();
    private void Schedule()
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (_disposed || dispatcher is null || dispatcher.HasShutdownStarted) return;
        dispatcher.BeginInvoke(new Action(async () => await Drain()));
    }
    private void PolicyChanged()
    {
        if (_disposed || _enabled == _session.State.Settings.ShareXEnabled) return;
        _enabled = _session.State.Settings.ShareXEnabled;
        try
        {
            if (_enabled && !_session.TrySave())
            { _enabled = _session.State.Settings.ShareXEnabled = false; _inbox.SetPaused(true); return; }
            _inbox.SetPaused(!_enabled);
            ShareXIntake.SetStatus(_session.Root, _enabled ? "ShareX enabled · ready for saved screenshots" : "ShareX paused · no new screenshots accepted");
            if (_enabled) Schedule();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { _session.Error("ShareX policy", ex); }
    }
    public Task Drain() => _receipts.Request(DrainOnce);
    private async Task DrainOnce()
    {
        if (_disposed || !_enabled) return;
        try
        {
            var ids = await Task.Run(_inbox.PendingIds);
            var errors = 0;
            foreach (var id in ids)
            {
                if (_disposed || !_enabled) break;
                try
                {
                    var incoming = await Task.Run(() => _inbox.Read(id));
                    if (_disposed || !_enabled) break;
                    bool ReceiptPresent(string receiptId) => _session.State.Items.Concat(_session.State.Trash.Select(t => t.Item))
                        .Any(i => string.Equals(i.CaptureReceiptId, receiptId, StringComparison.OrdinalIgnoreCase) ||
                                  string.Equals(i.Id, receiptId, StringComparison.OrdinalIgnoreCase));
                    if (!ReceiptPresent(id))
                    {
                        if (_session.State.Items.Count >= 5000) throw new InvalidOperationException("Library full. Screenshot receipt kept; clear unused clips and retry.");
                        await Task.Run(() => _validateImage(incoming.Bytes));
                        if (_disposed || !_enabled) break;
                        // Re-check both receipt presence and capacity after off-thread validation.
                        if (!ReceiptPresent(id))
                        {
                            if (_session.State.Items.Count >= 5000) throw new InvalidOperationException("Library full. Screenshot receipt kept; clear unused clips and retry.");
                            var receipt = incoming.Receipt;
                            var clip = new ShelfItem { Id = id, Kind = ItemKind.Image, FilePath = incoming.Path, OwnedAsset = true,
                                Title = receipt.Title, CaptureOrigin = "ShareX", CaptureReceiptId = id, CreatedUtc = receipt.ReceivedUtc };
                            _session.Add(new[] { clip }, !_session.State.Settings.ShareXHistoryOnly, historyOnly: _session.State.Settings.ShareXHistoryOnly);
                        }
                    }
                    if (!ReceiptPresent(id)) throw new InvalidOperationException("Library full. Screenshot receipt kept; clear unused clips and retry.");
                    if (!_session.TrySave()) throw new IOException("Screenshot is queued; library save failed.");
                    await Task.Run(() => _inbox.Acknowledge(id));
                    if (_disposed) break;
                    _reported.Remove(id);
                    ShareXIntake.SetStatus(_session.Root, "Screenshot saved in History" + (_session.State.Settings.ShareXHistoryOnly ? "" : " and dock"));
                    _session.SetStatus("ShareX screenshot saved");
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    errors++;
                    if (!_disposed && _reported.Add(id)) _session.Error("Import ShareX", ex);
                }
            }
            if (!_disposed && errors > 0) ShareXIntake.SetStatus(_session.Root, $"{errors} screenshot(s) pending · files kept; see diagnostics. Other screenshots can continue.");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (!_disposed)
            {
                _session.Error("Import ShareX", ex);
                try { ShareXIntake.SetStatus(_session.Root, "Import pending · " + ex.GetType().Name + ". Receipt kept; see diagnostics and retry."); }
                catch (Exception statusError) when (statusError is IOException or UnauthorizedAccessException) { _session.Diagnostics.Record("ShareX status", statusError); }
            }
        }
    }
    public Task ScanFolder() => _folder.Scan();
    public void Dispose()
    { _disposed = true; _retry.Stop(); _watch.Dispose(); _folder.Dispose(); _session.Changed -= PolicyChanged; }
}
