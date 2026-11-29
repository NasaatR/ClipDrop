using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ClipDrop.Core;

public static class LibraryOperations
{
    public static int Remove(ShelfState state, IEnumerable<string> ids)
    {
        var selected = ids.ToHashSet(); var items = state.Items.Where(i => selected.Contains(i.Id)).ToArray();
        if (items.Length == 0) return 0;
        if (state.Trash.Count + items.Length > 50000) throw new InvalidOperationException("Trash is full; items were kept in Library.");
        if (state.Panels.Any(p => p.Id == state.ActivePanelId && p.ClosedUtc is null)) PanelSets.CaptureActive(state);
        var removing = items.Select(i => i.Id).ToHashSet();
        var batch = Guid.NewGuid().ToString("N"); var now = DateTimeOffset.UtcNow;
        state.Items.RemoveAll(i => removing.Contains(i.Id));
        foreach (var item in items) state.Trash.Add(new TrashEntry { Item = item, Batch = batch, DeletedUtc = now });
        return items.Length;
    }
    public static int ArchiveUsed(ShelfState state, IEnumerable<string> ids)
    {
        var requested = ids.ToHashSet();
        return Remove(state, state.Items.Where(i => requested.Contains(i.Id) && !i.KeepAfterUse).Select(i => i.Id));
    }
    public static int Restore(ShelfState state, IEnumerable<string> ids)
    {
        var selected = ids.ToHashSet(); var entries = state.Trash.Where(t => selected.Contains(t.Item.Id)).ToArray();
        if (entries.Length == 0) return 0;
        if (state.Items.Count + entries.Length > 5000) throw new InvalidOperationException("Library limit reached; items remain in Trash.");
        var existing = state.Items.Select(i => i.Id).ToHashSet();
        foreach (var entry in entries)
            if (existing.Contains(entry.Item.Id)) throw new InvalidDataException("The item already exists.");
        var hasActive = state.Panels.Any(p => p.Id == state.ActivePanelId && p.ClosedUtc is null);
        if (hasActive) PanelSets.CaptureActive(state);
        var restoring = entries.Select(e => e.Item.Id).ToHashSet();
        state.Trash.RemoveAll(t => restoring.Contains(t.Item.Id));
        foreach (var entry in entries) state.Items.Add(entry.Item);
        if (hasActive) PanelSets.ApplyActive(state);
        return entries.Length;
    }
    public static int UndoRemove(ShelfState state)
    {
        var batch = state.Trash.LastOrDefault()?.Batch;
        return batch is null ? 0 : Restore(state, state.Trash.Where(t => t.Batch == batch).Select(t => t.Item.Id));
    }
    public static void Rename(ShelfItem item, string title, string group)
    {
        title = title.Trim(); group = group.Trim();
        if (title.Length is < 1 or > 120 || group.Length > 40) throw new InvalidOperationException("Use a name up to 120 characters and group up to 40 characters.");
        item.Title = title; item.Group = group;
    }
}
