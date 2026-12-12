using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using ClipDrop.Core;
using ClipDrop.Windows.Services;

namespace ClipDrop.Windows.Views;

public sealed class SettingsTransferSection : StackPanel
{
    private readonly ShelfSettings _settings;
    private readonly string _root;
    private readonly Action _changed;
    private readonly Func<bool> _save;
    private readonly Action<string> _copyText;
    private readonly Action? _prepare;
    internal SegmentedControl ImportModeSelector { get; } = new("Import mode",
        new[] { "Merge", "Replace" }, new[] { "Merge", "Replace" }, "Merge");
    private SnapshotImportMode Mode => ImportModeSelector.SelectedValue == "Merge"
        ? SnapshotImportMode.Merge : SnapshotImportMode.Replace;
    private readonly TextBlock _modeHelp = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(2, 4, 0, 6) };
    private readonly Button _copy = new() { Content = "Copy settings", ToolTip = "Copy portable defaults without folder paths and display coordinates" };
    private readonly Button _paste = new() { Content = "Paste settings", ToolTip = "Apply copied ClipDrop settings or portable defaults from clipboard or pasted JSON" };
    private readonly Button _pasteDefault = new() { Content = "Paste & set default", ToolTip = "Apply copied settings and save its visual style as your personal default" };
    private readonly Button _copyBackup = new() { Content = "Copy full backup", ToolTip = "Same JSON as Export settings, including paths and screen positions" };
    private readonly Button _export = new() { Content = "Export settings…" };
    private readonly Button _import = new() { Content = "Import settings…" };
    private readonly Button _resetAll = new() { Content = "Reset all settings…", ToolTip = "Restore factory defaults while keeping local folders, displays, clips, and panels" };
    private readonly Button _undo = new() { Content = "Undo import", Visibility = Visibility.Collapsed };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, FontSize = 11, Margin = new Thickness(0, 5, 0, 4) };
    private ShelfSettings? _before;
    private byte[]? _afterImport;

    public SettingsTransferSection(ShelfSettings settings, string root, Action changed, Func<bool> save, Action<string>? copyText = null, Action? prepare = null)
    {
        _settings = settings; _root = root; _changed = changed; _save = save; _copyText = copyText ?? Clipboard.SetText; _prepare = prepare;
        void Actions(params Button[] commands)
        {
            var row = new WrapPanel();
            foreach (var command in commands) row.Children.Add(command);
            Children.Add(row);
        }
        void Note(string label)
        {
            var note = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(2, 6, 0, 4) };
            note.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            Children.Add(note);
        }
        _copy.Tag = "primary";
        System.Windows.Automation.AutomationProperties.SetAcceleratorKey(_copy, "Ctrl+Shift+C");
        System.Windows.Automation.AutomationProperties.SetAcceleratorKey(_paste, "Ctrl+Shift+V");
        void Heading(string label)
        {
            var heading = new TextBlock { Text = label, FontSize = 13, FontWeight = FontWeights.SemiBold, Margin = new Thickness(2, 12, 0, 3) };
            Children.Add(heading);
        }
        Note("Copy settings shares preferences, presets and icons. Full copies and file exports also include folders, monitor positions and site rules. Neither includes clips.");
        Actions(_copy, _copyBackup, _export);
        Heading("Import mode");
        Children.Add(ImportModeSelector);
        _modeHelp.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        Children.Add(_modeHelp);
        void ExplainMode() => _modeHelp.Text = Mode == SnapshotImportMode.Merge
            ? "Apply incoming values. Keep local folders and displays. Add new presets, icons and site rules. Local entries win conflicts."
            : "Replace preferences, presets and icons. A full snapshot also replaces folders, displays and site rules. Portable settings leave these on this PC.";
        ImportModeSelector.SelectionChanged += _ => ExplainMode();
        ExplainMode();
        Actions(_paste, _pasteDefault, _import);
        Note("Ctrl+Shift+C copies portable settings. Ctrl+Shift+V previews changes. Review before applying.");
        Heading("Recovery");
        Actions(_undo, _resetAll);
        _status.SetResourceReference(TextBlock.ForegroundProperty, "Muted"); Children.Add(_status);
        System.Windows.Automation.AutomationProperties.SetLiveSetting(_status, System.Windows.Automation.AutomationLiveSetting.Polite);
        _copy.Click += async (_, _) => await Copy(false);
        _paste.Click += async (_, _) => await PasteFromClipboardOrDialog(promoteDefault: false);
        _pasteDefault.Click += async (_, _) => await PasteFromClipboardOrDialog(promoteDefault: true);
        _copyBackup.Click += async (_, _) => await Copy(true);
        _export.Click += async (_, _) => await Export();
        _import.Click += async (_, _) => await Import();
        _resetAll.Click += (_, _) => ResetAll();
        _undo.Click += (_, _) => UndoLastImport();
    }

    internal Task RunShortcut(bool copy) =>
        !_copy.IsEnabled ? Task.CompletedTask : copy ? Copy(false) : PasteFromClipboardOrDialog(false);

    internal Button UndoButton => _undo;
    internal string StatusText => _status.Text;

    internal bool UndoLastImport()
    {
        if (_before is null) return false;
        _prepare?.Invoke();
        if (_afterImport is not null && !System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(_settings).AsSpan().SequenceEqual(_afterImport))
        {
            _before = null; _afterImport = null; _undo.Visibility = Visibility.Collapsed;
            _status.Text = "Settings changed after import · undo skipped to preserve newer edits";
            return false;
        }
        SettingsBundle.Apply(_before, _settings); _changed();
        var ok = _save();
        _status.Text = ok ? "Previous settings restored and saved" : "Previous settings restored · save failed; changes remain open";
        _before = null; _afterImport = null; _undo.Visibility = Visibility.Collapsed;
        return ok;
    }

    private void Busy(bool value) =>
        ImportModeSelector.IsEnabled = _copy.IsEnabled = _paste.IsEnabled = _pasteDefault.IsEnabled = _copyBackup.IsEnabled = _export.IsEnabled = _import.IsEnabled = _resetAll.IsEnabled = _undo.IsEnabled = !value;

    private async Task Copy(bool fullBackup)
    {
        Busy(true);
        _status.Text = "Preparing settings…";
        try
        {
            _prepare?.Invoke();
            var sequence = NativeClipboard.GetClipboardSequenceNumber();
            var snapshot = SettingsBundle.Clone(_settings);
            var json = await Task.Run(() => Encoding.UTF8.GetString(fullBackup
                ? SettingsBundle.Export(snapshot, _root)
                : SettingsBundle.ExportDefaults(snapshot, _root)));
            if (!IsLoaded || !IsVisible) { _status.Text = ""; return; }
            if (sequence == 0 || NativeClipboard.GetClipboardSequenceNumber() != sequence)
            { _status.Text = "Clipboard changed · click Copy again"; return; }
            try
            {
                _copyText(json);
                _status.Text = fullBackup ? "Full settings backup copied · includes paths, site rules and positions" : "Portable settings copied · zero local paths or positions";
            }
            catch (ExternalException)
            {
                _status.Text = "Clipboard busy · copy the JSON from the dialog or export a file";
                ThemedDialog.ShowText(Window.GetWindow(this),
                    fullBackup ? "Copy full backup · Ctrl+A, Ctrl+C" : "Copy settings · Ctrl+A, Ctrl+C",
                    "Clipboard access was busy. Copy the JSON snapshot below.", json);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { _status.Text = "Could not copy settings · " + ex.Message; }
        finally { Busy(false); }
    }

    private async Task PasteFromClipboardOrDialog(bool promoteDefault)
    {
        string? json = null;
        try { if (Clipboard.ContainsText()) json = Clipboard.GetText(); }
        catch (ExternalException) { }
        if (string.IsNullOrWhiteSpace(json))
        {
            json = ThemedDialog.PromptText(Window.GetWindow(this),
                promoteDefault ? "Paste & set default settings" : "Paste ClipDrop settings",
                "Paste a ClipDrop.SettingsDefaults or ClipDrop.Settings JSON snapshot below.",
                promoteDefault ? "Inspect & set default" : "Inspect & apply");
            if (string.IsNullOrWhiteSpace(json)) return;
        }
        await ApplyCore(() => SettingsBundle.Decode(SnapshotJson.EncodeClipboard(json)), promoteDefault);
    }

    private async Task Export()
    {
        var picker = new Microsoft.Win32.SaveFileDialog { Title = "Export all ClipDrop settings", Filter = "ClipDrop settings (*.clipdrop-settings.json)|*.clipdrop-settings.json", DefaultExt = ".clipdrop-settings.json", FileName = "ClipDrop-settings-" + DateTime.Now.ToString("yyyy-MM-dd-HHmmss"), AddExtension = true, OverwritePrompt = true };
        if (picker.ShowDialog(Window.GetWindow(this)) != true) return;
        Busy(true); _status.Text = "Exporting settings…";
        try
        {
            _prepare?.Invoke();
            var snapshot = SettingsBundle.Clone(_settings);
            var path = picker.FileName;
            await Task.Run(() => SettingsBundle.WriteAtomic(path, SettingsBundle.Export(snapshot, _root)));
            _status.Text = "Settings exported · " + Path.GetFileName(path);
        }
        catch (Exception ex) { _status.Text = "Settings export failed · " + ex.Message; }
        finally { Busy(false); }
    }

    private async Task Import()
    {
        var picker = new Microsoft.Win32.OpenFileDialog { Title = "Import ClipDrop settings", Filter = "ClipDrop settings (*.clipdrop-settings.json;*.json)|*.clipdrop-settings.json;*.json", CheckFileExists = true };
        if (picker.ShowDialog(Window.GetWindow(this)) != true) return;
        await ApplyFromPath(picker.FileName);
    }

    private Task ApplyFromPath(string path) => ApplyCore(() => SettingsBundle.Read(path), promoteDefault: false);

    private byte[] CurrentSettings() => System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(_settings);

    private bool StillCurrent(byte[] reviewed)
    {
        if (!IsLoaded || !IsVisible) { _status.Text = "Import cancelled"; return false; }
        _prepare?.Invoke();
        if (CurrentSettings().AsSpan().SequenceEqual(reviewed)) return true;
        _status.Text = "Settings changed during import · review the snapshot again";
        return false;
    }

    private static ShelfSettings PrepareCandidate(SettingsPackage package, ShelfSettings current, SnapshotImportMode mode, bool promoteDefault)
    {
        var next = SettingsBundle.PlanImport(package, current, mode, reserveDefaultSlot: promoteDefault);
        if (promoteDefault) AppearanceBundle.SaveDefault(next);
        return next;
    }

    private async Task ApplyCore(Func<SettingsPackage> loadPackage, bool promoteDefault)
    {
        Busy(true);
        _status.Text = "Checking settings…";
        try
        {
            _prepare?.Invoke();
            var reviewed = CurrentSettings();
            var previous = SettingsBundle.Clone(_settings);
            var mode = Mode;
            var (package, next) = await Task.Run(() =>
            {
                var imported = loadPackage();
                foreach (var bytes in imported.Icons.Values) IconAssets.ValidatePng(bytes);
                return (imported, PrepareCandidate(imported, previous, mode, promoteDefault));
            });
            if (!StillCurrent(reviewed)) return;
            var portable = SettingsBundle.IsDefaultsFormat(package.Format);
            var scopeNote = portable
                ? "Portable snapshot · local folders, displays and site rules stay unchanged."
                : mode == SnapshotImportMode.Merge
                    ? "Full snapshot · local folders, displays and matching site rules stay unchanged."
                    : "Full snapshot · includes workstation paths, positions and site rules.";
            var routingNote = previous.SiteRoutes.SequenceEqual(next.SiteRoutes)
                ? "" : "\nRouting will pause. Check the folders in Naming & Routing before turning it back on.";
            var presetsAdded = package.Settings.SavedStyles.Count(s =>
                previous.SavedStyles.All(p => p.Id != s.Id) && next.SavedStyles.Any(p => p.Id == s.Id));
            var mergeNote = mode == SnapshotImportMode.Merge
                ? $"\nAdded {presetsAdded} of {package.Settings.SavedStyles.Count} incoming presets. Matching local presets, icons and domains take priority. Up to 20 presets."
                : "";
            var promoteNote = promoteDefault ? "\nAlso saves the resulting visual style as your personal default." : "";
            var changes = SettingsBundle.DescribeChanges(previous, next, portable);
            var diffPreview = changes.Count == 0
                ? "No differences from your current settings."
                : "Changes (" + changes.Count + ")\n" + string.Join("\n", changes.Select(c => $"• {c.Label} · {c.CurrentValue} → {c.IncomingValue}"));
            var summary = $"{scopeNote}{routingNote}{mergeNote}{promoteNote}\n\n" +
                $"Result · {next.Theme} · {next.SavedStyles.Count} presets · {next.PngIcons.Count} custom icons\n\n" +
                $"{diffPreview}\n\nClips stay unchanged. Undo until the next edit or until Settings closes.";
            if (!ThemedDialog.Confirm(Window.GetWindow(this), $"{mode} settings", summary,
                promoteDefault ? $"{mode} & set default" : $"{mode} settings"))
            { _status.Text = "Import cancelled"; return; }
            if (!StillCurrent(reviewed)) return;
            await Task.Run(() => SettingsBundle.InstallIcons(package, _root));
            if (!StillCurrent(reviewed)) return;
            CommitReviewed(previous, next, promoteDefault);
        }
        catch (Exception ex) { _status.Text = "Settings import failed · " + ex.Message; }
        finally { Busy(false); }
    }

    internal bool CommitImportedPackage(SettingsPackage package, bool mergeSavedStyles, bool promoteDefault)
    {
        _prepare?.Invoke();
        try
        {
            var previous = SettingsBundle.Clone(_settings);
            var mode = mergeSavedStyles ? SnapshotImportMode.Merge : SnapshotImportMode.Replace;
            return CommitReviewed(previous, PrepareCandidate(package, previous, mode, promoteDefault), promoteDefault);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _status.Text = "Settings import failed · " + ex.Message;
            return false;
        }
    }

    private bool CommitReviewed(ShelfSettings previous, ShelfSettings next, bool promoteDefault)
    {
        SettingsBundle.Apply(next, _settings);
        _before = previous;
        _undo.Visibility = Visibility.Visible;
        try
        {
            IconAssets.Refresh();
            _changed();
        }
        finally { _afterImport = CurrentSettings(); }
        var saved = _save();
        _status.Text = saved
            ? (promoteDefault ? "Settings applied and saved as personal default" : "Settings applied and saved")
            : "Settings applied · save failed. Changes remain open. Retry with Ctrl+S or undo.";
        return saved;
    }

    private void ResetAll()
    {
        var summary = "Restore factory default preferences across all ClipDrop sections?\n\nYour saved clips, Trash, panels, local watch folders, site rules and monitor layouts are preserved. Undo is available until the next edit or until Settings closes.";
        if (!ThemedDialog.Confirm(Window.GetWindow(this), "Reset all settings", summary, "Reset all")) return;
        _prepare?.Invoke();
        _before = SettingsBundle.Clone(_settings);
        SettingsBundle.ResetAllToDefaults(_settings, preserveMachinePaths: true);
        _changed();
        _afterImport = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(_settings);
        _undo.Visibility = Visibility.Visible;
        _status.Text = _save() ? "All settings reset to factory defaults and saved" : "Settings reset · save failed; changes remain open";
    }
}
