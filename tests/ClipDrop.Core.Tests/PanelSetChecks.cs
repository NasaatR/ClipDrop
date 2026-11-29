using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using ClipDrop.Core;

internal static class PanelSetChecks
{
    public static void Run(string root, Action<bool, string> check)
    {
        CheckClearDock(root, check);
        var state = new ShelfState();
        var a = ShelfItem.FromText("alpha"); var b = ShelfItem.FromText("beta"); var c = ShelfItem.FromText("gamma");
        a.IsPinned = b.IsPinned = true; a.PinOrder = 1; b.PinOrder = 2; state.Items.AddRange(new[] { a, b, c });
        var main = PanelSets.Active(state); PanelSets.CaptureActive(state);
        var other = PanelSets.Create(state, "Project B", new[] { b.Id, c.Id, b.Id });
        check(state.Items.Count == 3 && other.ClipIds.SequenceEqual(new[] { b.Id, c.Id }) && !a.IsPinned && b.IsPinned && c.IsPinned,
            "Creating a set shares original clips with independent ordered membership and no duplicate IDs");
        PanelSets.Activate(state, main.Id);
        check(a.IsPinned && b.IsPinned && !c.IsPinned && a.PinOrder < b.PinOrder, "Switching sets restores each set's order without deleting Library clips");
        var combined = PanelSets.Merge(state, new[] { main.Id, other.Id }, "Combined");
        check(combined.ClipIds.SequenceEqual(new[] { a.Id, b.Id, c.Id }) && main.ClosedUtc is null && other.ClosedUtc is null && state.Items.Count == 3,
            "Combining sets preserves first-seen order, original payloads and both source sets");
        LibraryOperations.Remove(state, new[] { b.Id }); PanelSets.CaptureActive(state);
        check(combined.ClipIds.SequenceEqual(new[] { a.Id, b.Id, c.Id }) && state.Trash.Single().Item == b,
            "Deleting a clip retains its set membership for later Trash recovery");
        PanelSets.Activate(state, other.Id); LibraryOperations.UndoRemove(state); PanelSets.ApplyActive(state);
        check(!a.IsPinned && b.IsPinned && c.IsPinned && b.PinOrder < c.PinOrder, "Trash restore obeys the active set membership and original relative order");
        c.IsPinned = false; PanelSets.CaptureActive(state); PanelSets.Activate(state, combined.Id); PanelSets.Activate(state, other.Id);
        check(other.ClipIds.SequenceEqual(new[] { b.Id }) && c.IsPinned == false && combined.ClipIds.Contains(c.Id), "Unpinning affects only the active set");
        PanelSets.Close(state, new[] { other.Id });
        check(other.ClosedUtc is not null && PanelSets.Active(state).Id != other.Id && state.Items.Count == 3, "Closing the active set chooses a reachable open set without moving clips to Trash");
        PanelSets.Restore(state, other.Id);
        check(other.ClosedUtc is null && PanelSets.Active(state) == other && b.IsPinned && !a.IsPinned, "Restoring a closed set reopens its exact membership");
        var folder = Path.Combine(root, "panels"); var store = new StateStore(folder); store.Load();
        PanelSets.Close(state, new[] { main.Id }); store.Save(state);
        var reopened = new StateStore(folder).Load();
        check(reopened.Panels.Count == 3 && reopened.Panels.Single(p => p.Id == main.Id).ClosedUtc is not null && PanelSets.Active(reopened).Id == other.Id,
            "Panel names, active identity and recently closed sets survive restart");
        PanelSets.Close(reopened, reopened.Panels.Where(p => p.ClosedUtc is null).Select(p => p.Id).ToArray());
        check(reopened.Panels.Count == 4 && PanelSets.Active(reopened).ClosedUtc is null && PanelSets.Active(reopened).ClipIds.Count == 0 && reopened.Items.Count == 3,
            "Closing every open set leaves a new empty panel and keeps all original clips");
        var before = reopened.Panels.Count;
        var rejected = false; try { PanelSets.Merge(reopened, new[] { other.Id, "missing" }, "Bad"); } catch (InvalidOperationException) { rejected = true; }
        check(rejected && reopened.Panels.Count == before, "An invalid merge is rejected before changing source sets");
        var legacyRoot = Path.Combine(root, "panels-schema4"); Directory.CreateDirectory(legacyRoot);
        var legacy = new ShelfState { SchemaVersion = 4 }; a.IsPinned = b.IsPinned = true; c.IsPinned = false; a.PinOrder = 9; b.PinOrder = 2;
        legacy.Items.AddRange(new[] { a, b, c }); legacy.Settings.DockOpacity = 0;
        var node = JsonNode.Parse(JsonSerializer.Serialize(legacy))!; node.AsObject().Remove("Panels"); node.AsObject().Remove("ActivePanelId");
        var bytes = System.Text.Encoding.UTF8.GetBytes(node.ToJsonString()); File.WriteAllBytes(Path.Combine(legacyRoot, "shelf.json"), bytes);
        var oldStore = new StateStore(legacyRoot); var migrated = oldStore.Load(); oldStore.Save(migrated); oldStore.Save(migrated);
        check(PanelSets.Active(migrated).Name == "Main" && PanelSets.Active(migrated).ClipIds.SequenceEqual(new[] { b.Id, a.Id }) && migrated.Settings.DockOpacity == 0,
            "Schema-4 pins migrate to Main in their existing visual order and retain appearance");
        check(File.ReadAllBytes(Path.Combine(legacyRoot, "shelf.json.schema-4-before-v" + ShelfState.CurrentSchema + ".bak")).SequenceEqual(bytes), "Schema migration retains immutable original schema-4 bytes after repeated saves");
        var asyncRoot = Path.Combine(root, "async-save"); var asyncStore = new StateStore(asyncRoot); var asyncState = asyncStore.Load();
        asyncState.Items.Add(ShelfItem.FromText("before"));
        var pending = asyncStore.SaveAsync(asyncState); asyncState.Items[0].Content = "after"; pending.GetAwaiter().GetResult();
        check(new StateStore(asyncRoot).Load().Items[0].Content == "before", "Background save writes an immutable snapshot rather than observing later UI edits");
        asyncStore.SaveAsync(asyncState).GetAwaiter().GetResult();
        check(new StateStore(asyncRoot).Load().Items[0].Content == "after", "A later background save persists the newer content");
        var writes = new System.Collections.Generic.List<System.Threading.Tasks.Task>();
        for (var i = 0; i < 12; i++) { asyncState.Items[0].Content = "Queued " + i; writes.Add(asyncStore.SaveAsync(asyncState)); }
        System.Threading.Tasks.Task.WhenAll(writes).GetAwaiter().GetResult();
        check(new StateStore(asyncRoot).Load().Items[0].Content == "Queued 11", "Rapid background snapshots commit in request order rather than worker completion order");
        var failedRoot = Path.Combine(root, "failed-async"); var failedStore = new StateStore(failedRoot); var failedState = failedStore.Load();
        Directory.CreateDirectory(Path.Combine(failedRoot, "shelf.json"));
        var failed = false; try { failedStore.SaveAsync(failedState).GetAwaiter().GetResult(); } catch (IOException) { failed = true; }
        Directory.Delete(Path.Combine(failedRoot, "shelf.json")); failedState.Items.Add(ShelfItem.FromText("Recovered write"));
        failedStore.SaveAsync(failedState).GetAwaiter().GetResult();
        check(failed && new StateStore(failedRoot).Load().Items.Single().Content == "Recovered write" && Directory.GetFiles(failedRoot, "*.tmp").Length == 0,
            "A failed background write cleans its temporary file and does not poison later saves");
        foreach (var malformed in new[] { "missing-panels", "duplicate-members", "closed-active" })
        {
            var data = JsonNode.Parse(JsonSerializer.Serialize(state))!;
            if (malformed == "missing-panels") data.AsObject().Remove("Panels");
            else if (malformed == "duplicate-members") { var members = data["Panels"]![0]!["ClipIds"]!.AsArray(); members.Add(members[0]!.GetValue<string>()); }
            else foreach (var panel in data["Panels"]!.AsArray()) panel!["ClosedUtc"] = DateTimeOffset.UtcNow.ToString("O");
            var badRoot = Path.Combine(root, malformed); Directory.CreateDirectory(badRoot); var json = data.ToJsonString();
            File.WriteAllText(Path.Combine(badRoot, "shelf.json"), json); var refused = false;
            try { new StateStore(badRoot).Load(); } catch (InvalidDataException) { refused = true; }
            check(refused && File.ReadAllText(Path.Combine(badRoot, "shelf.json")) == json, "Malformed panel data is preserved without reset: " + malformed);
        }
    }
    private static void CheckClearDock(string root, Action<bool, string> check)
    {
        var store = new StateStore(Path.Combine(root, "clear-dock"));
        var state = store.Load();
        var first = ShelfItem.FromText("first");
        var second = ShelfItem.FromText("second");
        var archived = ShelfItem.FromText("archived");
        first.KeepAfterUse = true;
        state.Items.AddRange(new[] { first, second, archived });
        var main = PanelSets.Active(state);
        var side = PanelSets.Create(state, "Side", new[] { first.Id, second.Id, archived.Id });
        PanelStacks.Combine(state, side.Id, first.Id, new[] { second.Id });
        var stackId = side.Stacks.Single().Id;
        PanelSets.SetMembership(state, main.Id, new[] { first.Id }, true);
        LibraryOperations.Remove(state, new[] { archived.Id });
        PanelSets.Activate(state, main.Id);

        var undo = PanelSets.ClearDock(state, side.Id);
        check(undo is not null && PanelSets.Items(state, side.Id).Length == 0 && PanelSets.Items(state).Single() == first &&
              state.Items.Count == 2 && state.Trash.Single().Item == archived && first.KeepAfterUse,
              "Clearing a secondary dock removes all live references, including protected clips, without touching Library, Trash or the active dock");
        check(PanelSets.ClearDock(state, side.Id) is null, "Clearing an already empty dock is a no-op");
        store.Save(state);
        check(PanelSets.Items(new StateStore(store.Root).Load(), side.Id).Length == 0, "An emptied dock stays empty after reopening the store");

        check(PanelSets.RestoreDock(state, undo!) &&
              side.ClipIds.SequenceEqual(new[] { first.Id, second.Id, archived.Id }) && side.Stacks.Single().Id == stackId,
              "Undo restores the original ordering, stack identity and existing Trash references");
        PanelSets.Activate(state, side.Id);
        var activeUndo = PanelSets.ClearDock(state, side.Id)!;
        check(PanelSets.Items(state).Length == 0, "Clearing the active dock updates the pin projection");
        PanelSets.SetMembership(state, side.Id, new[] { second.Id }, true);
        check(!PanelSets.RestoreDock(state, activeUndo) && PanelSets.Items(state).Single() == second,
              "Undo leaves newer dock additions intact");
    }

}
