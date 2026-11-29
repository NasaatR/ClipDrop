using System;
using System.IO;
using System.Text;
using System.Runtime.InteropServices;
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
    private readonly Button _copy = new() { Content = "Copy settings", ToolTip = "Copy settings for sharing defaults without folder paths and display coordinates" };
    private readonly Button _copyBackup = new() { Content = "Copy full backup", ToolTip = "Same JSON as Export settings, including paths and screen positions" };
    private readonly Button _export = new() { Content = "Export settings…" };
    private readonly Button _import = new() { Content = "Import settings…" };
    private readonly Button _undo = new() { Content = "Undo import", Visibility = Visibility.Collapsed };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, FontSize = 11, Margin = new Thickness(0, 5, 0, 4) };
    private ShelfSettings? _before;
    private byte[]? _afterImport;
    public SettingsTransferSection(ShelfSettings settings, string root, Action changed, Func<bool> save, Action<string>? copyText = null, Action? prepare = null)
    {
        _settings = settings; _root = root; _changed = changed; _save = save; _copyText = copyText ?? Clipboard.SetText; _prepare = prepare;
        var actions = new WrapPanel(); actions.Children.Add(_copy); actions.Children.Add(_copyBackup); actions.Children.Add(_export); actions.Children.Add(_import); actions.Children.Add(_undo); Children.Add(actions);
        Children.Add(new TextBlock { Text = "All preferences, presets and icons. Clips stay unchanged.", TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 4, 0, 2) });
        var privacy = new TextBlock { Text = "Full backup and file export include folder paths and screen positions.", TextWrapping = TextWrapping.Wrap, FontSize = 11 };
        privacy.SetResourceReference(TextBlock.ForegroundProperty, "Muted"); Children.Add(privacy);
        _status.SetResourceReference(TextBlock.ForegroundProperty, "Muted"); Children.Add(_status);
        System.Windows.Automation.AutomationProperties.SetLiveSetting(_status, System.Windows.Automation.AutomationLiveSetting.Polite);
        _copy.Click += async (_, _) => await Copy(false);
        _copyBackup.Click += async (_, _) => await Copy(true);
        _export.Click += async (_, _) => await Export();
        _import.Click += async (_, _) => await Import();
        _undo.Click += (_, _) => {
            if (_before is null) return;
            _prepare?.Invoke();
            if (_afterImport is not null && !System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(_settings).AsSpan().SequenceEqual(_afterImport))
            {
                _before = null; _afterImport = null; _undo.Visibility = Visibility.Collapsed;
                _status.Text = "Settings changed after import · undo skipped to preserve newer edits";
                return;
            }
            SettingsBundle.Apply(_before, _settings); _changed();
            _status.Text = _save() ? "Previous settings restored and saved" : "Previous settings restored · save failed; changes remain open";
            _before = null; _afterImport = null; _undo.Visibility = Visibility.Collapsed;
        };
    }
    private void Busy(bool value) => _copy.IsEnabled = _copyBackup.IsEnabled = _export.IsEnabled = _import.IsEnabled = _undo.IsEnabled = !value;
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
            _copyText(json);
            _status.Text = fullBackup ? "Full settings backup copied · includes paths and positions" : "Settings copied · paste into chat to share these defaults";
        }
        catch (ExternalException) { _status.Text = "Clipboard busy · retry Copy"; }
        catch (Exception ex) when (ex is not OutOfMemoryException) { _status.Text = "Could not copy settings · " + ex.Message; }
        finally { Busy(false); }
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
        var picker = new Microsoft.Win32.OpenFileDialog { Title = "Import ClipDrop settings", Filter = "ClipDrop settings (*.clipdrop-settings.json)|*.clipdrop-settings.json", CheckFileExists = true };
        if (picker.ShowDialog(Window.GetWindow(this)) != true) return;
        Busy(true); _status.Text = "Checking settings…";
        try
        {
            var package = await Task.Run(() => {
                var imported = SettingsBundle.Read(picker.FileName);
                foreach (var bytes in imported.Icons.Values) IconAssets.ValidatePng(bytes);
                return imported;
            });
            if (!IsLoaded) return;
            var summary = $"Apply all preferences from this file?\n\nTheme: {package.Settings.Theme}\nSaved styles: {package.Settings.SavedStyles.Count}\nCustom icons: {package.Icons.Count}\nClipboard auto-save: {(package.Settings.AutoSaveClipboard ? "on" : "off")}\nShareX: {(package.Settings.ShareXEnabled ? "on" : "off")}\n\nIncludes folders and screen positions. Clips remain unchanged. Undo import stays available here until Settings closes.";
            if (MessageBox.Show(Window.GetWindow(this), summary, "Import settings", MessageBoxButton.OKCancel, MessageBoxImage.Information) != MessageBoxResult.OK)
            { _status.Text = "Import cancelled"; return; }
            await Task.Run(() => SettingsBundle.InstallIcons(package, _root));
            if (!IsLoaded) return;
            _prepare?.Invoke();
            _before = SettingsBundle.Clone(_settings);
            IconAssets.Refresh();
            SettingsBundle.Apply(package.Settings, _settings); _changed();
            _afterImport = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(_settings);
            _undo.Visibility = Visibility.Visible;
            _status.Text = _save() ? "Settings imported and saved" : "Settings applied · save failed; changes remain open";
        }
        catch (Exception ex) { _status.Text = "Settings import failed · " + ex.Message; }
        finally { Busy(false); }
    }
}
