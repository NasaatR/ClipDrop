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
        var actions = new WrapPanel();
        actions.Children.Add(_copy);
        actions.Children.Add(_paste);
        actions.Children.Add(_pasteDefault);
        actions.Children.Add(_copyBackup);
        actions.Children.Add(_export);
        actions.Children.Add(_import);
        actions.Children.Add(_resetAll);
        actions.Children.Add(_undo);
        Children.Add(actions);
        Children.Add(new TextBlock { Text = "All preferences, presets and icons. Clips stay unchanged.", TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 4, 0, 2) });
        var privacy = new TextBlock { Text = "Copy settings shares portable defaults without paths or screen positions. Full backup and file export include them.", TextWrapping = TextWrapping.Wrap, FontSize = 11 };
        privacy.SetResourceReference(TextBlock.ForegroundProperty, "Muted"); Children.Add(privacy);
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
        _copy.IsEnabled = _paste.IsEnabled = _pasteDefault.IsEnabled = _copyBackup.IsEnabled = _export.IsEnabled = _import.IsEnabled = _resetAll.IsEnabled = _undo.IsEnabled = !value;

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
            if (NativeClipboard.GetClipboardSequenceNumber() != sequence)
            { _status.Text = "Clipboard changed · click Copy again"; return; }
            try
            {
                _copyText(json);
                _status.Text = fullBackup ? "Full settings backup copied · includes paths and positions" : "Portable settings copied · zero local paths or positions";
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
        await ApplyEncodedBytes(Encoding.UTF8.GetBytes(json), promoteDefault);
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
            await Task.Run(() => SettingsBundle.WriteAtomic(picker.FileName, SettingsBundle.Export(snapshot, _root)));
            _status.Text = "Settings exported · " + Path.GetFileName(picker.FileName);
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

    private Task ApplyEncodedBytes(byte[] bytes, bool promoteDefault = false)
    {
        if (bytes.Length > SettingsBundle.MaximumBytes)
        {
            _status.Text = "Settings snapshot exceeds 64 MB.";
            return Task.CompletedTask;
        }
        return ApplyCore(() => SettingsBundle.Decode(bytes), promoteDefault);
    }

    private async Task ApplyCore(Func<SettingsPackage> loadPackage, bool promoteDefault)
    {
        Busy(true); _status.Text = "Checking settings…";
        try
        {
            var package = await Task.Run(() =>
            {
                var imported = loadPackage();
                foreach (var bytes in imported.Icons.Values) IconAssets.ValidatePng(bytes);
                return imported;
            });
            if (!IsLoaded) return;
            var isPortableDefaults = SettingsBundle.IsDefaultsFormat(package.Format);
            var scopeNote = isPortableDefaults
                ? "Portable defaults snapshot · preserves your local folders and monitor positions."
                : "Full workstation snapshot · updates folders and screen positions too.";
            var promoteNote = promoteDefault ? "\nAlso saves this visual style as your personal default." : "";
            var changes = SettingsBundle.DescribeChanges(_settings, package.Settings, isPortableDefaults);
            var diffPreview = changes.Count == 0
                ? "No differences from your current settings."
                : "Changes (" + changes.Count + "):\n" + string.Join("\n", changes.Take(8).Select(c => $"• {c.Label}: {c.CurrentValue} → {c.IncomingValue}")) +
                  (changes.Count > 8 ? $"\n• +{changes.Count - 8} more changes" : "");
            var summary =
                $"Apply settings from this {(isPortableDefaults ? "portable defaults snapshot" : "full settings backup")}?\n\n" +
                $"Theme: {package.Settings.Theme} · Saved styles: {package.Settings.SavedStyles.Count} · Custom icons: {package.Icons.Count}\n\n" +
                $"{diffPreview}\n\n" +
                $"{scopeNote}{promoteNote}\nClips remain unchanged. Undo stays available until Settings closes.";
            var hasExistingStyles = _settings.SavedStyles.Count > 0 &&
                !_settings.SavedStyles.Select(s => s.Id).SequenceEqual(package.Settings.SavedStyles.Select(s => s.Id));
            var mergeSavedStyles = isPortableDefaults;
            var optionLabel = hasExistingStyles ? "Keep existing saved styles (merge up to 20 presets)" : null;
            if (!ThemedDialog.Confirm(Window.GetWindow(this),
                promoteDefault ? "Paste & set default" : "Import settings",
                summary,
                promoteDefault ? "Apply & set default" : "Apply settings",
                "Cancel",
                optionLabel,
                ref mergeSavedStyles))
            { _status.Text = "Import cancelled"; return; }
            await Task.Run(() => SettingsBundle.InstallIcons(package, _root));
            if (!IsLoaded) return;
            CommitImportedPackage(package, hasExistingStyles && mergeSavedStyles, promoteDefault);
        }
        catch (Exception ex) { _status.Text = "Settings import failed · " + ex.Message; }
        finally { Busy(false); }
    }

    internal bool CommitImportedPackage(SettingsPackage package, bool mergeSavedStyles, bool promoteDefault)
    {
        _prepare?.Invoke();
        var previous = SettingsBundle.Clone(_settings);
        _before = previous;
        try
        {
            IconAssets.Refresh();
            SettingsBundle.ApplyPackage(package, _settings, mergeSavedStyles: mergeSavedStyles, reserveDefaultSlot: promoteDefault);
            if (promoteDefault) AppearanceBundle.SaveDefault(_settings);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            SettingsBundle.Apply(previous, _settings);
            _before = null;
            _afterImport = null;
            _undo.Visibility = Visibility.Collapsed;
            _status.Text = "Settings import failed · " + ex.Message;
            return false;
        }
        _changed();
        _afterImport = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(_settings);
        _undo.Visibility = Visibility.Visible;
        var saved = _save();
        _status.Text = saved
            ? (promoteDefault ? "Settings applied and saved as personal default" : "Settings applied and saved")
            : "Settings applied · save failed; changes remain open";
        return saved;
    }

    private void ResetAll()
    {
        var summary = "Restore factory default preferences across all ClipDrop sections?\n\nYour saved clips, Trash, panels, local watch folders, and monitor layouts are preserved. Undo stays available until Settings closes.";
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
