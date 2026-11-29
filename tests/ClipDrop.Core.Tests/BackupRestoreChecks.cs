using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using ClipDrop.Core;

internal static class BackupRestoreChecks
{
    public static void Run(string root, Action<bool, string> check)
    {
        void Reject<T>(Action action, string message) where T : Exception
        { try { action(); } catch (T) { check(true, message); return; } throw new Exception(message); }
        var source = new StateStore(Path.Combine(root, "restore-source")); var archived = source.Load();
        var assets = new AssetStore(Path.Combine(source.Root, "assets"));
        var original = new byte[] { 8, 0, 4, 200, 11 };
        var image = new ShelfItem { Title = "Encoded original.webp", Kind = ItemKind.Image, OwnedAsset = true, FilePath = assets.WriteImage(original, ".webp") };
        var raw = Encoding.UTF8.GetBytes("Rich\0Пример 👋\r\n");
        var text = ShelfItem.FromText("  archived text\r\n");
        text.Clipboard = new() { Identity = "original-formats", Formats = new() { new() { Name = "Original", Hash = assets.WriteBlob(raw), Length = raw.Length } } };
        var external = new ShelfItem { Title = "Unavailable original.psd", Kind = ItemKind.File, FilePath = Path.Combine(root, "external-missing.psd") };
        var capture = ShelfItem.FromText("ShareX receipt"); capture.CaptureOrigin = "ShareX"; capture.CaptureReceiptId = Guid.NewGuid().ToString("N");
        archived.Items.AddRange(new[] { image, text, external, capture });
        var removed = ShelfItem.FromText("Archived Trash stays archived");
        var upperHash = text.Clipboard.Formats.Single().Hash; var lowerHash = upperHash.ToLowerInvariant();
        var lowerPath = Path.Combine(assets.Root, "clipboard", lowerHash + ".bin");
        if (!File.Exists(lowerPath)) File.Copy(Path.Combine(assets.Root, "clipboard", upperHash + ".bin"), lowerPath);
        removed.Clipboard = new() { Identity = "same-opaque-payload", Formats = new() { new() { Name = "Original", Hash = lowerHash, Length = raw.Length } } };
        archived.Trash.Add(new() { Item = removed });
        archived.Settings.Theme = "Light"; archived.Settings.ShareXEnabled = true;
        foreach (var item in archived.Items) item.IsPinned = true;
        var archive = Path.Combine(root, "restore.clipdrop.zip"); BackupArchive.Create(source.Root, source.CaptureSnapshot(archived), archive);

        (StateStore Store, ShelfState State, byte[] Before, BackupPreview Preview, BackupActionPreview Plan) Target(string suffix)
        {
            var store = new StateStore(Path.Combine(root, "restore-target-" + suffix)); var state = store.Load();
            var currentText = ShelfItem.FromText("locally edited text"); currentText.Id = text.Id;
            var oldImage = new ShelfItem { Id = image.Id, Title = "Local image", Kind = ItemKind.Image, OwnedAsset = true,
                FilePath = new AssetStore(Path.Combine(store.Root, "assets")).WriteImage(new byte[] { 1, 2, 3 }) };
            var untouched = ShelfItem.FromText("Unrelated current clip");
            state.Items.AddRange(new[] { currentText, oldImage, untouched });
            foreach (var item in state.Items) item.IsPinned = true;
            PanelSets.CaptureActive(state); PanelStacks.Combine(state, state.ActivePanelId, currentText.Id, new[] { oldImage.Id });
            LibraryOperations.Remove(state, new[] { image.Id });
            state.Settings.Theme = "Graphite"; state.Settings.DockOpacity = 0; state.Settings.AlwaysOnTop = false;
            state.Settings.ShareXEnabled = false; state.Settings.ShareXWatchFolder = "current watcher reference";
            store.Save(state); var before = store.CaptureSnapshot(state);
            var preview = BackupArchive.Preview(archive, before); var draft = new BackupRestoreDraft(preview);
            draft.Choose(image.Id, BackupChoice.UseBackup); draft.Choose(text.Id, BackupChoice.UseBackup);
            return (store, state, before, preview, draft.Preview());
        }
        PreparedBackupRestore Prepare((StateStore Store, ShelfState State, byte[] Before, BackupPreview Preview, BackupActionPreview Plan) t,
            Action<BackupProgress>? progress = null, CancellationToken token = default) =>
            BackupArchive.PrepareRestore(t.Store.Root, archive, t.Before, t.Preview, t.Plan, progress, token);

        var target = Target("success"); var oldPayload = target.State.Trash.Single().Item.FilePath!;
        using var staged = Prepare(target); var candidate = staged.ReadResult();
        check(staged.Counts is { Add: 2, Replace: 1, Restore: 1 } && candidate.Items.Count == 5 && candidate.Trash.Count == 0,
            "Restore stages selected additions, explicit replacement and recovery from current Trash, excluding archived Trash");
        check(JsonSerializer.Serialize(candidate.Settings) == JsonSerializer.Serialize(target.State.Settings) &&
            JsonSerializer.Serialize(candidate.Panels) == JsonSerializer.Serialize(target.State.Panels) && candidate.ActivePanelId == target.State.ActivePanelId,
            "Restoring clips preserves exact current settings, shared appearance, ShareX configuration, panels and stacks");
        check(candidate.Items.Single(i => i.Id == external.Id).FilePath == external.FilePath && !candidate.Items.Single(i => i.Id == external.Id).IsPinned &&
            candidate.Items.Single(i => i.Id == image.Id).IsPinned,
            "New restored clips enter Library while current panel memberships recover and external references stay unchanged");
        var rebased = candidate.Items.Single(i => i.Id == image.Id);
        check(rebased.FilePath != image.FilePath && rebased.FilePath!.StartsWith(target.Store.Root) && File.ReadAllBytes(rebased.FilePath).SequenceEqual(original) &&
            File.Exists(oldPayload) && File.ReadAllBytes(image.FilePath!).SequenceEqual(original),
            "Owned restore images are rebased into fresh managed paths without changing previous assets or source originals");
        check(new AssetStore(Path.Combine(target.Store.Root, "assets")).ReadBlob(candidate.Items.Single(i => i.Id == text.Id).Clipboard!.Formats.Single()).SequenceEqual(raw),
            "Restoration preserves opaque clipboard bytes/Unicode across valid mixed-case shared hash references");
        check(File.ReadAllBytes(Path.Combine(target.Store.Root, "shelf.json")).SequenceEqual(target.Before) &&
            File.ReadAllBytes(Path.Combine(staged.RecoveryDirectory, "before.json")).SequenceEqual(target.Before) &&
            new StateStore(target.Store.Root).Load().Items.Count == 2,
            "Interruption after preparation leaves the live shelf unchanged with a durable exact recovery snapshot");
        target.Store.SaveAsync(target.State).GetAwaiter().GetResult(); target.Store.CommitRestore(staged);
        check(new StateStore(target.Store.Root).Load().Items.Count == 5 && File.ReadAllBytes(Path.Combine(target.Store.Root, "shelf.json.bak")).SequenceEqual(target.Before),
            "Atomic restore commit drains prior autosaves and survives reopening with the pre-restore rotating backup");
        var after = target.Store.CaptureSnapshot(candidate);
        using var undo = BackupArchive.PrepareUndo(staged, after); target.Store.CommitRestore(undo);
        check(File.ReadAllBytes(Path.Combine(target.Store.Root, "shelf.json")).SequenceEqual(target.Before) && File.Exists(rebased.FilePath),
            "Conflict-checked Undo restores exact previous metadata while retaining all payload files");
        candidate.Items[0].Title = "A newer edit";
        Reject<InvalidOperationException>(() => BackupArchive.PrepareUndo(staged, target.Store.CaptureSnapshot(candidate)), "Undo refuses to erase newer user edits");

        var stale = Target("stale"); using var preparation = Prepare(stale);
        stale.State.Items[0].Content = "Newer queued edit"; var saving = stale.Store.SaveAsync(stale.State);
        Reject<InvalidOperationException>(() => stale.Store.CommitRestore(preparation), "Restore checks actual disk revision after preceding queued writes");
        saving.GetAwaiter().GetResult();
        check(new StateStore(stale.Store.Root).Load().Items[0].Content == "Newer queued edit", "A rejected stale restoration preserves the newer saved library");
        check(!preparation.Matches(stale.Store.CaptureSnapshot(stale.State)), "Prepared restore detects in-memory edits before its commit boundary");

        var cancelled = Target("cancel"); using var stop = new CancellationTokenSource();
        Reject<OperationCanceledException>(() => Prepare(cancelled, _ => stop.Cancel(), stop.Token), "Cancellation during asset staging aborts before any live metadata commit");
        check(File.ReadAllBytes(Path.Combine(cancelled.Store.Root, "shelf.json")).SequenceEqual(cancelled.Before), "Cancelled restore retains the original library byte for byte");
        Reject<OperationCanceledException>(() => Prepare(cancelled, token: new CancellationToken(true)), "Already-cancelled restore does not begin archive preparation");

        var damaged = Target("damaged"); var blobs = new AssetStore(Path.Combine(damaged.Store.Root, "assets")); var hash = text.Clipboard!.Formats[0].Hash;
        Directory.CreateDirectory(Path.Combine(blobs.Root, "clipboard")); var broken = Path.Combine(blobs.Root, "clipboard", hash + ".bin"); File.WriteAllText(broken, "damaged existing blob");
        Reject<InvalidDataException>(() => Prepare(damaged), "A damaged existing content-addressed clipboard payload stops restoration without overwrite");
        check(File.ReadAllText(broken) == "damaged existing blob" && File.ReadAllBytes(Path.Combine(damaged.Store.Root, "shelf.json")).SequenceEqual(damaged.Before),
            "Payload validation failures preserve both live metadata and damaged evidence");

        var receipt = Target("receipt"); var duplicate = ShelfItem.FromText("Current independent receipt"); duplicate.CaptureOrigin = "ShareX"; duplicate.CaptureReceiptId = capture.CaptureReceiptId;
        receipt.State.Items.Add(duplicate); receipt.Store.Save(receipt.State); var bytes = receipt.Store.CaptureSnapshot(receipt.State);
        var preview = BackupArchive.Preview(archive, bytes); var draft = new BackupRestoreDraft(preview);
        Reject<InvalidDataException>(() => BackupArchive.PrepareRestore(receipt.Store.Root, archive, bytes, preview, draft.Preview()), "Conflicting ShareX receipt identities cannot be imported twice");
        check(new StateStore(receipt.Store.Root).Load().Items.Count == 3, "Receipt collision leaves current ShareX and library records intact");

        var tamper = Target("tamper"); using var ready = Prepare(tamper); File.WriteAllText(Path.Combine(ready.RecoveryDirectory, "before.json"), "tampered");
        Reject<InvalidDataException>(() => tamper.Store.CommitRestore(ready), "Changed recovery metadata blocks restore before live replacement");
        var failure = Target("failure"); using var readyFailure = Prepare(failure);
        File.Delete(Path.Combine(failure.Store.Root, "shelf.json.bak")); Directory.CreateDirectory(Path.Combine(failure.Store.Root, "shelf.json.bak"));
        Reject<IOException>(() => failure.Store.CommitRestore(readyFailure), "A failed atomic replacement reports its original IO error");
        check(File.ReadAllBytes(Path.Combine(failure.Store.Root, "shelf.json")).SequenceEqual(failure.Before) &&
            File.ReadAllBytes(Path.Combine(readyFailure.RecoveryDirectory, "before.json")).SequenceEqual(failure.Before),
            "Commit failure and restart retain the complete pre-restore shelf and durable recovery record");

        if (!OperatingSystem.IsWindows())
        {
        var linked = Target("linked"); var outside = Path.Combine(root, "restore-outside"); Directory.CreateDirectory(outside);
        Directory.CreateSymbolicLink(Path.Combine(linked.Store.Root, "assets", "restored"), outside);
        Reject<InvalidDataException>(() => Prepare(linked), "Redirected restore asset directories are rejected before extraction");
        check(!Directory.EnumerateFileSystemEntries(outside).Any(), "Restore cannot write through a symbolic link outside managed storage");
        }
        Reject<InvalidOperationException>(() => source.CommitRestore(staged), "Prepared restore cannot commit to another data root");
        var closed = Target("closed"); var closedPreparation = Prepare(closed); closedPreparation.Dispose();
        Reject<InvalidOperationException>(() => closed.Store.CommitRestore(closedPreparation), "Disposed restore preparations cannot commit after releasing their payload handles");
        var skipped = new BackupRestoreDraft(target.Preview);
        foreach (var item in target.Preview.Clips.Where(i => i.Status == BackupClipStatus.New)) skipped.Choose(item.Id, BackupChoice.KeepCurrent);
        Reject<InvalidOperationException>(() => BackupArchive.PrepareRestore(target.Store.Root, archive, target.Before, target.Preview, skipped.Preview()),
            "An empty restore selection is rejected without a misleading successful transaction");
        var full = Target("full"); full.State.Items.AddRange(Enumerable.Range(0, 4998).Select(n => ShelfItem.FromText("Existing " + n)));
        var fullBytes = full.Store.CaptureSnapshot(full.State); var fullPreview = BackupArchive.Preview(archive, fullBytes);
        Reject<InvalidOperationException>(() => BackupArchive.PrepareRestore(full.Store.Root, archive, fullBytes, fullPreview, new BackupRestoreDraft(fullPreview).Preview()),
            "Restoration respects the 5000-clip Library limit before writing staged payloads");
    }
}
