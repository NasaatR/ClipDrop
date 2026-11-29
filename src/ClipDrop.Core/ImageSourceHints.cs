using System;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace ClipDrop.Core;

public static class ImageSourceHints
{
    private static readonly Regex Image = new("<img\\b[^>]{0,8192}>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
    private static readonly Regex Attribute = new("(?<=[\\s/])(srcset|src)\\s*=\\s*(?:\"([^\"]*)\"|'([^']*)'|([^\\s>]+))", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
    public static bool Allowed(Uri uri) => uri.IsAbsoluteUri && uri.Scheme is "http" or "https" && uri.IsDefaultPort &&
        uri.UserInfo.Length == 0 && uri.AbsoluteUri.Length <= 8192 && uri.DnsSafeHost.Length > 0;
    public static Uri? Find(string? html, string? text)
    {
        try
        {
            if (html is { Length: <= 1048576 })
            {
                Uri? source = null;
                foreach (var line in html.Split('\n').Take(20))
                    if (line.StartsWith("SourceURL:", StringComparison.OrdinalIgnoreCase) && Uri.TryCreate(line[10..].Trim(), UriKind.Absolute, out var parsed) && Allowed(parsed)) source = parsed;
                var tag = Image.Match(html);
                if (tag.Success)
                {
                    var attributes = Attribute.Matches(tag.Value).Cast<Match>().Select(m => (Name: m.Groups[1].Value, Value: WebUtility.HtmlDecode(m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Success ? m.Groups[3].Value : m.Groups[4].Value))).ToArray();
                    var srcset = attributes.FirstOrDefault(a => a.Name.Equals("srcset", StringComparison.OrdinalIgnoreCase)).Value;
                    if (srcset is not null)
                        foreach (var candidate in ParseSrcset(srcset).OrderByDescending(c => c.Score))
                            if (Resolve(candidate.Url, source) is { } url) return url;
                    var src = attributes.FirstOrDefault(a => a.Name.Equals("src", StringComparison.OrdinalIgnoreCase)).Value;
                    if (src is not null && Resolve(src, source) is { } image) return image;
                }
            }
            if (text is { Length: <= 8192 } && Uri.TryCreate(text.Trim(), UriKind.Absolute, out var direct) && Allowed(direct) && MediaFiles.IsImage(direct.AbsolutePath)) return direct;
        }
        catch (RegexMatchTimeoutException) { }
        return null;
    }
    private static System.Collections.Generic.List<(string Url, double Score)> ParseSrcset(string srcset)
    {
        var result = new System.Collections.Generic.List<(string Url, double Score)>();
        var i = 0; var length = srcset.Length;
        while (i < length)
        {
            while (i < length && (char.IsWhiteSpace(srcset[i]) || srcset[i] == ',')) i++;
            if (i >= length) break;
            var start = i;
            while (i < length && !char.IsWhiteSpace(srcset[i])) i++;
            var rawUrl = srcset[start..i];
            if (rawUrl.EndsWith(','))
            {
                var trimmed = rawUrl.TrimEnd(',');
                if (trimmed.Length > 0) result.Add((trimmed, 0));
                continue;
            }
            while (i < length && char.IsWhiteSpace(srcset[i])) i++;
            var descStart = i;
            while (i < length && srcset[i] != ',') i++;
            var descriptor = srcset[descStart..i].Trim();
            if (i < length && srcset[i] == ',') i++;
            var token = descriptor.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
            var score = double.TryParse(token.TrimEnd('w', 'x', 'W', 'X'), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var n) && double.IsFinite(n) && n > 0 ? n : 0;
            result.Add((rawUrl, score));
        }
        return result;
    }
    private static Uri? Resolve(string value, Uri? source)
    {
        if (value.StartsWith("//", StringComparison.Ordinal)) value = "https:" + value;
        if (Uri.TryCreate(value, UriKind.Absolute, out var url) && Allowed(url)) return url;
        return source is not null && Uri.TryCreate(source, value, out url) && Allowed(url) ? url : null;
    }
    public static bool PublicAddress(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (IPAddress.IsLoopback(address)) return false;
        var b = address.GetAddressBytes();
        if (address.AddressFamily == AddressFamily.InterNetworkV6)
            return b[0] is >= 0x20 and <= 0x3f &&
                !(b[0] == 0x20 && b[1] == 0x02) && // 2002::/16 (6to4)
                !(b[0] == 0x20 && b[1] == 0x01 && (b[2] & 0xfe) == 0x00) && // 2001::/23 (Teredo, Benchmarking, ORCHID)
                !(b[0] == 0x20 && b[1] == 0x01 && b[2] == 0x0d && b[3] == 0xb8); // 2001:db8::/32 (Documentation)
        return address.AddressFamily == AddressFamily.InterNetwork && b[0] is > 0 and < 224 && b[0] != 10 && b[0] != 127 &&
            !(b[0] == 169 && b[1] == 254) && !(b[0] == 172 && b[1] is >= 16 and <= 31) && !(b[0] == 192 && b[1] == 168) &&
            !(b[0] == 100 && b[1] is >= 64 and <= 127) && !(b[0] == 198 && b[1] is 18 or 19) &&
            !(b[0] == 192 && b[1] == 0 && b[2] is 0 or 2) && !(b[0] == 192 && b[1] == 88 && b[2] == 99) &&
            !(b[0] == 198 && b[1] == 51 && b[2] == 100) && !(b[0] == 203 && b[1] == 0 && b[2] == 113);
    }
}
