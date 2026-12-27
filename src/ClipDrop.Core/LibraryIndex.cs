using System;
using System.Collections.Generic;
using System.Linq;

namespace ClipDrop.Core;

public readonly record struct LibraryResult(IReadOnlyList<ShelfItem> Items, int Total, bool IsFiltered);

// Owned by one Library view for one shelf revision and panel. No payload copies,
// file probes or normalized content strings. Discard on session or panel changes.
public sealed class LibraryIndex
{
    private readonly ShelfState _state;
    private readonly HashSet<string> _pins;
    private readonly HashSet<ShelfItem> _known = new();
    private ShelfItem[]? _all, _pinned, _history, _trash;
    private (string Tab, string? Group, bool ShareX) _scope;
    private string _query = "";
    private LibraryResult _last;

    public string[] Groups { get; }
    public int HistoryCount { get; }
    public bool HasShareXHistory { get; }
    public bool Contains(ShelfItem item) => _known.Contains(item);

    public LibraryIndex(ShelfState state, IEnumerable<ShelfItem> pins)
    {
        _state = state;
        _pins = pins.Select(i => i.Id).ToHashSet(StringComparer.Ordinal);
        var groups = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in state.Items.Concat(state.Trash.Select(t => t.Item)))
        {
            _known.Add(item);
            if (item.Group.Length > 0) groups.Add(item.Group);
            if (!item.InHistory) continue;
            HistoryCount++;
            if (item.CaptureOrigin == "ShareX") HasShareXHistory = true;
        }
        Groups = groups.OrderBy(g => g).Prepend("All groups").ToArray();
    }

    private ShelfItem[] All => _all ??= _state.Items.Where(i => !i.HistoryOnly)
        .OrderByDescending(i => _pins.Contains(i.Id)).ThenByDescending(i => i.CreatedUtc).ToArray();

    private ShelfItem[] Source(string tab) => tab switch
    {
        "All" => All,
        "Pinned" => _pinned ??= All.Where(i => _pins.Contains(i.Id)).ToArray(),
        "History" => _history ??= ClipHistory.Entries(_state).OrderByDescending(i => i.LastSavedUtc ?? i.CreatedUtc).ToArray(),
        // Keep the existing creation order with deletion time as a stable tie breaker.
        "Trash" => _trash ??= _state.Trash.OrderByDescending(t => t.Item.CreatedUtc)
            .ThenByDescending(t => t.DeletedUtc).Select(t => t.Item).ToArray(),
        _ => throw new ArgumentOutOfRangeException(nameof(tab))
    };

    private static string FileSearchForm(string value)
    {
        // Cyrillic letters can arrive as a base letter plus a combining mark.
        // Do not normalize stored paths, clip payloads or ordinary ASCII searches.
        if (!value.AsSpan().ContainsAnyInRange('\u0300', '\u036F')) return value;
        try { return value.Normalize(); }
        catch (ArgumentException) { return value; } // Incomplete UTF-16 input still supports literal matches.
    }

    private static bool PathMatches(string path, string query, string fileQuery)
    {
        if (path.Contains(query, StringComparison.OrdinalIgnoreCase)) return true;
        var comparable = FileSearchForm(path);
        return (!ReferenceEquals(path, comparable) || !ReferenceEquals(query, fileQuery)) &&
            comparable.Contains(fileQuery, StringComparison.OrdinalIgnoreCase);
    }

    private static bool Matches(ShelfItem item, string query, string fileQuery) =>
        item.Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
        item.Group.Contains(query, StringComparison.OrdinalIgnoreCase) ||
        item.FilePath is string path && PathMatches(path, query, fileQuery) ||
        item.Content.Contains(query, StringComparison.OrdinalIgnoreCase);

    public LibraryResult Filter(string tab, string query, string? group = null, bool shareX = false)
    {
        shareX &= tab == "History";
        query = query.Trim();
        var scope = (tab, group, shareX);
        var source = Source(tab);
        var filtered = query.Length != 0 || group != null || shareX;
        if (_scope == scope && string.Equals(query, _query, StringComparison.OrdinalIgnoreCase))
            return _last;

        IReadOnlyList<ShelfItem> matches = source;
        if (filtered)
        {
            // Extending a term can only narrow matches within the same tab/group/source.
            // Backspace, replacement and cross-tab searches start from their full source.
            // A newly typed combining mark can change the preceding letter.
            var fileQuery = FileSearchForm(query);
            var narrow = _scope == scope && fileQuery == query && query.StartsWith(_query, StringComparison.OrdinalIgnoreCase);
            IReadOnlyList<ShelfItem> candidates = narrow ? _last.Items : source;
            var found = new List<ShelfItem>();
            for (var i = 0; i < candidates.Count; i++)
            {
                var item = candidates[i];
                if (group != null && item.Group != group || shareX && item.CaptureOrigin != "ShareX") continue;
                if (query.Length == 0 || Matches(item, query, fileQuery)) found.Add(item);
            }
            matches = found;
        }
        _scope = scope;
        _query = query;
        return _last = new LibraryResult(matches, source.Length, filtered);
    }
}
