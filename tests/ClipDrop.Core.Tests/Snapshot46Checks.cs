using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ClipDrop.Core;

internal static class Snapshot46Checks
{
    public static void Run(string root, Action<bool, string> check)
    {
        var path = Path.Combine(root, "settings46");
        var icons = Path.Combine(path, "icons");
        Directory.CreateDirectory(icons);
        var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRZkAAAAASUVORK5CYII=");
        var hash = Convert.ToHexString(SHA256.HashData(png));
        File.WriteAllBytes(Path.Combine(icons, hash + ".png"), png);
        var local = new ShelfSettings
        {
            DownloadsFolder = @"C:\LocalDownloads", Left = 212, HoverResponse = 890,
            SavedStyles = [new SavedStyle { Name = "Local", IsDefault = true }],
            SiteRoutes = [new SiteRoute("a.example", @"C:\Original", "{name}")],
            RoutingSinceUtc = DateTimeOffset.UtcNow.AddDays(-1)
        };
        local.PngIcons["Save"] = new string('A', 64);
        var incoming = new ShelfSettings
        {
            Theme = "Light", AnimationsEnabled = false, DockSpacing = 0,
            DownloadsFolder = @"D:\ForeignDownloads", Left = 55,
            SavedStyles =
            [
                new SavedStyle { Name = "LOCAL", Style = new AppearanceStyle { Theme = "Light" } },
                new SavedStyle { Name = "Remote", IsDefault = true }
            ],
            SiteRoutes =
            [
                new SiteRoute("a.example", @"D:\Foreign", "{domain}_{name}", true),
                new SiteRoute("b.example", @"D:\Private", "{date}_{name}")
            ],
            RoutingSinceUtc = DateTimeOffset.UtcNow.AddDays(-20)
        };
        incoming.PngIcons["Save"] = incoming.PngIcons["Folder"] = hash;
        var full = SettingsBundle.Export(incoming, path);
        var package = SettingsBundle.Decode(full);
        var baseline = JsonSerializer.Serialize(local);
        var merged = SettingsBundle.PlanImport(package, local, SnapshotImportMode.Merge);
        var replaced = SettingsBundle.PlanImport(package, local, SnapshotImportMode.Replace);
        check(JsonSerializer.Serialize(local) == baseline && SettingsBundle.Export(package.Settings, path).SequenceEqual(full),
            "Planning merge and replace is side-effect-free on both inputs");
        check(merged is { AnimationsEnabled: false, DockSpacing: 0, Theme: "Light", Left: 212 } &&
            merged.DownloadsFolder == local.DownloadsFolder && merged.PngIcons["Save"] == local.PngIcons["Save"] &&
            merged.PngIcons["Folder"] == hash && merged.SavedStyles.Count == 2 &&
            merged.SavedStyles.Single(p => p.IsDefault).Id == local.SavedStyles.Single().Id,
            "Merge retains folders, coordinates and colliding icons/styles while applying incoming false and zero");
        check(merged.SiteRoutes.Count == 2 && merged.SiteRoutes[0] == local.SiteRoutes[0] &&
            merged.SiteRoutes[1] == incoming.SiteRoutes[1] && merged.RoutingSinceUtc is null,
            "Full merge adds only new domains and never arms imported rules");
        check(replaced.DownloadsFolder == incoming.DownloadsFolder && replaced.Left == 55 &&
            replaced.SavedStyles.Single(s => s.IsDefault).Name == "Remote" && replaced.PngIcons["Save"] == hash &&
            replaced.SiteRoutes.SequenceEqual(incoming.SiteRoutes) && replaced.RoutingSinceUtc is null,
            "Replace restores the full workstation snapshot, with new routing paused");
        check(SettingsBundle.DescribeChanges(local, replaced, false).Any(c => c.Label == "Rule · a.example" &&
            c.CurrentValue.Contains(@"C:\Original") && c.IncomingValue.Contains(@"D:\Foreign")),
            "Preflight shows the actual route folder and template in a full import");
        var portable = SettingsBundle.ExportDefaults(incoming, path);
        var portableText = Encoding.UTF8.GetString(portable);
        check(!portableText.Contains("b.example") && !portableText.Contains("Private") && !portableText.Contains("Foreign") &&
            !portable.AsSpan().StartsWith(Encoding.UTF8.Preamble),
            "Portable settings omit private site names and folders and export UTF-8 without a BOM");
        foreach (var mode in new[] { SnapshotImportMode.Merge, SnapshotImportMode.Replace })
        {
            var target = SettingsBundle.Clone(local);
            SettingsBundle.ApplyPackage(SettingsBundle.Decode(portable), target, mode);
            check(target.SiteRoutes.SequenceEqual(local.SiteRoutes) && target.RoutingSinceUtc == local.RoutingSinceUtc &&
                target.Left == local.Left && target.DownloadsFolder == local.DownloadsFolder &&
                !target.AnimationsEnabled && target.SavedStyles.Count == 2,
                $"Portable {mode} preserves machine routes and local coordinates");
        }

        var legacy = JsonNode.Parse(full)!;
        var preferences = legacy["Settings"]!.AsObject();
        foreach (var key in new[] { "SiteRoutes", "RoutingSinceUtc", "HoverResponse" }) preferences.Remove(key);
        var old = SettingsBundle.Decode(JsonSerializer.SerializeToUtf8Bytes(legacy));
        var legacyMerge = SettingsBundle.PlanImport(old, local, SnapshotImportMode.Merge);
        var legacyReplace = SettingsBundle.PlanImport(old, local, SnapshotImportMode.Replace);
        check(legacyMerge.HoverResponse == local.HoverResponse && legacyReplace.HoverResponse == InteractionSettings.DefaultHoverResponse &&
            legacyReplace.SiteRoutes.SequenceEqual(local.SiteRoutes) && legacyMerge.RoutingSinceUtc == local.RoutingSinceUtc,
            "Legacy v1 omission does not erase new machine rules or override an absent scalar in Merge");

        var target2 = SettingsBundle.Clone(local);
        var verified = SettingsBundle.Decode(full);
        SettingsBundle.ApplyPackage(verified, target2, SnapshotImportMode.Merge);
        check(JsonSerializer.Serialize(merged) == JsonSerializer.Serialize(target2), "Committed settings match the reviewed merge candidate");
        verified.Settings.SavedStyles[1].Name = "Changed";
        verified.Settings.SiteRoutes.Clear();
        check(target2.SavedStyles.Any(s => s.Name == "Remote") && target2.SiteRoutes.Count == 2,
            "Applied snapshots keep independent collections");
        void Reject(SettingsPackage bad, string message)
        {
            try { SettingsBundle.ApplyPackage(bad, local, SnapshotImportMode.Merge); }
            catch (Exception ex) when (ex is InvalidDataException or NotSupportedException)
            { check(JsonSerializer.Serialize(local) == baseline, message); return; }
            throw new Exception(message);
        }
        var invalid = SettingsBundle.Decode(full);
        invalid.Settings.SiteRoutes[0] = invalid.Settings.SiteRoutes[0] with { Template = "../escape" };
        Reject(invalid, "A changed unsafe rule cannot partially commit any setting");
        invalid = SettingsBundle.Decode(full);
        invalid.Icons[hash][0] ^= 1;
        Reject(invalid, "Tampering after decode is caught before any preference is changed");
        invalid = SettingsBundle.Decode(full);
        invalid.Settings.SiteRoutes = Enumerable.Range(1, SiteRouting.MaximumRules)
            .Select(i => new SiteRoute($"s{i}.example", @"C:\Export", "{name}")).ToList();
        Reject(invalid, "Rule capacity overflow rejects a merge atomically instead of discarding rules");
        invalid = SettingsBundle.Decode(full);
        invalid.Version++;
        Reject(invalid, "Unknown versions fail closed even through the programmatic import API");
    }
}
