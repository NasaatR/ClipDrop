using System;
using System.Collections.Generic;
using System.Linq;
using ClipDrop.Core;

internal static class LibraryIndexChecks
{
    public static void Run(Action<bool, string> check)
    {
        var state = new ShelfState();
        var time = DateTimeOffset.UnixEpoch.AddDays(1);
        var pin = ShelfItem.FromText("first"); pin.CreatedUtc = time; pin.Group = "All groups";
        var second = ShelfItem.FromText("Second"); second.CreatedUtc = time.AddSeconds(1); second.InHistory = false;
        var path = new ShelfItem { CreatedUtc = time.AddSeconds(2), Title = "Renamed", Group = "Art", FilePath = @"D:\Эскизы\📁\File.psd" };
        var auto = ShelfItem.FromText("Auto"); auto.HistoryOnly = true; auto.CaptureOrigin = "ShareX"; auto.LastSavedUtc = time.AddDays(1);
        var used = ShelfItem.FromText("Removed"); used.CreatedUtc = time; used.Group = "Trash only"; used.CaptureOrigin = "ShareX";
        state.Items.AddRange([pin, second, path, auto]);
        state.Trash.Add(new TrashEntry { Item = used });
        var index = new LibraryIndex(state, [pin, auto]);
        var all = index.Filter("All", " ");
        check(!all.IsFiltered && all.Total == 3 && all.Items.SequenceEqual([pin, path, second]), "Panel pins lead active items and auto-only history stays out");
        check(index.Filter("Pinned", "").Items.SequenceEqual([pin]), "Pinned results follow the selected panel, independent of global pin flags");
        check(index.Groups.Contains("Trash only") && index.Filter("All", "", "All groups").Items.SequenceEqual([pin]), "A literal group with the all-groups caption remains selectable");
        check(index.Filter("All", "  эСКИЗЫ\\📁 ").Items.Single() == path, "Case-insensitive folder search uses the underlying path without filesystem access");
        check(index.Filter("All", "ART").Items.Single() == path && index.Filter("All", "renamed").Items.Single() == path, "Group and renamed title are searchable");
        check(index.Filter("All", "  FIRST ", shareX: true).Items.Single() == pin, "Inactive history source never filters the active Library");
        var history = index.Filter("History", "", shareX: true);
        check(history.Items.SequenceEqual([auto, used]) && history.Total == 4 && index.HistoryCount == 4 && index.HasShareXHistory, "ShareX includes used clips, ordered by save time with an unfiltered denominator");
        check(index.Filter("History", "", "Trash only", true).Items.Single() == used, "History group and source selectors compose");
        check(index.Filter("Trash", "missing") is { Total: 1, IsFiltered: true, Items.Count: 0 }, "A failed Trash query is distinct from an empty collection");
        check(index.Filter("Trash", "").Items.Single() == used && !index.Filter("History", "").Items.Contains(second), "Trash and forgotten history remain independent");
        var replaced = ShelfItem.FromText("New object"); replaced.Id = pin.Id;
        state.Items[0] = replaced;
        index = new LibraryIndex(state, [replaced]);
        check(!index.Contains(pin) && index.Contains(replaced) && index.Filter("All", "new object").Items.Single() == replaced, "Same-ID restoration never aliases an old cached row");
        check(index.Filter("All", "first").Items.Count == 0, "Previous matches do not survive a revision");
        var longItem = ShelfItem.FromText(new string('x', 64 * 1024) + " Привет");
        state.Items.Add(longItem);
        index = new LibraryIndex(state, []);
        check(index.Filter("All", "ПРИВЕТ").Items.Single() == longItem, "Full text after the title truncation remains searchable");
        var files = new ShelfState();
        var fileA = new ShelfItem { Kind = ItemKind.File, FilePath = "D:\\И\u0306ога\\Кадр.png" };
        var fileB = new ShelfItem { Kind = ItemKind.File, FilePath = "D:\\Йога\\Кадр.png" };
        files.Items.AddRange([fileA, fileB]);
        var fileIndex = new LibraryIndex(files, []);
        check(fileIndex.Filter("All", "йога").Items.Count == 2 && !fileA.SameContent(fileB),
            "CD2 canonical Cyrillic folder matches preserve both distinct NTFS identities");
        fileIndex.Filter("All", "И");
        check(fileIndex.Filter("All", "И\u0306ОГА").Items.Count == 2 && fileA.FilePath == "D:\\И\u0306ога\\Кадр.png",
            "CD2 adding a combining mark widens incremental candidates without rewriting paths");
        var large = new ShelfState();
        for (var i = 0; i < 5000; i++)
            large.Items.Add(new ShelfItem { Title = $"Draft {i}", Group = i % 2 == 0 ? "Even" : "Odd", Content = $"Note {i}", CreatedUtc = time.AddMinutes(i) });
        var largeIndex = new LibraryIndex(large, []);
        var original = largeIndex.Filter("All", "").Items;
        var descending = large.Items.AsEnumerable().Reverse().ToArray();
        foreach (var term in new[] { "n", "NoTe 4", "note 49", "note 4999", "note 49999", "note 49", "note 1", "DRAFT 0", "" })
        {
            var result = largeIndex.Filter("All", term);
            var expected = descending.Where(i => new[] { i.Title, i.Content, i.Group }.Any(f => f.Contains(term, StringComparison.OrdinalIgnoreCase)));
            check(result.Total == 5000 && result.Items.SequenceEqual(expected), $"5,000-clip incremental results match a fresh scan for '{term}'");
        }
        check(ReferenceEquals(original, largeIndex.Filter("All", "").Items), "Clearing returns the original ordered source without re-sorting");
        var cached = largeIndex.Filter("All", "note 1").Items;
        check(ReferenceEquals(cached, largeIndex.Filter("All", "  NOTE 1  ").Items), "Equivalent queries reuse results");
        check(largeIndex.Filter("All", "note 1", "Even").Items.All(i => i.Group == "Even") &&
            largeIndex.Filter("All", "note 1", "Odd").Items.Any(i => i.Title == "Draft 1"), "A group change widens candidates before applying the same search");
    }
}
