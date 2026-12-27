using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using ClipDrop.Core;

internal static class RecoveryIntegrityChecks
{
    public static void Run(string root, Action<bool, string> check)
    {
        var prefix = new string('я', 89);
        foreach (var element in new[] { "👩‍🎨", "и\u0306" })
        {
            var text = prefix + element + "\r\nend";
            var item = ShelfItem.FromText(text);
            check(item.Title == prefix + "…" && item.Content == text,
                "CD2 a truncated label preserves the full clipboard and never splits " + element);
        }
        var store = new StateStore(Path.Combine(root, "cd2-recovery"));
        var state = store.Load();
        var clip = ShelfItem.FromText("Текст из резервной копии");
        clip.KeepAfterUse = true;
        state.Items.Add(clip);
        var archived = ShelfItem.FromText("Protected in Trash");
        archived.KeepAfterUse = true;
        state.Trash.Add(new TrashEntry { Item = archived });
        store.Save(state);
        store.Save(state);
        var path = Path.Combine(store.Root, "shelf.json");
        var good = File.ReadAllBytes(path);
        var deep = new string('[', 256) + "{\"SchemaVersion\":1}" + new string(']', 256);
        foreach (var json in new[] {
            "{\"SchemaVersion\":16,\"Future\":" + deep + "}",
            "{\"Future\":" + deep + ",\"Schema\\u0056ersion\":16}"
        })
        {
            byte[] futureBytes = [.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes(json)];
            File.WriteAllBytes(path, futureBytes);
            var futureRejected = false;
            try { store.Load(); } catch (NotSupportedException) { futureRejected = true; }
            var saveBlocked = false;
            try { store.Save(state); } catch (InvalidOperationException) { saveBlocked = true; }
            check(futureRejected && saveBlocked && store.RecoveryNotice is null &&
                File.ReadAllBytes(path).SequenceEqual(futureBytes) && File.ReadAllBytes(path + ".bak").SequenceEqual(good),
                "A deeply nested future shelf refuses backup recovery and revokes writes regardless of schema key order");
            File.WriteAllBytes(path, good);
            store.Load();
        }
        var ordinary = Encoding.UTF8.GetString(good);
        var nestedVersion = "{\"Extra\":{\"SchemaVersion\":999}," + ordinary[1..];
        check(StateStore.ReadSnapshot(Encoding.UTF8.GetBytes(nestedVersion)).Items.Single().Id == clip.Id,
            "The schema probe ignores nested version keys");
        File.WriteAllText(path, "{\"Extra\":" + deep + "," + ordinary[1..]);
        check(store.Load().Items.Single().Id == clip.Id && store.RecoveryNotice is not null,
            "The regular depth limit still applies to supported shelf schemas");
        foreach (var defect in new[] { "null panels", "null panel", "missing members", "missing clip ID", "missing text", "missing kind",
            "missing protection", "missing trashed protection" })
        {
            var json = JsonNode.Parse(good)!;
            switch (defect)
            {
                case "null panels": json["Panels"] = null; break;
                case "null panel": json["Panels"]![0] = null; break;
                case "missing members": json["Panels"]![0]!.AsObject().Remove("ClipIds"); break;
                case "missing clip ID": json["Items"]![0]!.AsObject().Remove("Id"); break;
                case "missing text": json["Items"]![0]!.AsObject().Remove("Content"); break;
                case "missing kind": json["Items"]![0]!.AsObject().Remove("Kind"); break;
                case "missing protection": json["Items"]![0]!.AsObject().Remove("KeepAfterUse"); break;
                case "missing trashed protection": json["Trash"]![0]!["Item"]!.AsObject().Remove("KeepAfterUse"); break;
            }
            var damaged = json.ToJsonString();
            File.WriteAllText(path, damaged);
            var recovered = store.Load();
            check(store.RecoveryNotice != null && recovered.Items.Single().Id == clip.Id &&
                recovered.Items.Single().Content == clip.Content && recovered.Items.Single().KeepAfterUse &&
                recovered.Trash.Single().Item.KeepAfterUse && File.ReadAllText(path) == damaged,
                "CD2 recovery preserves the damaged primary until save for " + defect);
            store.Save(recovered);
            check(Directory.EnumerateFiles(store.Root, "shelf.json.corrupt-*").Any(p => File.ReadAllText(p) == damaged) &&
                File.ReadAllBytes(path + ".bak").SequenceEqual(good) && store.Load().Items.Single().Id == clip.Id,
                "CD2 recovery rotates the damaged file separately from the verified backup for " + defect);
        }
        var unprotected = JsonNode.Parse(good)!;
        unprotected["Items"]![0]!["KeepAfterUse"] = false;
        check(!StateStore.ReadSnapshot(Encoding.UTF8.GetBytes(unprotected.ToJsonString())).Items.Single().KeepAfterUse,
            "An explicit false KeepAfterUse remains valid in schema 15");
        unprotected["Items"]![0]!.AsObject().Remove("KeepAfterUse");
        var invalidSnapshot = false;
        try { StateStore.ReadSnapshot(Encoding.UTF8.GetBytes(unprotected.ToJsonString())); }
        catch (InvalidDataException) { invalidSnapshot = true; }
        check(invalidSnapshot, "A schema 15 archive cannot silently strip protection when no backup is available");
        unprotected["SchemaVersion"] = 14;
        var legacy = StateStore.ReadSnapshot(Encoding.UTF8.GetBytes(unprotected.ToJsonString()));
        check(!legacy.Items.Single().KeepAfterUse && legacy.Trash.Single().Item.KeepAfterUse,
            "Pre-15 shelves still accept an omitted flag and preserve any explicit protection");
        foreach (var damage in new Action<PanelSet>[]
        {
            panel => panel.ClipIds = null!,
            panel => panel.Stacks = null!,
            panel => panel.Stacks.Add(null!),
            panel => panel.Stacks.Add(new ClipStack { ClipIds = null! })
        })
        {
            var malformed = store.Load();
            damage(malformed.Panels.Single());
            var invalid = false;
            try { store.Save(malformed); } catch (InvalidDataException) { invalid = true; }
            check(invalid && File.ReadAllBytes(path).SequenceEqual(good), "CD2 invalid panel references fail before capture without changing the saved library");
        }
        const string future = "{\"SchemaVersion\":2147483648,\"Items\":\"future\"}";
        File.WriteAllText(path, future);
        var refused = false;
        try { store.Load(); } catch (NotSupportedException) { refused = true; }
        var blocked = false;
        try { store.Save(state); } catch (InvalidOperationException) { blocked = true; }
        check(refused && blocked && File.ReadAllText(path) == future && File.ReadAllBytes(path + ".bak").SequenceEqual(good),
            "CD2 future versions above Int32 never fall back to an older backup or retain write permission");
    }
}
