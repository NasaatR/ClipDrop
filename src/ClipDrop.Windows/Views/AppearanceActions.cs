using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using ClipDrop.Core;
using ClipDrop.Windows.Services;

namespace ClipDrop.Windows.Views;

public sealed class AppearanceActions : StackPanel
{
    private readonly ShelfSettings _settings;
    private readonly string _root;
    private readonly Action _changed;
    private readonly Func<bool> _save;
    private readonly Action<string> _copyText;
    private readonly Action? _prepare;
    private readonly TextBlock _status = StatusLine();
    private readonly List<Button> _commands = new();
    private readonly List<Button> _undoButtons = new();
    private bool _busy;
    private List<SavedStyle>? _priorStyles;
    private byte[]? _promotedStyles;
    private byte[] Styles() => System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(_settings.SavedStyles);
    private (AppearanceStyle Style, AppearanceLayout Layout)? _before;
    private (AppearanceStyle Style, AppearanceLayout Layout)? _applied;

    public AppearanceActions(ShelfSettings settings, string root, Action changed, Func<bool> save, Action<string>? copyText = null, Action? prepare = null)
    {
        _settings = settings; _root = root; _changed = changed; _save = save; _copyText = copyText ?? Clipboard.SetText; _prepare = prepare;
        AddControls(this, false);
        Children.Add(_status);
    }

    public StackPanel CreatePackLinks()
    {
        var panel = new StackPanel();
        AddControls(panel, true);
        var status = StatusLine();
        status.SetBinding(TextBlock.TextProperty, new Binding(nameof(TextBlock.Text)) { Source = _status });
        panel.Children.Add(status);
        return panel;
    }

