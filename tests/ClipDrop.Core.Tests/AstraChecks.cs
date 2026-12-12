using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ClipDrop.Core;

internal static class AstraChecks
{
    private sealed class Fragmented(byte[] bytes) : MemoryStream(bytes, false)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default) =>
            base.ReadAsync(buffer[..Math.Min(1, buffer.Length)], token);
    }

    public static async Task Run(string root, Action<bool, string> check)
    {
        var folder = Path.Combine(root, "Astra — данные 👋");
        Directory.CreateDirectory(folder);
        void Reject<T>(Action action, string label) where T : Exception
        {
            try { action(); }
            catch (T) { check(true, label); return; }
            throw new Exception("Expected " + typeof(T).Name + " for " + label);
        }

        // Exhaust the neutral axis, then sample the RGB cube deterministically.
        var random = new Random(43015);
        check(Enumerable.Range(0, 256).All(n => ThemeColors.Gray((byte)n, (byte)n, (byte)n) == n),
            "Every neutral byte is an exact fixed point");
        static bool Gray(string color) => color.Length == 7 && color[1..3] == color[3..5] && color[3..5] == color[5..7];
        var style = new ShelfSettings { Theme = "Midnight", DockColor = "#8855FF", LibraryColor = "#FE9911" };
        var consistent = true;
        for (var i = 0; i < 2048; i++)
        {
            var source = $"#{random.Next(1 << 24):X6}";
            style.SharedBackgroundColor = style.AccentColor = source;
            var palette = ThemeColors.Resolve(style);
            consistent &= palette.Values.All(x => Gray(x) && x == ThemeColors.Neutral(x)) &&
                palette["DownloadsBackground"] == palette["DockBackground"] &&
                style.SharedBackgroundColor == source && style.AccentColor == source;
        }
        check(consistent, "2,048 imported RGB palettes resolve idempotently without modifying saved colors");
        var prefs = SettingsBundle.Export(style, folder);
        var package = SettingsBundle.Decode([..Encoding.UTF8.Preamble, ..prefs]);
        check(package.Settings.AccentColor == style.AccentColor && package.Settings.LibraryColor == style.LibraryColor,
            "UTF-8 BOM settings preserve original per-panel RGB values");
        Reject<JsonException>(() => SettingsBundle.Decode([.."{\"Version\":1,"u8, ..prefs.AsSpan(1)]),
            "Duplicate settings fields cannot override a reviewed value");
        Reject<EncoderFallbackException>(() => SnapshotJson.EncodeClipboard("bad\uD800"),
            "Malformed UTF-16 clipboard input cannot produce replacement characters in settings");
        var text = "{\"путь\":\"Дизайн 👩‍🎨.png\"}";
        check(Encoding.UTF8.GetString(SnapshotJson.EncodeClipboard(text)) == text,
            "Clipboard settings encoding round-trips Cyrillic and supplementary characters");
        var store = new StateStore(folder);
        var state = store.Load();
        store.Save(state);
        var writes = Enumerable.Range(1, 8).Select(i => {
            state.Settings.DockOpacity = i * 10;
            return store.SaveAsync(state);
        }).ToArray();
        check(store.Load().Settings.DockOpacity == 80 && writes.All(task => task.IsCompletedSuccessfully),
            "An immediate reload observes the last queued autosave and never an intermediate revision");
        await Task.WhenAll(writes);
        var shelf = Path.Combine(folder, "shelf.json");
        var saved = File.ReadAllBytes(shelf);
        Reject<InvalidDataException>(() => StateStore.ReadSnapshot([.."{\"unknown\":\""u8, 0xC0, 0x80, .."\","u8, ..saved.AsSpan(1)]),
            "Ill-formed UTF-8 is detected even in an unused property");
        check(StateStore.ReadSnapshot([..Encoding.UTF8.Preamble, ..saved]).SchemaVersion == ShelfState.CurrentSchema,
            "Existing shelves with UTF-8 BOM remain readable");
        var future = "{\"SchemaVersion\":999,\"Items\":\"future-format\"}";
        File.WriteAllText(shelf, future);
        Reject<NotSupportedException>(() => store.Load(), "Future schema wins over incompatible fields and a valid older backup");
        Reject<InvalidOperationException>(() => store.Save(state), "Failed reload revokes write permission on the same store");
        check(File.ReadAllText(shelf) == future, "Future shelf remains byte-for-byte unchanged");
        Reject<InvalidDataException>(() => SettingsBundle.ReadBounded(shelf, 1), "ReadBounded enforces the byte cap before reading");

        var assets = new AssetStore(Path.Combine(folder, "assets"));
        byte[] raw = [1, 2, 3, 4];
        var blobs = await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => Task.Run(() => assets.WriteBlob(raw))));
        check(blobs.Distinct().Count() == 1, "Twelve content-addressed writers converge on one blob");
        var bin = Path.Combine(assets.Root, "clipboard", blobs[0] + ".bin");
        File.WriteAllBytes(bin, [1, 2, 3, 5]);
        Reject<InvalidDataException>(() => assets.WriteBlob(raw), "Same-size corrupt clipboard cache is never silently reused");
        var image = assets.WriteFigmaPng(raw);
        File.WriteAllBytes(image, [9]);
        Reject<InvalidDataException>(() => assets.WriteFigmaPng(raw), "A damaged Figma cache file blocks reuse");
        check(File.ReadAllBytes(image).SequenceEqual(new byte[] { 9 }) && !Directory.EnumerateFiles(assets.Root, "*.tmp", SearchOption.AllDirectories).Any(),
            "Corrupt assets are preserved and competing writers clean their own staging files");

        var now = DateTimeOffset.UtcNow;
        var profile = Guid.NewGuid().ToString("D");
        const string good = @"d:\Работа\съёмка 👨‍👩‍👧‍👦.tif";
        var catalog = Path.Combine(folder, "browser");
        byte[] Encode(long revision, string path = good, string? id = null) =>
            JsonSerializer.SerializeToUtf8Bytes(new BrowserDownloadMessage {
                Version = 1, Type = "downloads", ProfileId = id ?? profile, Revision = revision,
                CapturedUtc = now, Files = [new BrowserDownload(path, now)]
            }, BrowserDownloads.Json);
        check(BrowserDownloads.IsLocalWindowsPath(good) && BrowserDownloads.IsLocalWindowsPath(good.Replace('\\', '/')),
            "Local paths allow Cyrillic, emoji and either drive separator");
        string[] invalid = [@"\\server\share\x", @"\\?\C:\a", @"C:foo", @"C:\foo\..\bar", @"C:\foo\.\b",
            @"D:\foo:stream", @"C:\LPT¹.txt", @"C:\aux .ext", @"C:\CONOUT$\b", @"D:\a\\b", "C:\\a. ",
            @"C:\a.\b", "C:\\a\nb", "C:\\\uD800", "C:\\bad\uDC00", "C:\\bad?", "C:\\", "not-a-path"];
        check(!invalid.Any(BrowserDownloads.IsLocalWindowsPath), "Drive validation rejects 18 ambiguous, malformed, reserved or redirected paths");
        check(Enumerable.Range(0, 1024).All(i => {
            var stem = $@"D:\Чертежи\{random.Next():x}_{i} 🐈";
            return BrowserDownloads.IsLocalWindowsPath(stem + ".txt") && !BrowserDownloads.IsLocalWindowsPath(stem + ":ads");
        }), "1,024 generated valid names accepted and all stream suffixes rejected");
        Reject<InvalidDataException>(() => BrowserDownloads.SaveFromChrome(catalog, Encode(1, @"C:\x.crdownload")),
            "Native intake rejects unfinished files before creating a catalog");
        Reject<InvalidDataException>(() => BrowserDownloads.SaveFromChrome(catalog, Encode(1, @"C:\AUX.png")),
            "Native intake blocks reserved devices before I/O");
        Reject<InvalidDataException>(() => BrowserDownloads.Decode(Encode(BrowserDownloads.MaxRevision + 1)),
            "A revision above the JavaScript safe integer range is rejected");
        Reject<InvalidDataException>(() => BrowserDownloads.Decode(Encode(1, good, profile + " ")),
            "Profile names cannot smuggle trailing whitespace into a filename");
        var bytes = Encode(1);
        Reject<JsonException>(() => BrowserDownloads.Decode([.."{\"revision\":2,"u8, ..bytes.AsSpan(1)]), "Duplicate native fields are rejected");
        Reject<JsonException>(() => BrowserDownloads.Decode([.."{\"url\":\"secret\","u8, ..bytes.AsSpan(1)]), "Unexpected native fields never reach disk");
        using var wire = new MemoryStream();
        await BrowserDownloads.WriteFrame(wire, bytes, default);
        using var chunks = new Fragmented(wire.ToArray());
        check((await BrowserDownloads.ReadFrame(chunks, default)).SequenceEqual(bytes), "Headers and payloads may arrive one byte at a time");
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        Reject<OperationCanceledException>(() => BrowserDownloads.ReadFrame(chunks, canceled.Token).GetAwaiter().GetResult(),
            "A canceled pipe read is never treated as an empty catalog");
        var revisions = Enumerable.Range(1, 12).OrderBy(_ => random.Next()).ToArray();
        await Task.WhenAll(revisions.Select(i => Task.Run(() => BrowserDownloads.SaveFromChrome(catalog, Encode(i)))));
        var file = Path.Combine(catalog, profile + ".json");
        check(BrowserDownloads.Decode(File.ReadAllBytes(file)).Revision == 12 && !BrowserDownloads.SaveFromChrome(catalog, Encode(12)),
            "Concurrent snapshots and replays never regress the accepted revision");
        File.WriteAllBytes(file, Encode(90, good, Guid.NewGuid().ToString("D")));
        check(BrowserDownloads.SaveFromChrome(catalog, Encode(13)), "Mismatched profile content cannot lock out its rightful writer");
        for (var i = 1; i < BrowserDownloads.MaximumProfiles; i++)
            BrowserDownloads.SaveFromChrome(catalog, Encode(1, good, Guid.NewGuid().ToString("D")));
        Reject<InvalidDataException>(() => BrowserDownloads.SaveFromChrome(catalog, Encode(1, good, Guid.NewGuid().ToString("D"))),
            "New profiles respect the catalog limit");
        check(BrowserDownloads.SaveFromChrome(catalog, Encode(14)) && !Directory.EnumerateFiles(catalog, "*.tmp").Any(),
            "Existing profiles can still refresh at the limit without leaked staging files");
    }
}
