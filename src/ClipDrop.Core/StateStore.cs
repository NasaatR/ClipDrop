using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;

namespace ClipDrop.Core;

public sealed partial class StateStore
{
    private readonly string _path;
    private bool _recovered;
    private volatile bool _loaded;
    private int? _migrationVersion;
    private string? _migrationSource;
    private readonly object _gate = new();
    private readonly object _queue = new();
    private Task _writeTail = Task.CompletedTask;
    private static readonly JsonSerializerOptions Json = new() {
        WriteIndented = true, Converters = { new JsonStringEnumConverter() }
    };
    public string Root { get; }
    public string? RecoveryNotice { get; private set; }

    public StateStore(string root)
    {
        Root = Path.GetFullPath(root);
        _path = Path.Combine(Root, "shelf.json");
    }

    public ShelfState Load()
    {
        lock (_queue)
        {
            // Reload is an ordering boundary just like backup restore. Wait for
            // earlier writes without holding the disk gate. A failed write is
            // reported to its SaveAsync caller and cannot mask a readable backup.
            _writeTail.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing).GetAwaiter().GetResult();
            return LoadAfterWrites();
        }
    }

    private ShelfState LoadAfterWrites()
    {
        lock (_gate)
        {
            // A failed reload (including a future schema) revokes prior write permission.
            _loaded = _recovered = false;
            _migrationVersion = null; _migrationSource = RecoveryNotice = null;
            Directory.CreateDirectory(Root);
            RestorePaths.Check(Root);
            var hasBackup = RestorePaths.Exists(_path + ".bak");
            if (hasBackup) RestorePaths.Check(_path + ".bak");
            if (!RestorePaths.Exists(_path))
            {
                if (hasBackup) return Recover();
                _loaded = true;
                return new ShelfState();
            }
            RestorePaths.Check(_path);
            try { var state = LoadFile(_path); _loaded = true; return state; }
            catch (Exception ex) when (ex is JsonException or InvalidDataException)
            {
                return Recover();
            }
        }
    }

    private ShelfState Recover()
    {
        try
        {
            var state = LoadFile(_path + ".bak");
            _recovered = true;
            _loaded = true;
            RecoveryNotice = "Recovered the previous saved shelf. The damaged file will be kept for recovery.";
            return state;
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidDataException)
        {
            throw new InvalidDataException("The shelf could not be read. Its files have been preserved. Back up the data folder before attempting recovery.", ex);
        }
    }

    private ShelfState LoadFile(string path)
    {
        var state = Read(path, out var originalVersion);
        if (originalVersion < ShelfState.CurrentSchema) { _migrationVersion = originalVersion; _migrationSource = path; }
        return state;
    }

    private static ShelfState Read(string path, out int originalVersion)
    {
        return ReadContents(File.ReadAllBytes(path), out originalVersion);
    }
    public static ShelfState ReadSnapshot(byte[] bytes) => ReadContents(bytes, out _);
    private static int ReadSchema(ReadOnlySpan<byte> data)
    {
        // A future format may exceed our document depth even before its version
        // field. Scan top-level keys without materializing or binding that data.
        if (data.StartsWith(Encoding.UTF8.Preamble)) data = data[Encoding.UTF8.Preamble.Length..];
        var reader = new Utf8JsonReader(data, new JsonReaderOptions { MaxDepth = int.MaxValue });
        if (reader.Read() && reader.TokenType == JsonTokenType.StartObject)
        {
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                if (!reader.ValueTextEquals("SchemaVersion"u8)) { reader.Skip(); continue; }
                if (!reader.Read() || reader.TokenType != JsonTokenType.Number) break;
                if (reader.GetDouble() > ShelfState.CurrentSchema)
                    throw new NotSupportedException("This shelf requires a newer ClipDrop.");
                if (reader.TryGetInt32(out var schema)) return schema;
                break;
            }
        }
        throw new InvalidDataException("Missing or invalid shelf schema.");
    }

    private static ShelfState ReadContents(byte[] contents, out int originalVersion)
    {
        var schema = ReadSchema(contents);
        using var document = SnapshotJson.Open(contents, 64);
        var root = document.RootElement;
        if (!root.TryGetProperty("Items", out var items) || items.ValueKind != JsonValueKind.Array ||
            !root.TryGetProperty("Settings", out var settings) || settings.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("The saved shelf structure is incomplete.");
        var state = document.RootElement.Deserialize<ShelfState>(Json)
            ?? throw new InvalidDataException("The saved shelf is empty.");
        originalVersion = state.SchemaVersion;
        if (state.SchemaVersion == 1) state.SchemaVersion = ShelfState.CurrentSchema;
        else if (!document.RootElement.TryGetProperty("Trash", out _)) throw new InvalidDataException("The saved trash structure is incomplete.");
        if (originalVersion is >= 1 and < ShelfState.CurrentSchema) state.SchemaVersion = ShelfState.CurrentSchema;
        if (state.SchemaVersion != ShelfState.CurrentSchema || state.Settings is null || state.Items is null || state.Trash is null)
            throw new InvalidDataException("Invalid shelf structure.");
        if (originalVersion < 15 && document.RootElement.TryGetProperty("Settings", out var preferences) && preferences.ValueKind == JsonValueKind.Object)
        {
            // Older shelves without the preference were unlinked, even though new installs link by default.
            if (!preferences.TryGetProperty(nameof(ShelfSettings.MatchDownloadsDockSize), out _))
                state.Settings.MatchDownloadsDockSize = false;
        }
        // Check required wire fields before accepting defaults supplied by the DTO.
        // The same typed validation below runs once for both loading and saving.
        void CheckStoredItem(JsonElement item)
        {
            if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("InHistory", out _) ||
                !item.TryGetProperty("HistoryOnly", out _) || !item.TryGetProperty("LastSavedUtc", out _))
                throw new InvalidDataException("The saved history structure is incomplete.");
            if (schema >= 9 && (!item.TryGetProperty("CaptureOrigin", out _) || !item.TryGetProperty("CaptureReceiptId", out _)))
                throw new InvalidDataException("The screenshot origin structure is incomplete.");
            if (schema >= 15 && !item.TryGetProperty(nameof(ShelfItem.KeepAfterUse), out _))
                throw new InvalidDataException("The saved clip is missing its Keep after use setting.");
            if (schema == ShelfState.CurrentSchema && (!item.TryGetProperty("Id", out _) || !item.TryGetProperty("Kind", out _) ||
                !item.TryGetProperty("Content", out _)))
                throw new InvalidDataException("The saved clip structure is incomplete.");
        }
        if (schema >= 8)
            foreach (var item in items.EnumerateArray()) CheckStoredItem(item);
        if (originalVersion >= 2)
        {
            var rawTrash = document.RootElement.GetProperty("Trash");
            if (rawTrash.ValueKind != JsonValueKind.Array) throw new InvalidDataException("Invalid trash entry.");
            foreach (var entry in rawTrash.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.Object || !entry.TryGetProperty("Item", out var itemElement) || itemElement.ValueKind != JsonValueKind.Object)
                    throw new InvalidDataException("Invalid trash entry.");
                if (schema >= 8) CheckStoredItem(itemElement);
            }
        }
        if (schema >= 5 && (!root.TryGetProperty("Panels", out var panels) || panels.ValueKind != JsonValueKind.Array ||
            !root.TryGetProperty("ActivePanelId", out _) || panels.EnumerateArray().Any(p =>
                p.ValueKind != JsonValueKind.Object || !p.TryGetProperty("Id", out _) || !p.TryGetProperty("ClipIds", out _) ||
                schema >= 7 && !p.TryGetProperty("Stacks", out _))))
            throw new InvalidDataException("The saved panel structure is incomplete.");
        ValidateState(state, loadedSchema: schema);
        return state;
    }

    private static void ValidateState(ShelfState state, int? loadedSchema)
    {
        if (state is null || state.SchemaVersion != ShelfState.CurrentSchema || state.Settings is null || state.Items is null || state.Trash is null)
            throw new InvalidDataException("Invalid shelf structure.");
        if (state.Settings.DockDirection is not ("Auto" or "Left" or "Right")) throw new InvalidDataException("Invalid clip panel direction.");
        InteractionSettings.Validate(state.Settings);
        SiteRouting.Validate(state.Settings.SiteRoutes);
        if (state.Settings.RoutingSinceUtc is { } armed &&
            (armed < DateTimeOffset.UnixEpoch || state.Settings.SiteRoutes.Count == 0))
            throw new InvalidDataException("Invalid site routing activation.");
        if (state.Trash.Any(t => t is null || t.Item is null || !Guid.TryParse(t.Batch, out _))) throw new InvalidDataException("Invalid trash entry.");
        var all = state.Items.Concat(state.Trash.Select(t => t.Item)).ToArray();
        if (all.Any(i => i is null || !Guid.TryParse(i.Id, out _) || i.Title is null || i.Group is null || i.Group.Length > 40 || i.Content is null || !Enum.IsDefined(i.Kind)))
            throw new InvalidDataException("Invalid shelf item.");
        if (all.Select(i => i.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() != all.Length)
            throw new InvalidDataException("Duplicate shelf identities.");
        foreach (var item in all)
        {
            if (item.CaptureOrigin is not ("" or "ShareX") || item.CaptureReceiptId is null ||
                (item.CaptureOrigin == "ShareX" ? !Guid.TryParseExact(item.CaptureReceiptId, "N", out _) : item.CaptureReceiptId.Length != 0))
                throw new InvalidDataException("Invalid screenshot origin.");
            if (item.SourceUrl is not null && (item.SourceUrl.Length > 8192 || !Uri.TryCreate(item.SourceUrl, UriKind.Absolute, out var source) || source.Scheme is not ("http" or "https")))
                throw new InvalidDataException("Invalid image source URL.");
            if (item.FilePath is not null && LocalPathGuard.HasForbiddenPathChars(item.FilePath))
                throw new InvalidDataException("Invalid shelf file path.");
            if (item.Kind is ItemKind.File or ItemKind.Folder or ItemKind.Image && string.IsNullOrWhiteSpace(item.FilePath))
                throw new InvalidDataException("Invalid shelf file path.");
            if (item.OwnedAsset && !LocalPathGuard.TryNormalizeLocalPath(item.FilePath, out _))
                throw new InvalidDataException("Invalid owned asset path.");
            if (loadedSchema.HasValue && item.Kind == ItemKind.File && MediaFiles.IsImage(item.FilePath)) item.Kind = ItemKind.Image;
        }
        var receiptIds = all.Where(i => i.CaptureOrigin == "ShareX").Select(i => i.CaptureReceiptId).ToArray();
        if (receiptIds.Distinct(StringComparer.OrdinalIgnoreCase).Count() != receiptIds.Length)
            throw new InvalidDataException("Duplicate screenshot receipt identities.");
        if (loadedSchema is 1 or 2) PinOrdering.Migrate(state);
        if (loadedSchema is < 5) PanelSets.Migrate(state);
        if (loadedSchema is null)
        {
            // CaptureActive reconciles deleted slots and prunes stacks. Reject
            // malformed references before that code can dereference or edit them.
            if (state.Panels is null || state.Panels.Any(p => p is null || p.ClipIds is null || p.Stacks is null ||
                p.Stacks.Any(s => s is null || s.ClipIds is null)))
                throw new InvalidDataException("Invalid panel references.");
            PanelSets.CaptureActive(state);
        }
        var identities = all.Select(i => i.Id).ToHashSet();
        if (state.Panels is null || state.Panels.Count is < 1 or > PanelSets.Maximum ||
            state.Panels.Any(p => p is null || !Guid.TryParse(p.Id, out _) || string.IsNullOrWhiteSpace(p.Name) || p.Name.Length > 60 || p.ClipIds is null ||
                p.ClipIds.Count > identities.Count || p.ClipIds.Distinct().Count() != p.ClipIds.Count || p.ClipIds.Any(id => !identities.Contains(id))) ||
            state.Panels.Select(p => p.Id).Distinct().Count() != state.Panels.Count || !state.Panels.Any(p => p.Id == state.ActivePanelId && p.ClosedUtc is null))
            throw new InvalidDataException("Invalid saved panels.");
        if (state.Panels.Any(p => {
            if (p.Stacks is null || p.Stacks.Count > p.ClipIds.Count / 2) return true;
            var panelClips = p.ClipIds.ToHashSet();
            return p.Stacks.Any(s => s is null || !Guid.TryParse(s.Id, out _) || identities.Contains(s.Id) || s.ClipIds is null || s.ClipIds.Count < 2 || s.ClipIds.Any(id => !panelClips.Contains(id))) ||
                p.Stacks.Select(s => s.Id).Distinct().Count() != p.Stacks.Count ||
                p.Stacks.SelectMany(s => s.ClipIds).Distinct().Count() != p.Stacks.Sum(s => s.ClipIds.Count);
        }))
            throw new InvalidDataException("Invalid clip stacks.");
        if (state.Panels.Count(p => p.Window?.IsOpen == true) > PanelSets.MaximumWindows ||
            state.Panels.Any(p => p.Window is { } w && (w.Layout is null || string.IsNullOrWhiteSpace(w.Layout.DisplayId) ||
                w.Layout.DisplayId.Length > 1024 || w.IsOpen && (w.ClosedUtc is not null || p.ClosedUtc is not null) ||
                w.Layout.OffsetX is double x && (!double.IsFinite(x) || Math.Abs(x) > 100000) ||
                w.Layout.OffsetY is double y && (!double.IsFinite(y) || Math.Abs(y) > 100000) ||
                w.Layout.AnchorX is double ax && (!double.IsFinite(ax) || Math.Abs(ax) > 100000) ||
                w.Layout.AnchorY is double ay && (!double.IsFinite(ay) || Math.Abs(ay) > 100000))))
            throw new InvalidDataException("Invalid independent panel windows.");
        if (loadedSchema.HasValue) PanelSets.ApplyActive(state);
        var downloads = state.Settings.DownloadsLayout;
        if (state.Settings.DownloadsSource is not ("Auto" or "Chrome" or "Folder") || state.Settings.DownloadsFolder is null || state.Settings.DownloadsFolder.Length > 32767 ||
            downloads is null || downloads.DisplayId is null || downloads.DisplayId.Length > 1024 ||
            downloads.OffsetX is double dx && (!double.IsFinite(dx) || Math.Abs(dx) > 100000) ||
            downloads.OffsetY is double dy && (!double.IsFinite(dy) || Math.Abs(dy) > 100000) ||
            downloads.AnchorX is double ax && (!double.IsFinite(ax) || Math.Abs(ax) > 100000) ||
            downloads.AnchorY is double ay && (!double.IsFinite(ay) || Math.Abs(ay) > 100000))
            throw new InvalidDataException("Invalid downloads preferences.");
        foreach (var item in all.Where(i => i.Clipboard is not null))
        {
            var snapshot = item.Clipboard!;
            if (snapshot.Identity is null || snapshot.Formats is null || snapshot.Formats.Count is < 1 or > 128 || snapshot.Formats.Sum(f => f is null ? 0L : f.Length) > 64L * 1024 * 1024 ||
                snapshot.Formats.Any(f => f is null || f.Hash is null || f.Hash.Length != 64 || !f.Hash.All(Uri.IsHexDigit) || f.Length is < 1 or > 64 * 1024 * 1024 || !ClipboardFormats.IsValidStoredFormat(f)))
                throw new InvalidDataException("Invalid clipboard snapshot.");
        }
        if (state.Settings.LibraryLayout is { } libraryLayout &&
            (libraryLayout.DisplayId is null || libraryLayout.DisplayId.Length > 1024 ||
             libraryLayout.OffsetX is double lx && (!double.IsFinite(lx) || Math.Abs(lx) > 100000) ||
             libraryLayout.OffsetY is double ly && (!double.IsFinite(ly) || Math.Abs(ly) > 100000) ||
             libraryLayout.AnchorX is double lax && (!double.IsFinite(lax) || Math.Abs(lax) > 100000) ||
             libraryLayout.AnchorY is double lay && (!double.IsFinite(lay) || Math.Abs(lay) > 100000)))
            throw new InvalidDataException("Invalid library display layout.");
        if (state.Settings.SavedStyles is null || state.Settings.SavedStyles.Count > 20 ||
            state.Settings.SavedStyles.Any(s => s is null || !Guid.TryParse(s.Id, out _) || string.IsNullOrWhiteSpace(s.Name) || s.Name.Length > 40 || s.Style is null) ||
            state.Settings.SavedStyles.Select(s => s.Id).Distinct().Count() != state.Settings.SavedStyles.Count ||
            state.Settings.SavedStyles.Count(s => s.IsDefault) > 1)
            throw new InvalidDataException("Invalid saved styles.");
        foreach (var style in state.Settings.SavedStyles) style.Layout?.Validate();
        if (state.Settings.ShareXWatchFolder is null || state.Settings.ShareXWatchFolder.Length > 32767 ||
            state.Settings.ShareXWatchFolder.IndexOf('\0') >= 0)
            throw new InvalidDataException("Invalid ShareX screenshots folder.");
        if (state.Settings.DownloadsLayouts is null || state.Settings.DownloadsLayouts.Count > 64 ||
            state.Settings.DownloadsLayouts.Any(d => d is null || string.IsNullOrWhiteSpace(d.DisplayId) || d.DisplayId.Length > 1024 ||
                d.OffsetX is double x && (!double.IsFinite(x) || Math.Abs(x) > 100000) || d.OffsetY is double y && (!double.IsFinite(y) || Math.Abs(y) > 100000) ||
                d.AnchorX is double ax && (!double.IsFinite(ax) || Math.Abs(ax) > 100000) || d.AnchorY is double ay && (!double.IsFinite(ay) || Math.Abs(ay) > 100000)) ||
            state.Settings.DownloadsLayouts.Select(d => d.DisplayId).Distinct(StringComparer.OrdinalIgnoreCase).Count() != state.Settings.DownloadsLayouts.Count)
            throw new InvalidDataException("Invalid downloads display layouts.");
        if (state.Settings.Docks is null || state.Settings.Docks.Count > 64 || state.Settings.HomeDisplayId is null ||
            state.Settings.Docks.Any(d => d is null || string.IsNullOrWhiteSpace(d.DisplayId) || d.DisplayId.Length > 1024 ||
                d.OffsetX is double x && (!double.IsFinite(x) || Math.Abs(x) > 100000) || d.OffsetY is double y && (!double.IsFinite(y) || Math.Abs(y) > 100000) ||
                d.AnchorX is double ax && (!double.IsFinite(ax) || Math.Abs(ax) > 100000) || d.AnchorY is double ay && (!double.IsFinite(ay) || Math.Abs(ay) > 100000)) ||
            state.Settings.Docks.Select(d => d.DisplayId).Distinct(StringComparer.OrdinalIgnoreCase).Count() != state.Settings.Docks.Count)
            throw new InvalidDataException("Invalid monitor layout.");
        if (state.Settings.MotionStyle is null || state.Settings.DownloadsDirection is null || state.Settings.DownloadsRevealMode is null)
            throw new InvalidDataException("Invalid shelf settings.");
        foreach (var style in state.Settings.SavedStyles.Select(s => s.Style).Prepend(state.Settings))
        {
            if (style.Theme is null || style.DockPalette is null || style.LibraryPalette is null ||
                style.DockColor is null || style.LibraryColor is null || style.AccentColor is null || style.SharedBackgroundColor is null ||
                !AppearanceStyle.TryColor(style.DockColor, out _) || !AppearanceStyle.TryColor(style.LibraryColor, out _) ||
                !AppearanceStyle.TryColor(style.AccentColor, out _) || !AppearanceStyle.TryColor(style.SharedBackgroundColor, out _))
                throw new InvalidDataException("Invalid appearance settings.");
            if (style.PngIcons is null || style.PngIcons.Count > 64 || style.PngIcons.Any(p => p.Key.Length is < 1 or > 40 || p.Value is null || p.Value.Length != 64 || !p.Value.All(Uri.IsHexDigit)))
                throw new InvalidDataException("Invalid icon preferences.");
        }
    }

    public void Save(ShelfState state) => SaveAsync(state).GetAwaiter().GetResult();

    public Task SaveAsync(ShelfState state)
    {
        // Encode while the caller owns mutable state. The disk worker only receives
        // immutable bytes, and the queue preserves call order even after a failure.
        lock (_queue)
        {
            var bytes = CaptureSnapshot(state);
            return _writeTail = _writeTail.ContinueWith(_ => SaveBytes(bytes),
                System.Threading.CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        }
    }
    public byte[] CaptureSnapshot(ShelfState state)
    {
        if (!_loaded) throw new InvalidOperationException("Load the shelf before capturing it.");
        return EncodeSnapshot(state);
    }
    internal static byte[] EncodeSnapshot(ShelfState state)
    {
        ValidateState(state, loadedSchema: null);
        return JsonSerializer.SerializeToUtf8Bytes(state, Json);
    }
    private void SaveBytes(byte[] bytes)
    {
        lock (_gate)
        {
            if (!_loaded) throw new InvalidOperationException("Load the shelf before saving it.");
            RestorePaths.Check(Root);
            if (RestorePaths.Exists(_path)) RestorePaths.Check(_path);
            if (RestorePaths.Exists(_path + ".bak")) RestorePaths.Check(_path + ".bak");
            // Keep an immutable pre-migration copy; ordinary .bak rotates on every save.
            if (_migrationVersion is int old && _migrationSource is string source)
            {
                var backup = _path + ".schema-" + old + "-before-v" + ShelfState.CurrentSchema + ".bak";
                if (!File.Exists(backup)) File.Copy(source, backup, false);
                _migrationVersion = null; _migrationSource = null;
            }
            var temporary = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write,
                    FileShare.None, 4096, FileOptions.WriteThrough))
                {
                    output.Write(bytes);
                    output.Flush(true);
                }
                if (File.Exists(_path))
                {
                    // Keep the verified .bak untouched during recovery, without
                    // opening a gap where the primary file does not exist.
                    var previous = _recovered ? _path + ".corrupt-" + Guid.NewGuid().ToString("N") : _path + ".bak";
                    File.Replace(temporary, _path, previous);
                }
                else File.Move(temporary, _path);
                _recovered = false;
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
    }
}
