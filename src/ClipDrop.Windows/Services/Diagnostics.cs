using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace ClipDrop.Windows.Services;

public sealed record DiagnosticsContext(
    string Theme,
    int OpenPanels,
    int TotalPanels,
    int TrashCount,
    bool DownloadsEnabled,
    string DownloadsSource,
    bool ShareXEnabled,
    bool AutoSaveClipboard,
    int DisplayCount,
    bool? DockHotkeyAvailable,
    bool? LibraryHotkeyAvailable);

public sealed class Diagnostics
{
    private readonly Queue<string> _events = new();
    public static string NativeVersion => typeof(Diagnostics).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()
        ?.InformationalVersion.Split('+')[0] ?? "unknown";

    public static string Version => ClipDrop.Core.ReleaseVersion.Label(NativeVersion) + " Preview";

    internal static string Sanitize(string text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var cleaned = Regex.Replace(text, @"https?://\S+", "[URL]");
        cleaned = Regex.Replace(cleaned, @"[A-Za-z]:\\(?:(?!\s*\[URL\])[^\r\n\""<>|'])*", "[path]");
        cleaned = Regex.Replace(cleaned, @"\\\\(?:(?!\s*\[URL\])[^\r\n\""<>|'])+", "[unc]");
        cleaned = Regex.Replace(cleaned, @"%USERPROFILE%(?:\\(?:(?!\s*\[URL\])[^\r\n\""<>|'])*)?", "[path]", RegexOptions.IgnoreCase);
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrEmpty(userProfile))
            cleaned = cleaned.Replace(userProfile, "[path]", StringComparison.OrdinalIgnoreCase);
        return cleaned.Length > 500 ? cleaned[..500] : cleaned;
    }

    public void Record(string operation, Exception error)
    {
        var message = Sanitize(error.Message);
        _events.Enqueue($"{DateTimeOffset.UtcNow:O} | {operation} | {error.GetType().Name} | 0x{error.HResult:X8} | {message}");
        while (_events.Count > 30) _events.Dequeue();
    }

    public void Note(string operation, string detail)
    {
        _events.Enqueue($"{DateTimeOffset.UtcNow:O} | {operation} | {Sanitize(detail)}");
        while (_events.Count > 30) _events.Dequeue();
    }

    public string Report(int count, string state, DiagnosticsContext? context = null)
    {
        var summary = context is null
            ? ""
            : $"Theme: {context.Theme} | Panels: {context.OpenPanels}/{context.TotalPanels} | Trash: {context.TrashCount}\n" +
              $"Downloads: {(context.DownloadsEnabled ? context.DownloadsSource : "off")} | ShareX: {(context.ShareXEnabled ? "on" : "off")} | Auto-save: {(context.AutoSaveClipboard ? "on" : "off")}\n" +
              $"Displays: {context.DisplayCount} | Hotkeys: dock={(context.DockHotkeyAvailable is true ? "ok" : context.DockHotkeyAvailable is false ? "busy" : "n/a")}, library={(context.LibraryHotkeyAvailable is true ? "ok" : context.LibraryHotkeyAvailable is false ? "busy" : "n/a")}\n";
        return $"ClipDrop {Version}\nNative version: {NativeVersion}\nMade by Nasaat\nOS: {RuntimeInformation.OSDescription}\n" +
            $"Architecture: {RuntimeInformation.ProcessArchitecture}\nRuntime: {RuntimeInformation.FrameworkDescription}\n" +
            $"Items: {count}\nStorage: {state}\n{summary}UTC: {DateTimeOffset.UtcNow:O}\n\n" +
            "Recent events and errors (no clipboard, paths, or item contents are recorded):\n" + string.Join("\n", _events) +
            "\n\nReproduction steps: [add the actions that led to the issue]\n";
    }
}
