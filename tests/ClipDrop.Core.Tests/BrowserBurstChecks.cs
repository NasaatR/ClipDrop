using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using ClipDrop.Core;

internal static class BrowserBurstChecks
{
    public static void Run(string root, Action<bool, string> check)
    {
        static bool Invalid(Action action)
        {
            try { action(); return false; }
            catch (InvalidDataException) { return true; }
        }

        var catalog = Path.Combine(root, "browser-burst");
        var now = DateTimeOffset.UtcNow;
        var profile = Guid.NewGuid().ToString("D");
        var files = Enumerable.Range(1, BrowserDownloads.MaximumEntries)
            .Select(i => new BrowserDownload($@"C:\Images\Серия-{i}.png", now.AddSeconds(-i), "cdn.art.example"))
            .ToArray();
        byte[] Body(long revision, BrowserDownload[] entries) =>
            JsonSerializer.SerializeToUtf8Bytes(new BrowserDownloadMessage {
                Version = 1, Type = "downloads", ProfileId = profile, Revision = revision,
                CapturedUtc = now, Files = entries
            }, BrowserDownloads.Json);

        var body = Body(10, files);
        using var wire = new MemoryStream();
        BrowserDownloads.WriteFrame(wire, body, default).GetAwaiter().GetResult();
        var frame = wire.ToArray();
        check(BinaryPrimitives.ReadUInt32LittleEndian(frame) == body.Length && frame[4] == '{' &&
            body.SequenceEqual(frame.Skip(4)), "No BOM occurs before the little-endian length or the first JSON byte");

        foreach (byte[] bad in new byte[][] {
            [.. Encoding.UTF8.Preamble, .. body], [0xc0, 0x80], [0xed, 0xa0, 0x80], [0xf0, 0x9f, 0x90]
        })
        {
            using var rejected = new MemoryStream();
            check(Invalid(() => BrowserDownloads.WriteFrame(rejected, bad, default).GetAwaiter().GetResult()) &&
                rejected.Length == 0, "Invalid UTF-8 cannot emit a partial frame");
            var raw = new byte[4 + bad.Length];
            BinaryPrimitives.WriteUInt32LittleEndian(raw, (uint)bad.Length);
            bad.CopyTo(raw, 4);
            using var input = new MemoryStream(raw);
            check(Invalid(() => BrowserDownloads.ReadFrame(input, default).GetAwaiter().GetResult()) &&
                Invalid(() => BrowserDownloads.Decode(bad)), "Invalid Unicode fails on both wire and direct catalog reads");
        }
        check(!Directory.Exists(catalog), "Rejected frames have no filesystem side effects");
        check(BrowserDownloads.CommitFromChrome(catalog, body) == new BrowserReceipt(10, BrowserCommitStatus.Applied) &&
            BrowserDownloads.ReadCandidates(catalog).SequenceEqual(files),
            "All 200 completed frames in a burst reach routing with their original order and normalized domain");
        check(BrowserDownloads.CommitFromChrome(catalog, body) == new BrowserReceipt(10, BrowserCommitStatus.Duplicate) &&
            BrowserDownloads.CommitFromChrome(catalog, Body(10, [])) == new BrowserReceipt(10, BrowserCommitStatus.Superseded) &&
            BrowserDownloads.CommitFromChrome(catalog, Body(9, [])) == new BrowserReceipt(10, BrowserCommitStatus.Superseded),
            "Lost ACK retries are idempotent while divergent and stale requests return the committed head");
        string?[] invalidSites = [null, "", "site", "127.0.0.1", "localhost:8080", "Art.example", "a..b",
            "a-.b", ".a.b", "-a.b", "a.b.", "a.b/c", "x.example?token", "user@example.com", "a." + new string('b', 64)];
        check(!invalidSites.Any(BrowserDownloads.IsValidSite) && BrowserDownloads.IsValidSite("xn--e1afmkfd.xn--p1ai"),
            "Opt-in site metadata permits ASCII DNS and punycode, rejecting URLs, IPs, ports and credentials");
        check(Invalid(() => BrowserDownloads.CommitFromChrome(catalog, Body(11, [files[0] with { Site = "x.com/path" }]))) &&
            BrowserDownloads.ReadCandidates(catalog).SequenceEqual(files), "Rejected site metadata preserves the last good burst");

        var diskFiles = files.Take(RecentDownloads.Maximum + 7).Select((entry, i) =>
        {
            var path = Path.Combine(root, "local-frame-" + i + ".png");
            File.WriteAllBytes(path, [1]);
            return entry with { Path = path };
        }).ToArray();
        BrowserDownloads.Save(catalog, Body(11, diskFiles));
        var bounded = BrowserDownloads.Scan(catalog);
        check(bounded.Files.Length == RecentDownloads.Maximum && bounded.AdditionalEntries == 7 &&
            bounded.Files.All(f => f.Site == "cdn.art.example") && BrowserDownloads.ReadCandidates(catalog).Length == diskFiles.Length,
            "The 40-row visual limit discloses additional entries without truncating routing");
        var damaged = Path.Combine(catalog, Guid.NewGuid().ToString("D") + ".json");
        File.WriteAllBytes(damaged, [0xff]);
        var partial = BrowserDownloads.ReadCandidates(catalog, out var needsRetry);
        check(needsRetry && partial.SequenceEqual(diskFiles) && Invalid(() => BrowserDownloads.ReadCandidates(catalog)),
            "A damaged profile reports a retry without blocking valid profiles in the same burst");
        File.Delete(damaged);
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        try { BrowserDownloads.ReadCandidates(catalog, stop.Token); throw new Exception("Canceled read returned a batch"); }
        catch (OperationCanceledException) { check(true, "A canceled catalog read cannot masquerade as an empty burst"); }
        check(BrowserDownloads.CommitFromChrome(catalog, Body(12, [])).Changed &&
            BrowserDownloads.ReadCandidates(catalog).Length == 0 && diskFiles.All(entry => File.Exists(entry.Path)),
            "Pausing clears the catalog without deleting any captured original");
    }
}
