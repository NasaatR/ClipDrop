using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using ClipDrop.Core;

internal static class PreferencesIntakeChecks
{
    public static void Run(string root, Action<bool, string> check)
    {
        void Reject(Action run, string name)
        { try { run(); } catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException or NotSupportedException or JsonException or IOException) { check(true, name); return; } throw new Exception(name); }
        var folder = Path.Combine(root, "portable-settings"); Directory.CreateDirectory(Path.Combine(folder, "icons"));
        var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRZkAAAAASUVORK5CYII=");
        var hash = Convert.ToHexString(SHA256.HashData(png)); File.WriteAllBytes(Path.Combine(folder, "icons", hash + ".png"), png);
        var settings = new ShelfSettings { DockOpacity = 0, DockSpacing = 0, AlwaysOnTop = false, AnimationsEnabled = false,
            MiddleClickDeletes = false, MirrorDocks = true, AllDockDisplays = true, MirrorDownloads = false,
            DownloadsFolder = @"C:\Users\Artist\Избранное", DownloadsRows = 7, ShareXEnabled = true, ShareXHistoryOnly = true,
            SharedBackgroundColor = "#152535", DockMaxWidth = 880, MotionDuration = 370 };
        settings.PngIcons["Save"] = hash;
        settings.Docks.Add(new DockLayout { DisplayId = "retained-screen", OffsetX = 180, OffsetY = 50, Enabled = false });
        settings.SavedStyles.Add(new SavedStyle { Name = "My actual setup", Style = settings.Snapshot() });
        var exported = SettingsBundle.Export(settings, folder);
        var package = SettingsBundle.Decode(exported);
        check(JsonSerializer.Serialize(settings) == JsonSerializer.Serialize(package.Settings), "Settings-only export preserves every serialized preference, false/zero, saved styles and display layouts");
        check(package.Icons.Count == 1 && package.Icons[hash].SequenceEqual(png), "Portable settings embed and deduplicate custom PNG bytes including saved styles");
        using (var doc = JsonDocument.Parse(exported)) check(!doc.RootElement.TryGetProperty("Items", out _) && !doc.RootElement.TryGetProperty("Trash", out _), "Settings-only file contains no library or clipboard payloads");
        var target = new ShelfState(); var original = ShelfItem.FromText("Keep private library data"); target.Items.Add(original);
        var sameSettingsObject = target.Settings; SettingsBundle.Apply(package.Settings, target.Settings);
        check(ReferenceEquals(sameSettingsObject, target.Settings) && target.Items.Single() == original && !target.Settings.MiddleClickDeletes && target.Settings.DockOpacity == 0,
            "Settings import preserves the shared preference object, clip identities, explicit false and zero");
        package.Settings.SavedStyles[0].Name = "Mutated source";
        check(target.Settings.SavedStyles.Single().Name == "My actual setup", "Imported settings own independent saved-style objects");
        var destination = Path.Combine(root, "imported-settings"); SettingsBundle.InstallIcons(package, destination);
        check(File.ReadAllBytes(Path.Combine(destination, "icons", hash + ".png")).SequenceEqual(png), "Import installs verified content-addressed icon bytes in the destination");
        var corrupted = JsonNode.Parse(exported)!; corrupted["Icons"]![hash] = Convert.ToBase64String(new byte[] { 1, 2, 3 });
        Reject(() => SettingsBundle.Decode(JsonSerializer.SerializeToUtf8Bytes(corrupted)), "Changed settings icon payloads are rejected before preferences change");
        corrupted = JsonNode.Parse(exported)!; corrupted["Version"] = 99;
        Reject(() => SettingsBundle.Decode(JsonSerializer.SerializeToUtf8Bytes(corrupted)), "Future settings bundles are refused without a reset");
        corrupted = JsonNode.Parse(exported)!; corrupted["Settings"]!["FuturePreference"] = true;
        Reject(() => SettingsBundle.Decode(JsonSerializer.SerializeToUtf8Bytes(corrupted)), "Unknown settings fields cannot be silently discarded on import");
        corrupted = JsonNode.Parse(exported)!; corrupted.AsObject().Remove("Settings");
        Reject(() => SettingsBundle.Decode(JsonSerializer.SerializeToUtf8Bytes(corrupted)), "Incomplete settings bundles cannot masquerade as factory defaults");
        corrupted = JsonNode.Parse(exported)!; corrupted["Icons"]!.AsObject().Clear();
        Reject(() => SettingsBundle.Decode(JsonSerializer.SerializeToUtf8Bytes(corrupted)), "Missing portable icon assets reject the import");
        File.Delete(Path.Combine(folder, "icons", hash + ".png"));
        Reject(() => SettingsBundle.Export(settings, folder), "Missing local custom icons fail export explicitly");

