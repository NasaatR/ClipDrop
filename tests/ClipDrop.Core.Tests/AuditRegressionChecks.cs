using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using ClipDrop.Core;

internal static class AuditRegressionChecks
{
    public static async Task Run(string root, Action<bool, string> check)
    {
        // 1. Corrupt SchemaVersion type and missing Trash Item recover cleanly from .bak
        var recoverRoot = Path.Combine(root, "audit-recover");
        var store = new StateStore(recoverRoot);
        var baseline = store.Load();
        var kept = ShelfItem.FromText("Safe backup clip");
        baseline.Items.Add(kept);
        store.Save(baseline);
        store.Save(baseline); // ensures shelf.json.bak exists
        File.WriteAllText(Path.Combine(recoverRoot, "shelf.json"), "{\"SchemaVersion\":\"15\"}");
        var rec1 = new StateStore(recoverRoot);
        check(rec1.Load().Items.Single().Id == kept.Id && rec1.RecoveryNotice is not null,
            "Non-numeric SchemaVersion recovers cleanly from shelf.json.bak instead of crashing");

        var valid = JsonNode.Parse(File.ReadAllText(Path.Combine(recoverRoot, "shelf.json.bak")))!;
        valid["Trash"] = new JsonArray(new JsonObject()); // Trash entry missing "Item"
        File.WriteAllText(Path.Combine(recoverRoot, "shelf.json"), valid.ToJsonString());
        var rec2 = new StateStore(recoverRoot);
        check(rec2.Load().Items.Single().Id == kept.Id && rec2.RecoveryNotice is not null,
            "Corrupt Trash entry missing Item recovers cleanly from shelf.json.bak");

        // 2. Null color strings rejected rather than crashing HasColorOverrides
        var nullColor = JsonNode.Parse(File.ReadAllText(Path.Combine(recoverRoot, "shelf.json.bak")))!;
        nullColor["Settings"]!["DockColor"] = null;
        var nullRejected = false;
        try { _ = StateStore.ReadSnapshot(Encoding.UTF8.GetBytes(nullColor.ToJsonString())); }
        catch (InvalidDataException) { nullRejected = true; }
        check(nullRejected, "Null color overrides in metadata are rejected before HasColorOverrides can throw");

        // 3. Future SettingsBundle / AppearanceBundle versions with extra fields throw NotSupportedException
        var futureSettings = "{\"Format\":\"ClipDrop.Settings\",\"Version\":2,\"Settings\":{\"FutureField\":1},\"Icons\":{}}";
        var futureSettingsRejected = false;
        try { _ = SettingsBundle.Decode(Encoding.UTF8.GetBytes(futureSettings)); }
        catch (NotSupportedException) { futureSettingsRejected = true; }
        check(futureSettingsRejected, "Future SettingsBundle v2 with new fields reports NotSupportedException");

        var futureAppearance = "{\"Format\":\"ClipDrop.Appearance\",\"Version\":2,\"Style\":{\"Future\":1},\"Layout\":{},\"Icons\":{}}";
        var futureAppearanceRejected = false;
        try { _ = AppearanceBundle.Decode(Encoding.UTF8.GetBytes(futureAppearance)); }
        catch (NotSupportedException) { futureAppearanceRejected = true; }
        check(futureAppearanceRejected, "Future AppearanceBundle v2 with new fields reports NotSupportedException");

        // 4. Non-finite settings fail with InvalidDataException (not ArgumentException from serializer)
        var nanSettings = new ShelfSettings { DockOpacity = double.NaN };
        var nanRejected = false;
        try { _ = SettingsBundle.Export(nanSettings, recoverRoot); }
        catch (InvalidDataException) { nanRejected = true; }
        check(nanRejected, "Non-finite settings throw InvalidDataException before serialization");

        // 5. AppearanceLayout defaults match canonical ShelfSettings / SurfaceSizing defaults
        var defaultLayout = new AppearanceLayout();
        check(defaultLayout.DownloadsRows == SurfaceSizing.DefaultRows &&
            defaultLayout.DownloadsRowHeight == SurfaceSizing.DefaultRowHeight &&
            defaultLayout.DownloadsRowSpacing == SurfaceSizing.DefaultRowSpacing &&
            defaultLayout.Matches(AppearanceLayout.Capture(new ShelfSettings())),
            "AppearanceLayout defaults align with canonical SurfaceSizing and ShelfSettings defaults");

        // 6. Active panel synchronization in ClipHistory.AddToPanel, PanelStacks.Combine, LibraryOperations.Restore, RestoreDock
        var syncState = new ShelfState();
        var a = ShelfItem.FromText("a"); a.IsPinned = true; a.PinOrder = 1;
        var b = ShelfItem.FromText("b"); b.IsPinned = true; b.PinOrder = 2;
        var hist = ShelfItem.FromText("hist"); hist.InHistory = true; hist.HistoryOnly = true;
        syncState.Items.AddRange(new[] { a, b, hist });
        // Do NOT call CaptureActive yet: b is freshly pinned in memory
        ClipHistory.AddToPanel(syncState, new[] { hist.Id });
        check(a.IsPinned && b.IsPinned && hist.IsPinned && !hist.HistoryOnly,
            "ClipHistory.AddToPanel captures active pins before applying membership");

        var fresh = ShelfItem.FromText("fresh"); fresh.IsPinned = true; fresh.PinOrder = 10;
        var incoming = ShelfItem.FromText("incoming"); incoming.HistoryOnly = true;
        syncState.Items.AddRange(new[] { fresh, incoming });
        // Do NOT call CaptureActive yet: fresh is newly pinned
        check(PanelStacks.Combine(syncState, syncState.ActivePanelId, fresh.Id, new[] { incoming.Id }) && !incoming.HistoryOnly,
            "PanelStacks.Combine captures active pins first and clears HistoryOnly on stacked items");

        // Trashed stack member with KeepAfterUse=true must not flip an unkept live target to KeepAfterUse=true
        var stackState = new ShelfState();
        var liveMember = ShelfItem.FromText("live"); liveMember.IsPinned = true; liveMember.PinOrder = 1; liveMember.KeepAfterUse = true;
        var deadMember = ShelfItem.FromText("dead"); deadMember.IsPinned = true; deadMember.PinOrder = 2; deadMember.KeepAfterUse = true;
        var extra = ShelfItem.FromText("extra"); extra.IsPinned = true; extra.PinOrder = 3; extra.KeepAfterUse = false;
        stackState.Items.AddRange(new[] { liveMember, deadMember, extra });
        PanelStacks.Combine(stackState, stackState.ActivePanelId, liveMember.Id, new[] { deadMember.Id });
        LibraryOperations.Remove(stackState, new[] { deadMember.Id });
        liveMember.KeepAfterUse = false;
        PanelStacks.Combine(stackState, stackState.ActivePanelId, liveMember.Id, new[] { extra.Id });
        check(!liveMember.KeepAfterUse && !extra.KeepAfterUse,
            "PanelStacks.Combine inherits KeepAfterUse from live target members rather than invisible trashed members");

        // RestoreDock deep-clones stacks so later mutations do not alias undo snapshot
        var undo = PanelSets.ClearDock(stackState, stackState.ActivePanelId)!;
        check(PanelSets.RestoreDock(stackState, undo), "RestoreDock recovers cleared stacks");
        var restoredStack = PanelSets.Active(stackState).Stacks.Single();
        restoredStack.ClipIds.Clear();
        check(undo.PreviousStacks.Single().ClipIds.Count >= 2,
            "RestoreDock deep-clones ClipStack instances instead of aliasing undo snapshots");

        // LibraryOperations.Restore aligns IsPinned with current active panel after panel switch
        var switchState = new ShelfState();
        var item1 = ShelfItem.FromText("panel1-item"); item1.IsPinned = true; item1.PinOrder = 1;
        switchState.Items.Add(item1);
        LibraryOperations.Remove(switchState, new[] { item1.Id });
        var panel2 = PanelSets.Create(switchState, "Second");
        LibraryOperations.UndoRemove(switchState);
        check(!item1.IsPinned && !panel2.ClipIds.Contains(item1.Id),
            "LibraryOperations.UndoRemove aligns restored item pin state with the active panel");

        // 7. BackupArchive.Compare ignores panel-projection IsPinned/PinOrder changes
        var cmpStore = new StateStore(Path.Combine(root, "audit-compare"));
        var cmpState = cmpStore.Load();
        var clip = ShelfItem.FromText("same clip"); clip.IsPinned = true; clip.PinOrder = 1;
        cmpState.Items.Add(clip);
        var snap1 = cmpStore.CaptureSnapshot(cmpState);
        var zip = Path.Combine(root, "audit-compare.clipdrop.zip");
        BackupArchive.Create(cmpStore.Root, snap1, zip);
        PanelSets.Create(cmpState, "EmptyPanel");
        var preview = BackupArchive.Preview(zip, cmpStore.CaptureSnapshot(cmpState));
        check(preview.IdenticalClips == 1 && preview.ChangedClips == 0,
            "BackupArchive.Preview treats panel-projection IsPinned/PinOrder changes as identical clips");

        // 8. BrowserDownloads.Scan ignores UNC and forward-slash device paths
        var bdFolder = Path.Combine(root, "audit-browser-downloads");
        var bdNow = DateTimeOffset.UtcNow.AddSeconds(-2);
        var bdMsg = new BrowserDownloadMessage
        {
            Version = 1, Type = "downloads", ProfileId = Guid.NewGuid().ToString("D"), Revision = 1, CapturedUtc = bdNow,
            Files = new[] {
                new BrowserDownload(@"\\nonexistent-host\share\file.png", bdNow),
                new BrowserDownload("//nonexistent-host/share/file.png", bdNow),
                new BrowserDownload("//./pipe/clipdrop-test", bdNow)
            }
        };
        BrowserDownloads.Save(bdFolder, JsonSerializer.SerializeToUtf8Bytes(bdMsg, BrowserDownloads.Json));
        check(BrowserDownloads.Scan(bdFolder).Files.Length == 0,
            "BrowserDownloads.Scan filters out UNC and forward-slash device paths");

        // 9. ShareXInbox handles trailing directory separator
        var sxRoot = Path.Combine(root, "audit-sharex") + Path.DirectorySeparatorChar;
        var inbox = new ShareXInbox(sxRoot);
        var sxReceipt = inbox.Enqueue(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, ".png", "shot.png", "src-1", () => true);
        check(inbox.Read(sxReceipt.Id).Receipt.Id == sxReceipt.Id,
            "ShareXInbox handles trailing directory separators without breaking path verification");
        inbox.Acknowledge(sxReceipt.Id);

        // 10. ShareXFolderTracker rejects case-duplicate journal keys with InvalidDataException
        var sxJournalRoot = Path.Combine(root, "audit-sharex-journal");
        var sxWatch = Path.Combine(root, "audit-sharex-watch");
        Directory.CreateDirectory(sxJournalRoot); Directory.CreateDirectory(sxWatch);
        var since = DateTimeOffset.UtcNow.AddMinutes(-1);
        File.WriteAllText(Path.Combine(sxJournalRoot, "sharex-folder-journal.json"),
            JsonSerializer.Serialize(new { Version = 1, Folder = sxWatch, SinceUtc = since, Accepted = new System.Collections.Generic.Dictionary<string, string> { ["C:\\a.png"] = "1:1", ["C:\\A.png"] = "1:1" } }));
        var dupRejected = false;
        try { _ = new ShareXFolderTracker(sxJournalRoot, sxWatch, since); }
        catch (InvalidDataException) { dupRejected = true; }
        check(dupRejected, "ShareXFolderTracker rejects case-duplicate journal keys with InvalidDataException");

        // 11. ImageSourceHints SSRF IPv6 tunneling blocks + data-src + comma-in-URL srcset
        check(new[] { "2002:7f00:0001::", "2001:0:4136:e378::1", "2001:2::1", "2001:20::1", "192.88.99.1" }
            .All(ip => !ImageSourceHints.PublicAddress(IPAddress.Parse(ip))),
            "ImageSourceHints blocks 6to4, Teredo, Benchmarking, ORCHID and 6to4-relay addresses");
        var dataSrcHtml = "<img data-src='https://cdn.example.com/placeholder.png' src='https://cdn.example.com/real.png'>";
        check(ImageSourceHints.Find(dataSrcHtml, null)?.AbsoluteUri == "https://cdn.example.com/real.png",
            "ImageSourceHints does not confuse data-src with src");
        var commaSrcset = "<img srcset='https://cdn.example.com/cdn-cgi/image/w=400,q=80/photo.webp 400w, https://cdn.example.com/cdn-cgi/image/w=1600,q=80/photo.webp 1600w'>";
        check(ImageSourceHints.Find(commaSrcset, null)?.AbsoluteUri == "https://cdn.example.com/cdn-cgi/image/w=1600,q=80/photo.webp",
            "ImageSourceHints parses srcset URLs containing commas cleanly");

        // 12. AssetStore.ExportText rejects INI-injected link and refreshes changed text content
        var assets = new AssetStore(Path.Combine(root, "audit-assets"));
        var badLink = new ShelfItem { Kind = ItemKind.Link, Content = "https://example.com\r\nIconFile=\\\\evil\\share\\a.ico" };
        var badLinkRejected = false;
        try { _ = assets.ExportText(badLink); }
        catch (InvalidDataException) { badLinkRejected = true; }
        check(badLinkRejected, "AssetStore.ExportText blocks multiline INI injection in Link items");
        var mutable = ShelfItem.FromText("Version 1");
        var p1 = assets.ExportText(mutable);
        mutable.Content = "Version 2";
        var p2 = assets.ExportText(mutable);
        check(p1 == p2 && File.ReadAllText(p2) == "Version 2",
            "AssetStore.ExportText refreshes exported bytes when clip content changes");

        // 13. FigmaDelivery preserves destination-change error when cancel fails & skips polling after ConnectionError
        var calls = 0;
        var cancelFails = await FigmaDelivery.Send(new[] { new FigmaDelivery.LocalImage("a.png", "A") },
            _ => new FigmaDelivery.Image(new byte[] { 1 }, "image/png", 10, 10, "original"),
            (type, data, _) =>
            {
                calls++;
                return type switch
                {
                    "status" => Task.FromResult(JsonSerializer.SerializeToElement(new { version = "1.3.1", targetId = "t1", receivers = new[] { new { targetId = "t1", connected = true } } })),
                    "reserve" => Task.FromResult(JsonSerializer.SerializeToElement(new { id = JsonSerializer.SerializeToElement(data).GetProperty("id").GetString(), targetId = "t2", status = "capturing" })),
                    "cancel" => throw new FigmaDelivery.Rejected(),
                    _ => throw new InvalidOperationException()
                };
            },
            _ => { }, TimeSpan.Zero, CancellationToken.None);
        check(cancelFails.Failed == 0 && cancelFails.NotSent == 1 && cancelFails.Problem?.Contains("destination changed", StringComparison.OrdinalIgnoreCase) == true,
            "FigmaDelivery preserves destination-change message and NotSent count when cancel is rejected");

        var pollCalls = 0; var itemIndex = 0;
        var broken = await FigmaDelivery.Send(new[] { new FigmaDelivery.LocalImage("a.png", "A"), new FigmaDelivery.LocalImage("b.png", "B") },
            _ => new FigmaDelivery.Image(new byte[] { 1 }, "image/png", 10, 10, "original"),
            (type, data, _) =>
            {
                if (type == "status") { pollCalls++; return Task.FromResult(JsonSerializer.SerializeToElement(new { version = "1.3.1", targetId = "t1", receivers = new[] { new { targetId = "t1", connected = true } } })); }
                var id = JsonSerializer.SerializeToElement(data).GetProperty("id").GetString();
                if (type == "reserve") { itemIndex++; if (itemIndex == 2) throw new IOException("pipe broken"); return Task.FromResult(JsonSerializer.SerializeToElement(new { id, targetId = "t1", status = "capturing" })); }
                return Task.FromResult(JsonSerializer.SerializeToElement(new { id, targetId = "t1", status = "ready" }));
            },
            _ => { }, TimeSpan.FromMilliseconds(900), CancellationToken.None);
        check(pollCalls == 1 && broken.Queued == 1 && broken.NotSent == 1,
            "FigmaDelivery skips confirmation polling over a broken transport connection");

        // 14. RecentDownloads.Scan does not hide future-dated files indefinitely
        var dlFolder = Path.Combine(root, "audit-future-downloads"); Directory.CreateDirectory(dlFolder);
        var futureFile = Path.Combine(dlFolder, "future.png"); File.WriteAllBytes(futureFile, new byte[] { 1, 2, 3 });
        var now = DateTimeOffset.UtcNow;
        File.SetCreationTimeUtc(futureFile, now.AddHours(2).UtcDateTime);
        File.SetLastWriteTimeUtc(futureFile, now.AddHours(2).UtcDateTime);
        var dlSnap = RecentDownloads.Scan(dlFolder, CancellationToken.None, now);
        check(dlSnap.Files.Length == 1 && !dlSnap.Settling && dlSnap.Files[0].AddedUtc <= now,
            "RecentDownloads.Scan surfaces future-dated files without sticking Settling to true");

        // 15. Numeric/color/version edge cases
        check(double.IsFinite(SliderScale.Position(double.NaN, 0, 100)) &&
            double.IsFinite(SliderScale.Value(double.NaN, 0, 100)) &&
            double.IsFinite(new HoverTransition(0, 0, 1).Sample(double.NaN).Position) &&
            !ColorValues.TryParse("#  1234", out _) &&
            ReleaseVersion.Label("0.5") == "0.5.0" &&
            !string.IsNullOrEmpty(ShelfItem.FromPath(Path.GetPathRoot(root)!).Title),
            "SliderScale, HoverTransition, ColorValues, ReleaseVersion and drive-root FromPath handle edge cases safely");
    }
}
