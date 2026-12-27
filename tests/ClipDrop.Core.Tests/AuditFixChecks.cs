using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ClipDrop.Core;

internal static class AuditFixChecks
{
    public static void Run(string root, Action<bool, string> check)
    {
        // CD-01: StateStore.EncodeSnapshot rejects duplicate IDs across Items and Trash,
        // and StateStore.Recover wraps InvalidDataException from a corrupt .bak cleanly.
        var dupRoot = Path.Combine(root, "cd01-dup");
        var store = new StateStore(dupRoot);
        var state = store.Load();
        var item = ShelfItem.FromText("Initial valid clip");
        state.Items.Add(item);
        store.Save(state);
        store.Save(state); // create valid .bak
        var validDisk = File.ReadAllBytes(Path.Combine(dupRoot, "shelf.json"));

        state.Trash.Add(new TrashEntry { Item = new ShelfItem { Id = item.Id, Kind = ItemKind.Text, Content = "Collision" } });
        var dupRejected = false;
        try { store.Save(state); }
        catch (InvalidDataException) { dupRejected = true; }
        check(dupRejected && File.ReadAllBytes(Path.Combine(dupRoot, "shelf.json")).SequenceEqual(validDisk),
            "CD-01: StateStore.EncodeSnapshot blocks duplicate Item/Trash IDs before touching disk or .bak");

        // Case-insensitive GUID collision across Items and Trash
        state.Trash.Clear();
        state.Trash.Add(new TrashEntry { Item = new ShelfItem { Id = item.Id.ToUpperInvariant(), Kind = ItemKind.Text, Content = "Upper collision" } });
        var caseDupRejected = false;
        try { _ = store.CaptureSnapshot(state); }
        catch (InvalidDataException) { caseDupRejected = true; }
        check(caseDupRejected, "CD-01: StateStore.EncodeSnapshot rejects case-variant duplicate GUIDs");

        // Corrupt shelf.json AND corrupt .bak (InvalidDataException, not JsonException) -> wrapped recovery error
        var recoverRoot = Path.Combine(root, "cd01-recover");
        Directory.CreateDirectory(recoverRoot);
        var badDuplicateJson = JsonNode.Parse(Encoding.UTF8.GetString(validDisk))!;
        badDuplicateJson["Trash"] = new JsonArray(new JsonObject
        {
            ["Item"] = JsonNode.Parse(JsonSerializer.Serialize(item)),
            ["Batch"] = Guid.NewGuid().ToString("N"),
            ["DeletedUtc"] = DateTimeOffset.UtcNow
        });
        File.WriteAllText(Path.Combine(recoverRoot, "shelf.json"), badDuplicateJson.ToJsonString());
        File.WriteAllText(Path.Combine(recoverRoot, "shelf.json.bak"), badDuplicateJson.ToJsonString());
        var wrappedRecover = false;
        try { _ = new StateStore(recoverRoot).Load(); }
        catch (InvalidDataException ex) { wrappedRecover = ex.Message.Contains("files have been preserved", StringComparison.Ordinal); }
        check(wrappedRecover && File.Exists(Path.Combine(recoverRoot, "shelf.json")) && File.Exists(Path.Combine(recoverRoot, "shelf.json.bak")),
            "CD-01: StateStore.Recover catches InvalidDataException on corrupt .bak and preserves both files");

        // CD-02: StateStore.ReadContents rejects File/Folder/Image items with missing FilePath or control chars.
        foreach (var kind in new[] { "File", "Folder", "Image" })
        {
            var crafted = JsonNode.Parse(Encoding.UTF8.GetString(validDisk))!;
            crafted["Items"] = new JsonArray(new JsonObject
            {
                ["Id"] = Guid.NewGuid().ToString("N"),
                ["Kind"] = kind,
                ["Title"] = "Calc",
                ["Content"] = "calc.exe",
                ["FilePath"] = null,
                ["Group"] = "",
                ["InHistory"] = true,
                ["HistoryOnly"] = false,
                ["KeepAfterUse"] = false,
                ["LastSavedUtc"] = DateTimeOffset.UtcNow,
                ["CaptureOrigin"] = "",
                ["CaptureReceiptId"] = ""
            });
            var rejected = false;
            try { _ = StateStore.ReadSnapshot(Encoding.UTF8.GetBytes(crafted.ToJsonString())); }
            catch (InvalidDataException) { rejected = true; }
            check(rejected, $"CD-02: StateStore rejects crafted {kind} item with null FilePath and command Content");
        }
        var ctrlPath = JsonNode.Parse(Encoding.UTF8.GetString(validDisk))!;
        ctrlPath["Items"] = new JsonArray(new JsonObject
        {
            ["Id"] = Guid.NewGuid().ToString("N"),
            ["Kind"] = "File",
            ["Title"] = "Ctrl",
            ["Content"] = "",
            ["FilePath"] = "C:\\temp\\a\0b.txt",
            ["Group"] = "",
            ["InHistory"] = true,
            ["HistoryOnly"] = false,
            ["KeepAfterUse"] = false,
            ["LastSavedUtc"] = DateTimeOffset.UtcNow,
            ["CaptureOrigin"] = "",
            ["CaptureReceiptId"] = ""
        });
        var ctrlRejected = false;
        try { _ = StateStore.ReadSnapshot(Encoding.UTF8.GetBytes(ctrlPath.ToJsonString())); }
        catch (InvalidDataException) { ctrlRejected = true; }
        check(ctrlRejected, "CD-02: StateStore rejects FilePath containing NUL/control characters");

        // Astra #3: Valid Windows filename containing U+0085 survives FromPath -> two Saves -> Load,
        // while EncodeSnapshot and ReadContents consistently reject ASCII C0 control characters.
        var nelDir = Path.Combine(root, "cd02-nel");
        Directory.CreateDirectory(nelDir);
        var nelFile = Path.Combine(nelDir, "note\u0085line.txt");
        File.WriteAllText(nelFile, "valid windows utf16 name");
        var nelStore = new StateStore(Path.Combine(root, "cd02-nel-store"));
        var nelState = nelStore.Load();
        nelState.Items.Add(ShelfItem.FromPath(nelFile));
        nelStore.Save(nelState);
        nelStore.Save(nelState);
        check(new StateStore(nelStore.Root).Load().Items.Single().FilePath == Path.GetFullPath(nelFile),
            "CD-02: Valid Windows filename containing U+0085 survives two saves and reload");
        nelState.Items.Add(new ShelfItem { Kind = ItemKind.File, Title = "Bad", FilePath = null });
        var encodeNullRejected = false;
        try { nelStore.Save(nelState); }
        catch (InvalidDataException) { encodeNullRejected = true; }
        check(encodeNullRejected, "CD-02: EncodeSnapshot rejects null FilePath for File items before writing disk");

        // CD-08: AssetStore.WriteImage is content-addressed and verifies existing cache integrity.
        var assets = new AssetStore(Path.Combine(root, "cd08-assets"));
        var imgBytes = new byte[] { 137, 80, 78, 71, 13, 10, 26, 10, 1, 2, 3, 4 };
        var path1 = assets.WriteImage(imgBytes, ".png", out var created1);
        var path2 = assets.WriteImage(imgBytes, ".png", out var created2);
        var filesOnDisk = Directory.GetFiles(assets.Root, "img-*.png");
        check(created1 && !created2 && path1 == path2 && filesOnDisk.Length == 1,
            "CD-08: AssetStore.WriteImage deduplicates identical images to one content-addressed file");
        File.WriteAllBytes(path1, new byte[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11 });
        var corruptDetected = false;
        try { _ = assets.WriteImage(imgBytes, ".png"); }
        catch (InvalidDataException) { corruptDetected = true; }
        check(corruptDetected, "CD-08: AssetStore.WriteImage refuses to reuse a corrupted cached image");

        // Astra #8 & R2-4: Active AssetLease protects a shared content-addressed file, and
        // releasing BOTH concurrent cancelled leases (even when the 2nd had Created==false) deletes it.
        var leaseBytes = new byte[] { 137, 80, 78, 71, 13, 10, 26, 10, 9, 8, 7, 6 };
        var leaseA = assets.WriteImageLeased(leaseBytes, ".png");
        var leaseB = assets.WriteImageLeased(leaseBytes, ".png");
        check(leaseA.Created && !leaseB.Created && leaseA.Path == leaseB.Path,
            "CD-08: Concurrent WriteImageLeased returns Created=true for creator and Created=false for sharer");
        check(!assets.ReleaseAndCleanupIfUnreferenced(leaseA, _ => false) && File.Exists(leaseA.Path),
            "CD-08: Releasing creator lease while second lease is active preserves the shared PNG");
        check(assets.ReleaseAndCleanupIfUnreferenced(leaseB, _ => false) && !File.Exists(leaseB.Path),
            "CD-08: Releasing final concurrent cancelled lease deletes uncommitted PNG with zero leak");

        // CD-10: Shared ClipboardFormats validator enforced in StateStore.ReadSnapshot.
        var validHash = new string('A', 64);
        var blockedFormats = new[]
        {
            "Preferred DropEffect", "FileGroupDescriptorW", "FileContents", "FileDrop",
            "Ole Private Data", "NasaatR.ClipDrop.DragToken", "NasaatR.ClipDrop.Internal",
            "", "   ", "Bad\0Name", new string('x', 256)
        };
        foreach (var badFormat in blockedFormats)
        {
            var crafted = JsonNode.Parse(Encoding.UTF8.GetString(validDisk))!;
            crafted["Items"] = new JsonArray(new JsonObject
            {
                ["Id"] = Guid.NewGuid().ToString("N"),
                ["Kind"] = "Clipboard",
                ["Title"] = "Clip",
                ["Content"] = "",
                ["FilePath"] = null,
                ["Group"] = "",
                ["InHistory"] = true,
                ["HistoryOnly"] = false,
                ["KeepAfterUse"] = false,
                ["LastSavedUtc"] = DateTimeOffset.UtcNow,
                ["CaptureOrigin"] = "",
                ["CaptureReceiptId"] = "",
                ["Clipboard"] = new JsonObject
                {
                    ["Identity"] = "test",
                    ["Formats"] = new JsonArray(new JsonObject
                    {
                        ["StandardId"] = 0,
                        ["Name"] = badFormat,
                        ["Hash"] = validHash,
                        ["Length"] = 4
                    })
                }
            });
            var rejected = false;
            try { _ = StateStore.ReadSnapshot(Encoding.UTF8.GetBytes(crafted.ToJsonString())); }
            catch (InvalidDataException) { rejected = true; }
            check(rejected, $"CD-10: StateStore rejects unsafe clipboard format '{(badFormat.Length > 24 ? badFormat[..24] + "..." : badFormat.Replace("\0", "\\0").Replace("\n", "\\n"))}'");
        }
        check(ClipboardFormats.IsValidCustomName("HTML Format") &&
              ClipboardFormats.IsValidCustomName("Rich Text Format") &&
              ClipboardFormats.IsValidCustomName("ClipDrop.Test.Opaque") &&
              ClipboardFormats.IsValidCustomName("CanIncludeInClipboardHistory") &&
              ClipboardFormats.IsValidCustomName("ExcludeClipboardContentFromMonitorProcessing") &&
              ClipboardFormats.IsValidCustomName("CanUploadToCloudClipboard") &&
              ClipboardFormats.IsPrivacyMarker("CanUploadToCloudClipboard") &&
              !ClipboardFormats.IsAllowedStandardId(15) &&
              !ClipboardFormats.IsValidCustomName("Preferred DropEffect") &&
              !ClipboardFormats.IsValidCustomName("FileDrop") &&
              !ClipboardFormats.IsValidCustomName("Line\nBreak") &&
              !ClipboardFormats.IsValidCustomName("NasaatR.ClipDrop.DragToken"),
            "CD-10: ClipboardFormats allows legitimate & privacy formats, blocks OLE/internal formats and CF_HDROP (15)");

        // Astra #2 & #7: Legacy shelf with CanIncludeInClipboardHistory loads cleanly; CF_HDROP (15) is rejected.
        var legacyPrivacy = JsonNode.Parse(Encoding.UTF8.GetString(validDisk))!;
        legacyPrivacy["Items"] = new JsonArray(new JsonObject
        {
            ["Id"] = Guid.NewGuid().ToString("N"),
            ["Kind"] = "Text",
            ["Title"] = "Private",
            ["Content"] = "secret",
            ["FilePath"] = null,
            ["Group"] = "",
            ["InHistory"] = true,
            ["HistoryOnly"] = false,
            ["KeepAfterUse"] = false,
            ["LastSavedUtc"] = DateTimeOffset.UtcNow,
            ["CaptureOrigin"] = "",
            ["CaptureReceiptId"] = "",
            ["Clipboard"] = new JsonObject
            {
                ["Identity"] = "legacy-priv",
                ["Formats"] = new JsonArray(new JsonObject
                {
                    ["StandardId"] = 0,
                    ["Name"] = "CanIncludeInClipboardHistory",
                    ["Hash"] = validHash,
                    ["Length"] = 4
                })
            }
        });
        var loadedLegacyPriv = StateStore.ReadSnapshot(Encoding.UTF8.GetBytes(legacyPrivacy.ToJsonString()));
        check(loadedLegacyPriv.Items.Single().Clipboard!.Formats.Single().Name == "CanIncludeInClipboardHistory",
            "CD-10: Existing shelves/backups containing CanIncludeInClipboardHistory load cleanly");

        // Astra R2-1: Legacy shelves/ZIPs containing DragImageBits or DragContext remain readable
        var legacyDrag = JsonNode.Parse(Encoding.UTF8.GetString(validDisk))!;
        legacyDrag["Items"] = new JsonArray(new JsonObject
        {
            ["Id"] = Guid.NewGuid().ToString("N"),
            ["Kind"] = "Text",
            ["Title"] = "Legacy drag",
            ["Content"] = "hello",
            ["FilePath"] = null,
            ["Group"] = "",
            ["InHistory"] = true,
            ["HistoryOnly"] = false,
            ["KeepAfterUse"] = false,
            ["LastSavedUtc"] = DateTimeOffset.UtcNow,
            ["CaptureOrigin"] = "",
            ["CaptureReceiptId"] = "",
            ["Clipboard"] = new JsonObject
            {
                ["Identity"] = "legacy-drag",
                ["Formats"] = new JsonArray(
                    new JsonObject { ["StandardId"] = 0, ["Name"] = "DragImageBits", ["Hash"] = validHash, ["Length"] = 4 },
                    new JsonObject { ["StandardId"] = 0, ["Name"] = "DragContext", ["Hash"] = validHash, ["Length"] = 4 })
            }
        });
        var loadedLegacyDrag = StateStore.ReadSnapshot(Encoding.UTF8.GetBytes(legacyDrag.ToJsonString()));
        check(loadedLegacyDrag.Items.Single().Clipboard!.Formats.Count == 2 &&
              ClipboardFormats.IsOmittedOnReplay("DragImageBits") &&
              ClipboardFormats.IsOmittedOnReplay("DragContext"),
            "CD-10: Legacy shelves containing DragImageBits/DragContext load cleanly while marked omitted on replay");

        var craftedHdrop = JsonNode.Parse(Encoding.UTF8.GetString(validDisk))!;
        craftedHdrop["Items"] = new JsonArray(new JsonObject
        {
            ["Id"] = Guid.NewGuid().ToString("N"),
            ["Kind"] = "Text",
            ["Title"] = "Spoofed HDROP",
            ["Content"] = "hello",
            ["FilePath"] = null,
            ["Group"] = "",
            ["InHistory"] = true,
            ["HistoryOnly"] = false,
            ["KeepAfterUse"] = false,
            ["LastSavedUtc"] = DateTimeOffset.UtcNow,
            ["CaptureOrigin"] = "",
            ["CaptureReceiptId"] = "",
            ["Clipboard"] = new JsonObject
            {
                ["Identity"] = "hdrop",
                ["Formats"] = new JsonArray(new JsonObject
                {
                    ["StandardId"] = 15,
                    ["Name"] = "",
                    ["Hash"] = validHash,
                    ["Length"] = 4
                })
            }
        });
        var hdropRejected = false;
        try { _ = StateStore.ReadSnapshot(Encoding.UTF8.GetBytes(craftedHdrop.ToJsonString())); }
        catch (InvalidDataException) { hdropRejected = true; }
        check(hdropRejected, "CD-10: StateStore rejects StandardId 15 (CF_HDROP) inside opaque clipboard snapshots");

        // CD-13: ShelfSettings.LibraryLayout persistence, validation, and portable defaults isolation.
        var layoutStore = new StateStore(Path.Combine(root, "cd13-layout"));
        var layoutState = layoutStore.Load();
        layoutState.Settings.LibraryFollowsDock = false;
        layoutState.Settings.LibraryLayout = new DockLayout { DisplayId = @"\\.\DISPLAY2", Enabled = true, Visible = true, OffsetX = 120.5, OffsetY = 84.25 };
        layoutStore.Save(layoutState);
        var reloadedLayout = new StateStore(layoutStore.Root).Load().Settings.LibraryLayout;
        check(reloadedLayout is { DisplayId: @"\\.\DISPLAY2", OffsetX: 120.5, OffsetY: 84.25 },
            "CD-13: Detached Library display layout survives StateStore roundtrip");

        var portableBytes = SettingsBundle.ExportDefaults(layoutState.Settings, layoutStore.Root);
        var portableJson = Encoding.UTF8.GetString(portableBytes);
        var portablePkg = SettingsBundle.Decode(portableBytes);
        check(portablePkg.Settings.LibraryLayout is null && !portableJson.Contains("\"LibraryLayout\"", StringComparison.Ordinal),
            "CD-13: ExportDefaults omits null LibraryLayout for backward compatibility with older ClipDrop builds");
        var mergeTarget = new ShelfSettings
        {
            LibraryFollowsDock = false,
            LibraryLayout = new DockLayout { DisplayId = "LOCAL-MONITOR", OffsetX = 50, OffsetY = 60 }
        };
        SettingsBundle.ApplyDefaults(portablePkg.Settings, mergeTarget);
        check(mergeTarget.LibraryLayout is { DisplayId: "LOCAL-MONITOR", OffsetX: 50, OffsetY: 60 },
            "CD-13: ApplyDefaults preserves local LibraryLayout across portable settings sync");

        // Legacy v1 settings snapshot without LibraryLayout remains valid
        var legacyNode = JsonNode.Parse(Encoding.UTF8.GetString(portableBytes))!;
        legacyNode["Settings"]!.AsObject().Remove("LibraryLayout");
        var decodedLegacy = SettingsBundle.Decode(Encoding.UTF8.GetBytes(legacyNode.ToJsonString()));
        check(decodedLegacy.Settings.LibraryLayout is null, "CD-13: Legacy settings snapshots without LibraryLayout decode cleanly");

        // Invalid LibraryLayout rejected on load AND on Save (Astra R3-10)
        var badLayoutState = JsonNode.Parse(File.ReadAllText(Path.Combine(layoutStore.Root, "shelf.json")))!;
        badLayoutState["Settings"]!["LibraryLayout"]!["OffsetX"] = 200000;
        var badLayoutRejected = false;
        try { _ = StateStore.ReadSnapshot(Encoding.UTF8.GetBytes(badLayoutState.ToJsonString())); }
        catch (InvalidDataException) { badLayoutRejected = true; }
        check(badLayoutRejected, "CD-13: Out-of-bounds LibraryLayout offsets are rejected on load");

        var badSaveLayoutRejected = false;
        layoutState.Settings.LibraryLayout = new DockLayout { DisplayId = "BAD", OffsetX = 100001 };
        try { layoutStore.Save(layoutState); }
        catch (InvalidDataException) { badSaveLayoutRejected = true; }
        check(badSaveLayoutRejected, "R3-10: StateStore.Save rejects out-of-bounds LibraryLayout before writing disk");
        layoutState.Settings.LibraryLayout = new DockLayout { DisplayId = @"\\.\DISPLAY2", Enabled = true, Visible = true, OffsetX = 120.5, OffsetY = 84.25 };

        // R3-11: Full SettingsBundle.Export stays v1-compatible by omitting LibraryLayout while keeping Left/Top
        layoutState.Settings.Left = 220;
        layoutState.Settings.Top = 180;
        var fullExportBytes = SettingsBundle.Export(layoutState.Settings, layoutStore.Root);
        var fullExportJson = Encoding.UTF8.GetString(fullExportBytes);
        var fullExportPkg = SettingsBundle.Decode(fullExportBytes);
        check(!fullExportJson.Contains("\"LibraryLayout\"", StringComparison.Ordinal) &&
              fullExportPkg.Settings.Left == 220 && fullExportPkg.Settings.Top == 180,
            "R3-11: Full SettingsBundle.Export omits LibraryLayout for v1 compatibility while preserving Left/Top");

        // R3-10: StateStore.Save rejects StandardId 15 (CF_HDROP) before writing disk
        var badClipStore = new StateStore(Path.Combine(root, "r3-10-hdrop"));
        var badClipState = badClipStore.Load();
        badClipState.Items.Add(new ShelfItem
        {
            Kind = ItemKind.Text, Title = "Bad clip", Content = "x",
            Clipboard = new ClipboardSnapshot
            {
                Identity = "bad",
                Formats = new() { new ClipboardFormatBlob { StandardId = 15, Name = "", Hash = validHash, Length = 4 } }
            }
        });
        var badClipSaveRejected = false;
        try { badClipStore.Save(badClipState); }
        catch (InvalidDataException) { badClipSaveRejected = true; }
        check(badClipSaveRejected, "R3-10: StateStore.Save rejects StandardId 15 (CF_HDROP) before writing disk");

        // R3-4: StateStore rejects OwnedAsset=true with whitespace/null FilePath on both load and save
        var ownedWsState = JsonNode.Parse(Encoding.UTF8.GetString(validDisk))!;
        ownedWsState["Items"] = new JsonArray(new JsonObject
        {
            ["Id"] = Guid.NewGuid().ToString("N"),
            ["Kind"] = "Text",
            ["Title"] = "Bad owned",
            ["Content"] = "x",
            ["FilePath"] = "   ",
            ["OwnedAsset"] = true,
            ["Group"] = "",
            ["InHistory"] = true,
            ["HistoryOnly"] = false,
            ["KeepAfterUse"] = false,
            ["LastSavedUtc"] = DateTimeOffset.UtcNow,
            ["CaptureOrigin"] = "",
            ["CaptureReceiptId"] = ""
        });
        var ownedWsRejected = false;
        try { _ = StateStore.ReadSnapshot(Encoding.UTF8.GetBytes(ownedWsState.ToJsonString())); }
        catch (InvalidDataException) { ownedWsRejected = true; }
        check(ownedWsRejected, "R3-4: StateStore rejects OwnedAsset=true with whitespace FilePath");

        // R3-3 & R3-5: Legacy custom clipboard names with tab/U+0085 and FileName/FileNameW load cleanly but are omitted on replay
        var legacyFormats = JsonNode.Parse(Encoding.UTF8.GetString(validDisk))!;
        legacyFormats["Items"] = new JsonArray(new JsonObject
        {
            ["Id"] = Guid.NewGuid().ToString("N"),
            ["Kind"] = "Text",
            ["Title"] = "Legacy formats",
            ["Content"] = "ok",
            ["FilePath"] = null,
            ["Group"] = "",
            ["InHistory"] = true,
            ["HistoryOnly"] = false,
            ["KeepAfterUse"] = false,
            ["LastSavedUtc"] = DateTimeOffset.UtcNow,
            ["CaptureOrigin"] = "",
            ["CaptureReceiptId"] = "",
            ["Clipboard"] = new JsonObject
            {
                ["Identity"] = "legacy-ctrl",
                ["Formats"] = new JsonArray(
                    new JsonObject { ["StandardId"] = 0, ["Name"] = "App\tFormat", ["Hash"] = validHash, ["Length"] = 4 },
                    new JsonObject { ["StandardId"] = 0, ["Name"] = "App\u0085Format", ["Hash"] = validHash, ["Length"] = 4 },
                    new JsonObject { ["StandardId"] = 0, ["Name"] = "Line\nBreak", ["Hash"] = validHash, ["Length"] = 4 },
                    new JsonObject { ["StandardId"] = 0, ["Name"] = "FileName", ["Hash"] = validHash, ["Length"] = 4 },
                    new JsonObject { ["StandardId"] = 0, ["Name"] = "FileNameW", ["Hash"] = validHash, ["Length"] = 4 })
            }
        });
        var loadedLegacyCtrl = StateStore.ReadSnapshot(Encoding.UTF8.GetBytes(legacyFormats.ToJsonString()));
        var loadedBlobs = loadedLegacyCtrl.Items.Single().Clipboard!.Formats;
        check(loadedBlobs.Count == 5 && loadedBlobs.All(b => !ClipboardFormats.IsReplayableFormat(b)),
            "R3-3/R3-5: Legacy shelves with tab/LF/U+0085/FileName/FileNameW load cleanly while all five are blocked from replay");

        // R3-1 & R3-12: Direct WriteImage never pollutes uncommitted tracking, and locked orphan stays pending until unlocked
        var r3Assets = new AssetStore(Path.Combine(root, "r3-assets"));
        var committedPng = new byte[] { 137, 80, 78, 71, 13, 10, 26, 10, 0x11, 0x22, 0x33 };
        var committedPath = r3Assets.WriteImage(committedPng);
        using (var dupLease = r3Assets.WriteImageLeased(committedPng))
        {
            r3Assets.ReleaseAndCleanupIfUnreferenced(dupLease, _ => false);
        }
        check(File.Exists(committedPath),
            "R3-1: Direct WriteImage is committed and cannot be deleted by a later rejected leased capture of identical bytes");

        var lockedPng = new byte[] { 137, 80, 78, 71, 13, 10, 26, 10, 0x44, 0x55, 0x66 };
        var lockedLease = r3Assets.WriteImageLeased(lockedPng);
        var lockedPath = lockedLease.Path;
        using (var holder = new FileStream(lockedPath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var deletedWhileLocked = r3Assets.ReleaseAndCleanupIfUnreferenced(lockedLease, _ => false);
            check(!deletedWhileLocked && File.Exists(lockedPath),
                "R3-12: Locked uncommitted orphan survives failed delete while staying queued for deferred cleanup");
        }
        var deferredDeleted = r3Assets.CleanupPendingUncommitted(_ => false);
        check(deferredDeleted == 1 && !File.Exists(lockedPath),
            "R3-12: Deferred CleanupPendingUncommitted deletes previously locked orphan once unlocked");

        // R3-2 & R3-7: Real NTFS directory junction blocked by FromPath, RecentDownloads, BrowserDownloads, ShareXFolderTracker
        if (OperatingSystem.IsWindows())
        {
            var juncRoot = Path.Combine(root, "r3-junction");
            var realTarget = Path.Combine(juncRoot, "real");
            var junctionDir = Path.Combine(juncRoot, "link");
            Directory.CreateDirectory(realTarget);
            var realPng = Path.Combine(realTarget, "shot.png");
            File.WriteAllBytes(realPng, committedPng);
            var mklink = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{junctionDir}\" \"{realTarget}\"")
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
            });
            mklink?.WaitForExit(5000);
            try
            {
                if (Directory.Exists(junctionDir) && (File.GetAttributes(junctionDir) & FileAttributes.ReparsePoint) != 0)
                {
                    var juncPng = Path.Combine(junctionDir, "shot.png");
                    var fromPathBlocked = false;
                    try { _ = ShelfItem.FromPath(juncPng); } catch (InvalidDataException) { fromPathBlocked = true; }
                    check(fromPathBlocked, "R3-2: ShelfItem.FromPath rejects files inside a redirected NTFS junction");

                    var recentScan = RecentDownloads.Scan(junctionDir, now: DateTimeOffset.UtcNow.AddSeconds(10));
                    check(recentScan.Files.Length == 0 && recentScan.Notice is not null,
                        "R3-7: RecentDownloads.Scan refuses redirected NTFS junction directories");

                    var chromeCatalog = Path.Combine(juncRoot, "chrome-catalog");
                    Directory.CreateDirectory(chromeCatalog);
                    var profileId = "profile1";
                    var catalogJson = System.Text.Json.JsonSerializer.Serialize(new
                    {
                        format = "ClipDrop.ChromeDownloads",
                        version = 1,
                        profileId,
                        revision = 1,
                        updatedUtc = DateTimeOffset.UtcNow,
                        files = new[] { new { path = juncPng, completedUtc = DateTimeOffset.UtcNow } }
                    });
                    File.WriteAllText(Path.Combine(chromeCatalog, profileId + ".json"), catalogJson);
                    var browserScan = BrowserDownloads.Scan(chromeCatalog);
                    check(browserScan.Files.Length == 0,
                        "R3-7: BrowserDownloads.Scan rejects files inside a redirected NTFS junction parent");

                    var stampBlocked = false;
                    try { _ = ShareXFileStamp.Read(juncPng); } catch (InvalidDataException) { stampBlocked = true; }
                    check(stampBlocked, "R3-7: ShareXFileStamp.Read rejects files inside a redirected NTFS junction");

                    var tracker = new ShareXFolderTracker(juncRoot, junctionDir, DateTimeOffset.UtcNow.AddMinutes(-5));
                    var trackerBlocked = false;
                    try { _ = tracker.Candidates(); } catch (InvalidDataException) { trackerBlocked = true; }
                    check(trackerBlocked, "R3-7: ShareXFolderTracker.Candidates rejects redirected NTFS junction folders");
                }
            }
            finally
            {
                if (Directory.Exists(junctionDir)) Directory.Delete(junctionDir);
            }
        }
    }
}