    private static TextBlock StatusLine()
    {
        var status = new TextBlock { FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 6) };
        status.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        return status;
    }

    private void AddControls(Panel panel, bool pack)
    {
        var transfer = new WrapPanel();
        panel.Children.Add(transfer);
        Button Add(Panel row, string label, string hint, RoutedEventHandler action)
        {
            var button = new Button { Content = label, ToolTip = hint };
            button.Click += action;
            _commands.Add(button);
            row.Children.Add(button);
            return button;
        }
        Add(transfer, pack ? "Copy pack" : "Copy appearance", "Copy visual settings and all custom icons as a shareable pack", async (_, _) => await Export(false));
        Add(transfer, pack ? "Paste pack" : "Paste appearance", "Apply an appearance pack from the clipboard", async (_, _) => await Import(false));
        Add(transfer, "Export file…", "Save a portable appearance file", async (_, _) => await Export(true));
        Add(transfer, "Import file…", "Apply a portable appearance file", async (_, _) => await Import(true));
        var defaults = new WrapPanel();
        panel.Children.Add(defaults);
        Add(defaults, "Use as my default", "Save this appearance, including icons, as your personal default", (_, _) => SaveDefault());
        Add(defaults, "Paste & set default", "Apply an appearance pack from the clipboard and save it as your personal default", async (_, _) => await Import(false, promoteDefault: true));
        Add(defaults, "Restore my default", "Apply your saved appearance and icons", (_, _) => Reset(false));
        Add(defaults, "Factory appearance", "Restore the built-in appearance", (_, _) => Reset(true));
        var undo = Add(defaults, "Undo appearance change", "Restore your previous appearance", (_, _) => Undo());
        undo.Visibility = Visibility.Collapsed;
        _undoButtons.Add(undo);
    }

    private (AppearanceStyle Style, AppearanceLayout Layout) Snapshot() =>
        (_settings.Snapshot(), AppearanceLayout.Capture(_settings));

    private bool SameAs((AppearanceStyle Style, AppearanceLayout Layout) snapshot) =>
        snapshot.Style.EquivalentTo(_settings) && snapshot.Layout.EquivalentTo(AppearanceLayout.Capture(_settings));

    private void Commit((AppearanceStyle Style, AppearanceLayout Layout) before, string message, List<SavedStyle>? priorStyles = null)
    {
        _priorStyles = priorStyles;
        _promotedStyles = priorStyles is null ? null : Styles();
        _before = before;
        _applied = Snapshot();
        foreach (var undo in _undoButtons) undo.Visibility = Visibility.Visible;
        _changed();
        _status.Text = _save() ? message : "Appearance applied · save failed; changes remain open";
    }

    private void SaveDefault()
    {
        try
        {
            _prepare?.Invoke();
            AppearanceBundle.SaveDefault(_settings);
            _changed();
            _status.Text = _save() ? "Saved as your default appearance" : "Default remains open · save failed";
        }
        catch (InvalidOperationException ex) { _status.Text = ex.Message; }
    }

    private void Reset(bool factory)
    {
        _prepare?.Invoke();
        var before = Snapshot();
        if (factory)
        {
            new AppearanceStyle().CopyTo(_settings);
            AppearanceLayout.Capture(new ShelfSettings()).Apply(_settings);
        }
        else if (!AppearanceBundle.RestoreDefault(_settings))
        {
            _status.Text = "Save an appearance with Use as my default first";
            return;
        }
        Commit(before, factory ? "Factory appearance restored" : "Your default appearance restored");
    }

    private void Undo()
    {
        _prepare?.Invoke();
        if (_before is not { } before || _applied is not { } applied || !SameAs(applied) ||
            (_promotedStyles is not null && !Styles().AsSpan().SequenceEqual(_promotedStyles)))
        {
            foreach (var undo in _undoButtons) undo.Visibility = Visibility.Collapsed;
            _status.Text = "Appearance changed since the last apply";
            return;
        }
        before.Style.CopyTo(_settings); before.Layout.Apply(_settings);
        if (_priorStyles is not null) _settings.SavedStyles = _priorStyles;
        _priorStyles = null; _promotedStyles = null;
        _before = _applied = null;
        foreach (var undo in _undoButtons) undo.Visibility = Visibility.Collapsed;
        _changed();
        _status.Text = _save() ? "Previous appearance restored" : "Previous appearance applied · save failed";
    }

    private const string Filter = "ClipDrop appearance (*.clipdrop-appearance.json)|*.clipdrop-appearance.json";
    private void Busy(bool busy)
    {
        _busy = busy;
        foreach (var command in _commands) command.IsEnabled = !busy;
    }

    private async Task Import(bool file, bool promoteDefault = false)
    {
        if (_busy) return;
        string? path = null;
        if (file)
        {
            var picker = new Microsoft.Win32.OpenFileDialog { Title = "Import ClipDrop appearance", Filter = Filter, CheckFileExists = true };
            if (picker.ShowDialog(Window.GetWindow(this)) != true) return;
            path = picker.FileName;
        }
        Busy(true);
        _status.Text = "Checking appearance pack…";
        try
        {
            _prepare?.Invoke();
            var before = Snapshot();
            var styles = promoteDefault ? Styles() : null;
            var json = path is null ? Clipboard.GetText() : null;
            if (string.IsNullOrWhiteSpace(json) && path is null)
            {
                json = ThemedDialog.PromptText(Window.GetWindow(this),
                    promoteDefault ? "Paste & set default appearance" : "Paste ClipDrop appearance",
                    "Clipboard had no appearance JSON. Paste a ClipDrop.Appearance snapshot below.",
                    promoteDefault ? "Apply & set default" : "Apply appearance");
                if (string.IsNullOrWhiteSpace(json)) { _status.Text = "Import cancelled"; return; }
            }
            var package = await Task.Run(() =>
            {
                var bytes = path is not null
                    ? SettingsBundle.ReadBounded(path, SettingsBundle.MaximumBytes)
                    : SnapshotJson.EncodeClipboard(json!);
                var imported = AppearanceBundle.Decode(bytes);
                foreach (var image in imported.Icons.Values) IconAssets.ValidatePng(image);
                AppearanceBundle.InstallIcons(imported, _root);
                return imported;
            });
            if (!IsLoaded) return;
            _prepare?.Invoke();
            if (!SameAs(before) || (styles is not null && !Styles().AsSpan().SequenceEqual(styles))) { _status.Text = "Appearance changed while importing · paste again to apply"; return; }
            IconAssets.Refresh();
            var priorStyles = promoteDefault ? SettingsBundle.Clone(_settings).SavedStyles : null;
            try
            {
                package.Style.CopyTo(_settings); package.Layout.Apply(_settings);
                if (promoteDefault)
                {
                    AppearanceBundle.SaveDefault(_settings);
                    Commit(before, "Appearance applied and saved as your personal default", priorStyles);
                }
                else
                {
                    Commit(before, "Appearance and icons applied");
                }
            }
            catch
            {
                before.Style.CopyTo(_settings);
                before.Layout.Apply(_settings);
                if (priorStyles is not null) _settings.SavedStyles = priorStyles;
                throw;
            }
        }
        catch (ExternalException) { _status.Text = "Clipboard busy · click Paste again"; }
        catch (Exception ex) when (ex is not OutOfMemoryException) { _status.Text = "Could not import appearance · " + ex.Message; }
        finally { Busy(false); }
    }

    private async Task Export(bool file)
    {
        if (_busy) return;
        string? destination = null;
        if (file)
        {
            var picker = new Microsoft.Win32.SaveFileDialog { Title = "Export ClipDrop appearance", Filter = Filter, DefaultExt = ".clipdrop-appearance.json", FileName = "ClipDrop-appearance-" + DateTime.Now.ToString("yyyy-MM-dd-HHmmss"), AddExtension = true, OverwritePrompt = true };
            if (picker.ShowDialog(Window.GetWindow(this)) != true) return;
            destination = picker.FileName;
        }
        Busy(true);
        _status.Text = "Preparing appearance pack…";
        try
        {
            _prepare?.Invoke();
            var sequence = NativeClipboard.GetClipboardSequenceNumber();
            var snapshot = SettingsBundle.Clone(_settings); var saved = _save();
            var bytes = await Task.Run(() => AppearanceBundle.Export(snapshot, _root, Diagnostics.Version, saved));
            if (destination is not null)
            {
                await Task.Run(() => SettingsBundle.WriteAtomic(destination, bytes));
                _status.Text = "Appearance file exported";
            }
            else
            {
                if (!IsLoaded) return;
                if (sequence == 0 || NativeClipboard.GetClipboardSequenceNumber() != sequence)
                { _status.Text = "Clipboard changed while preparing · click Copy again"; return; }
                var json = Encoding.UTF8.GetString(bytes);
                try
                {
                    _copyText(json);
                    _status.Text = bytes.Length > 400000 ? "Pack copied · export a file for easier sharing" : "Pack copied · use Paste pack in ClipDrop";
                }
                catch (ExternalException)
                {
                    _status.Text = "Clipboard busy · copy the JSON below or export a file";
                    ThemedDialog.ShowText(Window.GetWindow(this), "Copy appearance · Ctrl+A, Ctrl+C",
                        "Clipboard access was busy. Copy the appearance pack JSON below.", json);
                }
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { _status.Text = "Appearance transfer failed · " + ex.Message; }
        finally { Busy(false); }
    }
}
