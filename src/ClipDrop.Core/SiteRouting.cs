using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace ClipDrop.Core;

public sealed record SiteRoute(string Domain, string Folder, string Template, bool IncludeSubdomains = false);

// No path token is interpreted as a directory. Only a user-chosen absolute
// folder is eligible, and only the original image extension can be used.
public static class SiteRouting
{
    public const int MaximumRules = 32;
    public const int MaximumTemplate = 120;
    public const string DefaultTemplate = "{date}_{name}";
    private const int MaximumStem = 180;

    public static string NormalizeDomain(string value)
    {
        if (!string.IsNullOrWhiteSpace(value) && value.Length <= 512)
        {
            try
            {
                var domain = new IdnMapping { UseStd3AsciiRules = true }.GetAscii(value.Trim()).ToLowerInvariant();
                if (BrowserDownloads.IsValidSite(domain)) return domain;
            }
            catch (ArgumentException) { }
        }
        throw new InvalidDataException("Enter a domain such as example.com without a URL, port or wildcard.");
    }

    // Structural validation also runs during snapshot preview. Never probe
    // a filesystem path supplied by a settings file until explicitly enabled.
    public static void Validate(IReadOnlyList<SiteRoute>? routes)
    {
        if (routes is null || routes.Count > MaximumRules)
            throw new InvalidDataException($"Keep up to {MaximumRules} site rules.");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var route in routes)
        {
            if (route is null || !BrowserDownloads.IsValidSite(route.Domain))
                throw new InvalidDataException("Invalid routing domain.");
            if (!seen.Add(route.Domain)) throw new InvalidDataException("That domain already has a rule. Edit it instead.");
            if (!LocalSyntax(route.Folder)) throw new InvalidDataException("Choose a local folder below the drive root.");
            _ = FileName(route.Template, route.Domain, "Sample.png", DateTimeOffset.UnixEpoch);
        }
    }

    internal static bool LocalSyntax(string? path)
    {
        if (path is not { Length: > 1 and <= 4096 }) return false;
        if (BrowserDownloads.IsLocalWindowsPath(path)) return true;
        // Allow real native test roots for the cross-platform Core suite.
        return !OperatingSystem.IsWindows() && path[0] == '/' && !path.Contains('\\') &&
            !path.Any(char.IsControl) && !path.Contains(':') &&
            path[1..].Split('/').All(s => s is not ("" or "." or ".."));
    }

    public static SiteRoute? Match(IReadOnlyList<SiteRoute> routes, string? site)
    {
        if (site is null || !BrowserDownloads.IsValidSite(site)) return null;
        SiteRoute? best = null;
        foreach (var route in routes)
        {
            if (site == route.Domain) return route;
            if (route.IncludeSubdomains && site.EndsWith("." + route.Domain, StringComparison.Ordinal) &&
                (best is null || best.Domain.Length < route.Domain.Length)) best = route;
        }
        return best;
    }

    private static bool Unsafe(char ch) => char.IsControl(ch) || ch is '/' or '\\' or ':' or '*' or '?' or '"' or '<' or '>' or '|' ||
        ch is >= '\u202a' and <= '\u202e' or >= '\u2066' and <= '\u2069';

    public static string FileName(string template, string domain, string original, DateTimeOffset completed)
    {
        if (!BrowserDownloads.IsValidSite(domain) || string.IsNullOrWhiteSpace(original) ||
            original.Any(Unsafe) || !MediaFiles.IsImage(original) || RecentDownloads.IsTemporary(original))
            throw new InvalidDataException("Choose an image name and a valid site.");
        if (string.IsNullOrWhiteSpace(template) || template.Length > MaximumTemplate ||
            template.Any(Unsafe) || template.StartsWith('.') || template.EndsWith('.') || template != template.Trim())
            throw new InvalidDataException("Use a filename without path separators, reserved characters or outer spaces.");
        var extension = Path.GetExtension(original);
        var utc = completed.UtcDateTime;
        var stem = new StringBuilder();
        for (var i = 0; i < template.Length; i++)
        {
            var c = template[i];
            if (c == '}') throw new InvalidDataException("Unexpected closing brace in filename.");
            if (c != '{') { stem.Append(c); continue; }
            var end = template.IndexOf('}', i + 1);
            if (end < 0) throw new InvalidDataException("Finish the filename token with }.");
            stem.Append(template[(i + 1)..end] switch
            {
                "name" => Path.GetFileNameWithoutExtension(original),
                "domain" => domain,
                "date" => utc.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                "time" => utc.ToString("HH-mm-ss", CultureInfo.InvariantCulture),
                "format" => extension[1..].ToUpperInvariant(),
                _ => throw new InvalidDataException("Unknown token. Use {name}, {domain}, {date}, {time} or {format}.")
            });
            i = end;
        }
        if (stem.Length > MaximumStem)
            stem.Length = char.IsHighSurrogate(stem[MaximumStem - 1]) ? MaximumStem - 1 : MaximumStem;
        var result = stem.ToString().Trim().TrimEnd('.', ' ');
        if (result.Length == 0 || result.StartsWith('.') || BrowserDownloads.HasReservedDeviceSegment(result))
            throw new InvalidDataException("Choose a non-reserved filename.");
        return result + extension;
    }
}
