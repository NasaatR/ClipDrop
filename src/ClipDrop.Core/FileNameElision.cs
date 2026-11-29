using System;
using System.Globalization;

namespace ClipDrop.Core;

// Display only. Original names and paths never change. Measure comes from the
// active renderer; character counts cannot predict proportional-font widths.
public static class FileNameElision
{
    public static string Fit(string? name, double width, Func<string, double> measure)
    {
        name ??= "";
        if (name.Length == 0 || double.IsNaN(width) || width <= 0) return "";
        if (double.IsPositiveInfinity(width) || measure(name) <= width) return name;
        const string ellipsis = "…";
        if (measure(ellipsis) > width) return "";
        var elements = StringInfo.ParseCombiningCharacters(name);
        if (elements.Length < 2) return ellipsis;
        var extension = name.LastIndexOf('.');
        foreach (var compound in new[] { ".tar.gz", ".tar.bz2", ".tar.xz", ".tar.zst", ".user.js", ".d.ts" })
            if (name.EndsWith(compound, StringComparison.OrdinalIgnoreCase) && name.Length > compound.Length)
            { extension = name.Length - compound.Length; break; }
        var tail = extension > 0 ? elements.Length - Array.BinarySearch(elements, extension) : 3;
        if (tail > elements.Length || tail < 1) tail = 3;
        tail = Math.Min(Math.Max(1, elements.Length - 2), tail);
        string Candidate(int count)
        {
            var ending = count == 1 ? 1 : Math.Max(1, (int)Math.Ceiling(count * .45));
            ending = count > tail ? Math.Max(ending, tail) : Math.Max(1, count - 1);
            var beginning = count - ending;
            return name[..elements[beginning]] + ellipsis + name[elements[elements.Length - ending]..];
        }
        var result = ellipsis;
        var low = 1; var high = elements.Length - 1;
        while (low <= high)
        {
            var count = low + (high - low) / 2;
            var candidate = Candidate(count);
            if (measure(candidate) <= width) { result = candidate; low = count + 1; }
            else high = count - 1;
        }
        return result;
    }
}
