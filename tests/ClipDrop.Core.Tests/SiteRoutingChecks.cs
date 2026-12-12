using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using ClipDrop.Core;

internal static class SiteRoutingChecks
{
    public static void Run(string root, Action<bool, string> check)
    {
        var scope = Directory.CreateDirectory(Path.Combine(root, "site-rules")).FullName;
        var source = Directory.CreateDirectory(Path.Combine(scope, "Downloads")).FullName;
        var destination = Directory.CreateDirectory(Path.Combine(scope, "Images")).FullName;
        var rule = new SiteRoute("example.com", destination, "Image", true);
        var rules = new[] { rule, rule with { Domain = "cdn.example.com" },
            rule with { Domain = "static.cdn.example.com", IncludeSubdomains = false } };
        SiteRouting.Validate(rules);
        check(SiteRouting.Match(rules, "static.cdn.example.com") == rules[2] &&
            SiteRouting.Match(rules, "more.static.cdn.example.com") == rules[1] &&
            SiteRouting.Match(rules, "example.com") == rule &&
            SiteRouting.Match(rules, "badexample.com") == null &&
            SiteRouting.Match(rules, "example.com.attacker.test") == null &&
            SiteRouting.Match(rules, null) == null, "Site rules use longest label-aware match without suffix confusion");
        check(SiteRouting.NormalizeDomain("EXAMPLE.com") == "example.com" &&
            SiteRouting.NormalizeDomain("пример.рф") == "xn--e1afmkfd.xn--p1ai", "Routing domains share Chrome's normalized DNS representation");
        static bool Invalid(Action operation)
        {
            try { operation(); return false; }
            catch (InvalidDataException) { return true; }
        }
        check(new[] { "https://example.com", "127.0.0.1", "*.example.com", "example.com:443", "bad..com", "foo.local." }
            .All(value => Invalid(() => SiteRouting.NormalizeDomain(value))), "Routes reject arbitrary URLs, IPs, wildcards, ports and empty labels");
        check(new[] { "CON", "NUL.jpg", "COM1.png", "../bad", @"..\bad", "foo:bar", "a?", "  ", "{url}", "{", "a}", ".hidden" }
            .All(value => Invalid(() => SiteRouting.Validate(new[] { rule with { Template = value } }))),
            "Templates reject traversal, alternate streams, devices and malformed tokens");
        check(new[] { @"\\server\folder", @"C:\bad\..\ok", @"C:\AUX", @"C:relative", "relative", @"C:\temp:stream" }
            .All(value => Invalid(() => SiteRouting.Validate(new[] { rule with { Folder = value } }))) &&
            Invalid(() => SiteRouting.Validate(new[] { rule, rule })) &&
            Invalid(() => SiteRouting.Validate(Enumerable.Range(0, SiteRouting.MaximumRules + 1)
                .Select(i => rule with { Domain = $"site{i}.example.com" }).ToArray())),
            "Invalid folders, duplicate rule identities and oversized rule sets are rejected before disk access");
        check(SiteRouting.FileName("{name}_{domain}_{date}_{time}_{format}", "example.com", "Реф_{date}.WeBp",
            new DateTimeOffset(2026, 12, 12, 12, 30, 45, TimeSpan.FromHours(3))) ==
            "Реф_{date}_example.com_2026-12-12_09-30-45_WEBP.WeBp", "Template interpolation is single-pass, UTC, Unicode-safe and preserves the extension");

        var now = DateTimeOffset.UtcNow;
        var since = now.AddSeconds(-1);
        BrowserDownload Add(int i, string ext = ".png", string? site = "example.com")
        {
            var path = Path.Combine(source, $"Тест {i:000}{ext}");
            File.WriteAllText(path, $"payload {i}");
            File.SetLastWriteTimeUtc(path, now.UtcDateTime);
            return new BrowserDownload(path, now) { Site = site };
        }

        var burst = Enumerable.Range(1, 64).Select(i => Add(i)).ToArray();
        var ignored = new[] { Add(0) with { CompletedUtc = since }, Add(95, ".exe"),
            Add(96, site: null), Add(97, site: "different.test") };
        var original = Path.Combine(destination, "Image.png");
        File.WriteAllText(original, "never replace");
        var catalog = Path.Combine(scope, "catalog");
        var message = new BrowserDownloadMessage { Version = 1, ProfileId = Guid.NewGuid().ToString("D"),
            Type = "downloads", Revision = 1, CapturedUtc = DateTimeOffset.UtcNow, Files = burst.Concat(ignored).ToArray() };
        BrowserDownloads.Save(catalog, JsonSerializer.SerializeToUtf8Bytes(message, BrowserDownloads.Json));
        var all = BrowserDownloads.ReadCandidates(catalog);
        check(all.Length == burst.Length + ignored.Length && BrowserDownloads.Scan(catalog).Files.Length == RecentDownloads.Maximum,
            "The routing queue is independent of the visible Chrome tray row cap");
        check(RouteCopies.Process(scope, rules, null, all).Copied == 0 && Directory.EnumerateFiles(destination).Count() == 1,
            "Routing is off until explicitly enabled");
        var report = RouteCopies.Process(scope, rules, since, all);
        check(report.Copied == 64 && report.Pending == 0 && File.ReadAllText(original) == "never replace" &&
            File.ReadAllText(Path.Combine(destination, "Image (64).png")) == "payload 64" &&
            burst.All(f => File.Exists(f.Path)) && Directory.GetFiles(destination).Length == 65,
            "A 64-image collision burst preserves originals and skips older, unrelated and non-image downloads");
        var reopened = new StateStore(Path.Combine(scope, "state"));
        var state = reopened.Load(); state.Settings.SiteRoutes = rules.ToList(); state.Settings.RoutingSinceUtc = since;
        reopened.Save(state);
        var persisted = new StateStore(reopened.Root).Load().Settings;
        check(persisted.SiteRoutes.SequenceEqual(rules) && persisted.RoutingSinceUtc == since &&
            RouteCopies.Process(scope, persisted.SiteRoutes, persisted.RoutingSinceUtc, all).Copied == 0 &&
            Directory.GetFiles(destination).Length == 65, "Shelf restart plus Chrome replay never copies accepted files twice");
        var journal = Path.Combine(scope, "site-routing-v1.json");
        var claims = JsonSerializer.Deserialize<Dictionary<string, int>>(File.ReadAllBytes(journal))!;
        var firstId = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(burst[0].Path.ToUpperInvariant() +
            "\n" + now.UtcTicks.ToString(CultureInfo.InvariantCulture))));
        claims[firstId] = 1; // Interrupted after the move, before final acknowledgement
        SettingsBundle.WriteAtomic(journal, JsonSerializer.SerializeToUtf8Bytes(claims));
        var resume = RouteCopies.Process(scope, rules, since, all);
        check(resume.Pending == 0 && Directory.GetFiles(destination).Length == 65 &&
            JsonSerializer.Deserialize<Dictionary<string, int>>(File.ReadAllBytes(journal))![firstId] == -1,
            "Recovery verifies the reserved collision slot instead of duplicating a published image");

        var unavailable = Add(99);
        var late = new[] { rule with { Folder = Path.Combine(scope, "offline") } };
        var waiting = RouteCopies.Process(scope, late, since, new[] { unavailable });
        Directory.CreateDirectory(late[0].Folder);
        var recovered = RouteCopies.Process(scope, late, since, new[] { unavailable });
        check(waiting.Pending == 1 && waiting.Copied == 0 && waiting.FirstIssue != null &&
            recovered.Copied == 1 && recovered.Pending == 0, "A missing destination remains retryable until a copy succeeds");
        var cancel = new CancellationToken(canceled: true);
        var cancelled = false;
        try { RouteCopies.Process(scope, rules, since, new[] { Add(100) }, cancel); }
        catch (OperationCanceledException) { cancelled = true; }
        check(cancelled && Directory.GetFiles(destination).Length == 65, "A cancelled routing run does not publish copies");
        if (!OperatingSystem.IsWindows())
        {
            var alias = Path.Combine(scope, "alias");
            Directory.CreateSymbolicLink(alias, destination);
            var outcome = RouteCopies.Process(scope, new[] { rule with { Folder = alias } }, since, new[] { Add(101) });
            check(outcome.Pending == 1 && Directory.GetFiles(destination).Length == 65, "Routing rejects an existing redirected target");
            Directory.Delete(alias);
        }
    }
}
