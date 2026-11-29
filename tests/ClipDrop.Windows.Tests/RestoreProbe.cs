using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using ClipDrop.Core;
using ClipDrop.Windows.Services;
using ClipDrop.Windows.Views;

internal static class RestoreProbe
{
    public static void Run(string root, string output, Action<bool, string> check)
    {
        var source = new StateStore(Path.Combine(root, "restore-ui-source")); var backupState = source.Load();
        var conflict = ShelfItem.FromText("Archived text — Пример"); var addition = ShelfItem.FromText("New clip from backup");
        var data = new byte[8 * 1024 * 1024]; new Random(901).NextBytes(data);
        var image = new ShelfItem { Title = "Original encoded image.webp", Kind = ItemKind.Image, OwnedAsset = true,
            FilePath = new AssetStore(Path.Combine(source.Root, "assets")).WriteImage(data, ".webp") };
        backupState.Items.AddRange(new[] { conflict, addition, image });
        var path = Path.Combine(root, "restore-ui.clipdrop.zip"); BackupArchive.Create(source.Root, source.CaptureSnapshot(backupState), path);
        var store = new StateStore(Path.Combine(root, "restore-ui-current")); var state = store.Load();
        var current = ShelfItem.FromText("Locally edited text"); current.Id = conflict.Id;
        state.Items.Add(current);
        PanelSets.SetMembership(state, state.ActivePanelId, new[] { current.Id }, true);
        state.Settings.DockOpacity = 0; state.Settings.AlwaysOnTop = false;
        using var session = new ShelfSession(store, state); session.Change(); check(session.TrySave(), "Restore UI baseline is durably saved");
        var settings = state.Settings; var panel = state.Panels.Single();
        var section = new BackupSection(store.Root, session.BackupSnapshot, session);
        var host = new Window { Content = new ScrollViewer { Content = section, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, Width = 500, Height = 620, Left = 50, Top = 50, ShowInTaskbar = false };
        section.Margin = new Thickness(14); host.SetResourceReference(Window.BackgroundProperty, "Surface"); host.SetResourceReference(Window.ForegroundProperty, "Ink");
        host.Closed += (_, _) => section.Dispose();
        try
        {
            host.Show(); var before = session.BackupSnapshot();
            var lockPreview = BackupArchive.Preview(path, before);
            using (var locked = BackupArchive.PrepareRestore(store.Root, path, before, lockPreview, new BackupRestoreDraft(lockPreview).Preview()))
            {
                var file = locked.ReadResult().Items.Single(i => i.Id == image.Id).FilePath!;
                var writeBlocked = false; var deleteBlocked = false;
                try { File.WriteAllBytes(file, new byte[data.Length]); } catch (IOException) { writeBlocked = true; }
                try { File.Delete(file); } catch (IOException) { deleteBlocked = true; }
                check(writeBlocked && deleteBlocked && File.ReadAllBytes(file).SequenceEqual(data),
                    "Windows preparation leases prevent payload modification or deletion until commit or cancellation");
            }
            var inspected = section.InspectFrom(path);
            check(UiProbe.Until(() => inspected.IsCompleted, 10000) && inspected.Result is not null, "Restore UI inspects a real archive before exposing selected restoration");
            var restore = UiProbe.Find<Button>(section, b => b.Content as string == "Restore selected clips");
            section.UpdateLayout(); UiProbe.Pump();
            var firstChoice = UiProbe.Find<RadioButton>(section, r => Equals(r.Content, "Keep current"));
            check(restore.IsVisible && firstChoice.IsChecked == true,
                "Restore action is reachable and existing conflicts default to keeping the current clip");
            UiProbe.CaptureWindow(host, Path.Combine(output, "restore-selected-ready.png"));
            UiProbe.Click(restore); var responsive = false; host.Dispatcher.BeginInvoke(() => responsive = true);
            check(UiProbe.Until(() => responsive) && UiProbe.Until(() => !section.IsExporting, 10000) && section.StatusText.Contains("Restored and saved"),
                "Real Restore button keeps the dispatcher responsive during preparation and acknowledges committed metadata");
            check(state.Items.Count == 3 && ReferenceEquals(state.Items.Single(i => i.Id == conflict.Id), current) &&
                current.Content == "Locally edited text" && ReferenceEquals(state.Settings, settings) && ReferenceEquals(state.Panels.Single(), panel),
                "Live restoration preserves unchanged item objects, settings and panel references across views");
            check(new StateStore(store.Root).Load().Items.Count == 3 && !state.Items.Single(i => i.Id == addition.Id).IsPinned,
                "Restored additions are saved in Library without changing active dock membership");
            var undo = UiProbe.Find<Button>(section, b => b.Content as string == "Undo restoration");
            undo.BringIntoView(); UiProbe.Pump(); UiProbe.Click(undo);
            check(section.StatusText.Contains("undone and saved"),
                "Undo restoration acknowledges its saved result: " + section.StatusText);
            check(session.BackupSnapshot().SequenceEqual(before) &&
                File.ReadAllBytes(Path.Combine(store.Root, "shelf.json")).SequenceEqual(before),
                "Undo restoration recovers exact prior metadata in memory and on disk");
            var recheck = section.InspectFrom(path); check(UiProbe.Until(() => recheck.IsCompleted, 10000), "Restore can be inspected again after Undo");
            section.UpdateLayout(); UiProbe.Pump();
            UiProbe.Find<RadioButton>(section, r => Equals(r.Content, "Use backup")).IsChecked = true;
            var apply = section.RestoreSelected();
            check(UiProbe.Until(() => apply.IsCompleted, 10000) && apply.Result is { Replace: 1 } && state.Items.Single(i => i.Id == conflict.Id).Content == conflict.Content,
                "Explicit backup choice replaces only the selected conflicting clip");
            session.Add(new[] { ShelfItem.FromText("Newer user edit") }, false);
            check(!section.UndoRestoration() && section.StatusText.Contains("Library changed") && state.Items.Any(i => i.Content == "Newer user edit"),
                "Undo refuses to discard edits made after a successful restore");

            // A deterministic worker/dispatcher barrier changes the real session
            // after capture and before staging finishes, without timing sleeps.
            var snapshot = session.BackupSnapshot(); var preview = BackupArchive.Preview(path, snapshot); var draft = new BackupRestoreDraft(preview);
            draft.Choose(image.Id, BackupChoice.UseBackup);
            var changed = false;
            var pending = session.RestoreBackup(path, preview, draft.Preview(), _ => host.Dispatcher.Invoke(() => {
                if (changed) return; changed = true; session.Add(new[] { ShelfItem.FromText("Arrived during restore") }, false);
            }), CancellationToken.None);
            check(UiProbe.Until(() => pending.IsCompleted, 10000), "Restore live-edit race completes without deadlocking dispatcher or writer queue");
            var stale = false; try { pending.GetAwaiter().GetResult(); } catch (InvalidOperationException ex) { stale = ex.Message.Contains("Library changed"); }
            check(stale && state.Items.Any(i => i.Content == "Arrived during restore"), "Live changes during preparation prevent stale commit and preserve incoming clips");
            var finalInspect = section.InspectFrom(path); check(UiProbe.Until(() => finalInspect.IsCompleted, 10000), "Fresh comparison remains available after stale restore refusal");
            section.UpdateLayout(); UiProbe.Pump();
            UiProbe.Find<RadioButton>(section, r => Equals(r.Content, "Use backup")).IsChecked = true;
            var cancelled = section.RestoreSelected(); section.Cancel();
            check(UiProbe.Until(() => cancelled.IsCompleted, 10000) && cancelled.Result is null && section.StatusText.Contains("cancelled"),
                "Restore cancellation releases controls without committing the selected changes");
            UiProbe.CaptureWindow(host, Path.Combine(output, "restore-after-cancel.png"));
        }
        finally { host.Close(); section.Dispose(); }
    }
}
