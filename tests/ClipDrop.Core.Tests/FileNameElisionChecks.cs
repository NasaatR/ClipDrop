using System;
using System.Globalization;
using System.Linq;
using ClipDrop.Core;

internal static class FileNameElisionChecks
{
    public static void Run(Action<bool, string> check)
    {
        static double Count(string value) => StringInfo.ParseCombiningCharacters(value).Length;
        var name = "Mosaic_campaign_approved_1080x1920_final_v021.psd";
        check(FileNameElision.Fit(name, Count(name), Count) == name, "An already fitting filename is never shortened");
        var fitted = FileNameElision.Fit(name, 24, Count);
        check(fitted.StartsWith("Mosaic", StringComparison.Ordinal) && fitted.EndsWith("v021.psd", StringComparison.Ordinal) && fitted.Count(c => c == '…') == 1 && Count(fitted) <= 24,
            "Middle elision retains the project prefix, differentiating version and complete extension");
        var next = FileNameElision.Fit(name.Replace("v021", "v022"), 24, Count);
        check(next != fitted && next.EndsWith("v022.psd", StringComparison.Ordinal), "Adjacent versions remain distinguishable after shortening");
        check(FileNameElision.Fit("Mosaic_delivery_archive_2026_approved.tar.gz", 18, Count).EndsWith(".tar.gz", StringComparison.Ordinal), "Compound archive extensions survive middle elision");
        check(FileNameElision.Fit("README_without_any_extension", 14, Count).StartsWith("READ", StringComparison.Ordinal), "Extensionless names retain a useful leading fragment");
        check(FileNameElision.Fit(".hidden_configuration_file", 14, Count).Contains('…'), "A leading dot is handled as part of the name");
        check(FileNameElision.Fit(name, 0, Count) == "" && FileNameElision.Fit(name, double.NaN, Count) == "" &&
              FileNameElision.Fit(name, double.PositiveInfinity, Count) == name && FileNameElision.Fit(null, 30, Count) == "", "Zero, missing and unbounded layout constraints produce deterministic labels");
        check(FileNameElision.Fit("abcde", .5, Count) == "" && FileNameElision.Fit("abcde", 1, Count) == "…", "Tiny available widths do not overflow with an ellipsis");
        var unicode = "A\u0308_Съёмка_👩🏽‍🎨_👨‍👩‍👧‍👦_исходники_финал_v03.png";
        for (var width = 2; width < 28; width++)
        {
            var result = FileNameElision.Fit(unicode, width, Count);
            check(Count(result) <= width, "Unicode filename remains within width " + width);
            var parts = result.Split('…');
            if (parts.Length == 2)
            {
                var boundaries = StringInfo.ParseCombiningCharacters(unicode).Append(unicode.Length).ToArray();
                check(boundaries.Contains(parts[0].Length) && boundaries.Contains(unicode.Length - parts[1].Length), "Unicode elision preserves complete grapheme boundaries at width " + width);
            }
        }
        static double Variable(string value) => value.Sum(c => c == 'W' ? 3 : c == 'i' ? .4 : 1);
        var wide = "WWWiiiiiiiiii_very_long_delivery_version_WWW_v3.mov";
        var measured = FileNameElision.Fit(wide, 26, Variable);
        check(Variable(measured) <= 26 && measured.EndsWith(".mov", StringComparison.Ordinal), "Fitting uses measured proportional widths rather than a fixed character limit");
        var calls = 0;
        FileNameElision.Fit(new string('a', 10000) + ".psd", 36, value => { calls++; return Count(value); });
        check(calls < 25, "Even an unusually long display name uses a bounded logarithmic number of font measurements");
    }
}