        var screenA = new DisplayArea("a", "A", 0, 0, 1920, 1080, true); var screenB = new DisplayArea("b", "B", -1920, 0, 1920, 1080);
        var screens = new ShelfSettings { MirrorDocks = true, AllDockDisplays = true };
        DockPlanning.Plan(screens, new[] { screenA, screenB }); screens.Docks[1].Enabled = false; screens.Docks[1].OffsetX = 87;
        check(DockPlanning.Plan(screens, new[] { screenA, screenB }).Count == 2, "Every-display clip mode overrides old per-display exclusions without erasing them");
        screens.AllDockDisplays = false;
        check(DockPlanning.Plan(screens, new[] { screenA, screenB }).Count == 1 && screens.Docks[1].OffsetX == 87, "Selected-display mode restores the previous exclusion and independent position");
        screens.AllDockDisplays = true; var screenC = new DisplayArea("c", "C", 1920, 0, 2560, 1440);
        check(DockPlanning.Plan(screens, new[] { screenA, screenB, screenC }).Count == 3, "Every-display clip mode automatically includes a newly connected monitor");

        var queueRoot = Path.Combine(root, "sharex-queue"); var inbox = new ShareXInbox(queueRoot);
        Reject(() => inbox.Enqueue(png, ".png", "private.png", "private", () => false), "Disabled ShareX intake creates no private screenshot spool");
        check(!Directory.Exists(Path.Combine(queueRoot, "assets")), "Disabled intake performs no managed payload writes");
        inbox.SetPaused(true);
        Reject(() => inbox.Enqueue(png, ".png", "private.png", "private", () => true), "Durable pause marker blocks imports even when a closed app has older enabled settings");
        inbox.SetPaused(false);
        var ids = Enumerable.Range(0, 6).Select(_ => Task.Run(() => inbox.Enqueue(png, ".png", "Снимок 1.png", "same capture", () => true).Id)).ToArray(); Task.WaitAll(ids);
        check(ids.Select(t => t.Result).Distinct().Count() == 1 && inbox.PendingIds().Length == 1, "Concurrent repeat actions produce one durable receipt and one owned screenshot");
        var receiptId = ids[0].Result; var received = new ShareXInbox(queueRoot).Read(receiptId);
        check(received.Bytes.SequenceEqual(png) && received.Receipt.Title == "Снимок 1.png", "A restarted intake reads unchanged original-encoding bytes and Unicode titles");
        inbox.Acknowledge(receiptId);
        check(inbox.PendingIds().Length == 0 && File.Exists(received.Path), "Acknowledgement removes only the receipt and never a committed payload");
        check(inbox.Enqueue(png, ".png", "Снимок 1.png", "same capture", () => true).Id == receiptId, "Redelivery after an acknowledgement crash retains the canonical receipt identity");
        var second = inbox.Enqueue(png, ".png", "Second.png", "distinct capture", () => true);
        check(second.Id != receiptId, "Distinct captures with identical image bytes retain separate identities");
        var receiptFile = Path.Combine(inbox.DirectoryPath, second.Id + ".json"); File.WriteAllText(receiptFile, "{}");
        Reject(() => inbox.Read(second.Id), "Corrupt ShareX receipts fail explicitly and keep recovery bytes");
        check(File.Exists(receiptFile) && File.Exists(received.Path), "Corrupt intake never prunes accepted assets or receipts");
        Reject(() => inbox.Read("../escape"), "Receipt path traversal is rejected");
        var capacity = new ShareXInbox(Path.Combine(root, "sharex-capacity"));
        for (var i = 0; i < ShareXInbox.MaximumPending; i++) capacity.Enqueue(png, ".png", "capture.png", i.ToString(), () => true);
        Reject(() => capacity.Enqueue(png, ".png", "overflow.png", "overflow", () => true), "A full ShareX inbox reports backpressure instead of losing an accepted screenshot");
        check(capacity.PendingIds().Length == ShareXInbox.MaximumPending, "Backpressure preserves the complete accepted queue");

        var legacyRoot = Path.Combine(root, "schema8-sharex"); var store = new StateStore(legacyRoot); var state = store.Load();
        state.Items.Add(ShelfItem.FromText("Old history"));
        var legacy = JsonNode.Parse(store.CaptureSnapshot(state))!; legacy["SchemaVersion"] = 8;
        foreach (var item in legacy["Items"]!.AsArray()) { item!.AsObject().Remove("CaptureOrigin"); item.AsObject().Remove("CaptureReceiptId"); }
        var legacyBytes = JsonSerializer.SerializeToUtf8Bytes(legacy); File.WriteAllBytes(Path.Combine(legacyRoot, "shelf.json"), legacyBytes);
        var migration = new StateStore(legacyRoot); var migrated = migration.Load(); migration.Save(migrated);
        check(migrated.SchemaVersion == ShelfState.CurrentSchema && migrated.Items.Single().CaptureOrigin == "" && !migrated.Settings.ShareXEnabled,
            "Schema-8 migration leaves old clip origins unknown and ShareX disabled");
        check(File.ReadAllBytes(Path.Combine(legacyRoot, "shelf.json.schema-8-before-v" + ShelfState.CurrentSchema + ".bak")).SequenceEqual(legacyBytes), "Schema upgrade retains exact pre-upgrade recovery bytes");
        migrated.Items[0].CaptureOrigin = "ShareX"; migrated.Items[0].CaptureReceiptId = receiptId;
        var backup = Path.Combine(root, "sharex-origin.clipdrop.zip"); BackupArchive.Create(legacyRoot, migration.CaptureSnapshot(migrated), backup);
        check(BackupArchive.Verify(backup).Clips == 1, "Screenshot source metadata remains valid in a verified full backup");
    }
}
