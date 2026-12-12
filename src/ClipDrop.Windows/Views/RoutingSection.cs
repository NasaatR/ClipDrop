using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using ClipDrop.Core;
using ClipDrop.Windows.Services;

namespace ClipDrop.Windows.Views;

internal sealed class RoutingSection : StackPanel
{
    private readonly ShelfSettings _settings;
    private readonly Action _changed;
    private readonly Func<bool> _save;
    private readonly DockCoordinator? _docks;
    private readonly StackPanel _list = new();
    private readonly CheckBox _enabled = new() { Content = "Copy new Chrome image downloads", MinHeight = 28 };
    private readonly CheckBox _subs = new() { Content = "Include subdomains", MinHeight = 26 };
    private readonly TextBox _domain = new() { MaxLength = 512 };
    private readonly TextBox _folder = new() { MaxLength = 4096 };
    private readonly TextBox _pattern = new() { MaxLength = SiteRouting.MaximumTemplate, Text = SiteRouting.DefaultTemplate };
    private readonly Button _apply = new() { Content = "Add rule", Tag = "primary" };
    private readonly Button _remove = new() { Content = "Remove rule", Visibility = Visibility.Collapsed };
    private readonly TextBlock _preview = Note("");
    private readonly TextBlock _notice = Note("");
    private readonly TextBlock _monitor = Note("");
    private SiteRoute? _editing;
    private bool _busy;
    private int _revision;

    private static TextBlock Note(string text)
    {
        var note = new TextBlock { Text = text, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 5) };
        note.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        return note;
    }

    public RoutingSection(ShelfSettings settings, Action changed, Func<bool> save, DockCoordinator? docks = null)
    {
        _settings = settings; _changed = changed; _save = save; _docks = docks;
        Children.Add(_enabled);
        Children.Add(Note("In Chrome, enable “Share site names for routing”. Add a rule here and turn on copying. Originals stay in place. The most specific domain wins."));
        Children.Add(_monitor);
        Children.Add(_list);
        Children.Add(new TextBlock { Text = "Image rule", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 12, 0, 4) });

        void Label(string text, TextBox field)
        {
            Children.Add(Note(text));
            AutomationProperties.SetName(field, text);
            field.MinHeight = 30;
            field.TextChanged += (_, _) => { _revision++; PreviewName(); };
        }

        Label("Site domain · example.com", _domain);
        Children.Add(_domain);
        Children.Add(_subs);
        Label("Copy to an existing local folder", _folder);
        var row = new DockPanel();
        var browse = new Button { Content = "Browse…", MinHeight = 30, Margin = new Thickness(6, 0, 0, 0) };
        DockPanel.SetDock(browse, Dock.Right); row.Children.Add(browse); row.Children.Add(_folder); Children.Add(row);
        browse.Click += (_, _) =>
        {
            var picker = new Microsoft.Win32.OpenFolderDialog { Title = "Choose the destination for image copies", Multiselect = false };
            if (picker.ShowDialog(Window.GetWindow(this)) == true) _folder.Text = picker.FolderName;
        };
        Label("Filename template · extension added automatically", _pattern);
        Children.Add(_pattern);
        Children.Add(Note("{name}   {domain}   {date}   {time}   {format}     ·     UTC completion time"));
        Children.Add(_preview);
        var actions = new WrapPanel();
        var clear = new Button { Content = "Clear editor", ToolTip = "Discard this draft. Saved rules stay in place." };
        foreach (var button in new[] { _apply, clear, _remove })
        {
            button.MinHeight = 30;
            button.Margin = new Thickness(0, 4, 6, 4);
            actions.Children.Add(button);
        }
        Children.Add(actions);
        Children.Add(_notice);
        AutomationProperties.SetLiveSetting(_notice, AutomationLiveSetting.Polite);
        AutomationProperties.SetLiveSetting(_monitor, AutomationLiveSetting.Polite);
        _apply.Click += async (_, _) => await AddOrUpdate();
        _remove.Click += (_, _) =>
        {
            var next = _settings.SiteRoutes.ToList();
            if (_editing == null || !next.Remove(_editing)) { _notice.Text = "Rules changed. Select the rule again."; return; }
            if (!Commit(next, next.Count > 0 && _settings.RoutingSinceUtc.HasValue)) return;
            _editing = null;
            _apply.Content = "Add rule"; _remove.Visibility = Visibility.Collapsed;
            _notice.Text = "Rule removed. Add it again to restore it. Existing copies stay in place.";
        };
        clear.Click += (_, _) => Edit(null);
        _enabled.Click += (_, _) =>
        {
            if (Commit(_settings.SiteRoutes, _enabled.IsChecked == true))
                _notice.Text = _enabled.IsChecked == true ? "Copying is on for new images." : "Copying is off.";
        };
        _subs.Click += (_, _) => _revision++;
        Loaded += (_, _) =>
        {
            if (_docks != null) _docks.RoutingChanged += UpdateStatus;
            UpdateStatus();
        };
        Unloaded += (_, _) => { if (_docks != null) _docks.RoutingChanged -= UpdateStatus; };
        Sync(); PreviewName();
    }

    private void PreviewName()
    {
        try
        {
            var domain = string.IsNullOrWhiteSpace(_domain.Text) ? "example.com" : SiteRouting.NormalizeDomain(_domain.Text);
            _preview.Text = "Preview    " + SiteRouting.FileName(_pattern.Text, domain, "Ref_01.webp", DateTimeOffset.UtcNow);
        }
        catch (InvalidDataException ex) { _preview.Text = ex.Message; }
    }

    private void UpdateStatus()
    {
        var last = _docks?.RoutingStatus;
        _monitor.Text = _settings.SiteRoutes.Count == 0 ? "No rules yet" :
            _settings.RoutingSinceUtc == null ? "Paused · saved rules " + _settings.SiteRoutes.Count :
            string.IsNullOrWhiteSpace(last) ? "Ready · waiting for a matching Chrome download" : last;
    }

    public void Sync()
    {
        _revision++;
        _enabled.IsChecked = _settings.RoutingSinceUtc != null;
        _enabled.IsEnabled = _settings.SiteRoutes.Count > 0;
        UpdateStatus();
        _list.Children.Clear();
        foreach (var rule in _settings.SiteRoutes.OrderBy(r => r.Domain, StringComparer.Ordinal))
        {
            var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
            var edit = new Button { Content = "Edit", MinHeight = 30, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) };
            AutomationProperties.SetName(edit, "Edit rule for " + rule.Domain);
            edit.Click += (_, _) => Edit(rule);
            DockPanel.SetDock(edit, Dock.Right); row.Children.Add(edit);
            var info = new StackPanel();
            var heading = new WrapPanel();
            heading.Children.Add(new ClipBadge { Label = "Folder", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
            heading.Children.Add(new TextBlock { Text = rule.Domain + (rule.IncludeSubdomains ? " + subdomains" : ""),
                TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
            info.Children.Add(heading);
            info.Children.Add(Note(rule.Folder + "   ·   " + rule.Template));
            row.Children.Add(info);
            _list.Children.Add(row);
        }
    }

    private void Edit(SiteRoute? rule)
    {
        _revision++;
        _editing = rule;
        _domain.Text = rule?.Domain ?? "";
        _folder.Text = rule?.Folder ?? "";
        _pattern.Text = rule?.Template ?? SiteRouting.DefaultTemplate;
        _subs.IsChecked = rule?.IncludeSubdomains ?? false;
        _apply.Content = rule == null ? "Add rule" : "Update rule";
        _remove.Visibility = rule == null ? Visibility.Collapsed : Visibility.Visible;
        _notice.Text = "";
        _domain.Focus();
    }

    private async Task AddOrUpdate()
    {
        if (_busy) return;
        _busy = true; _apply.IsEnabled = false;
        var revision = _revision;
        try
        {
            var route = new SiteRoute(SiteRouting.NormalizeDomain(_domain.Text), _folder.Text.Trim(), _pattern.Text, _subs.IsChecked == true);
            var next = _settings.SiteRoutes.ToList();
            if (_editing is null) next.Add(route);
            else if (next.IndexOf(_editing) is var index && index >= 0) next[index] = route;
            else { _notice.Text = "Rules changed. Select the rule again."; return; }
            SiteRouting.Validate(next);
            await Task.Run(() => RouteCopies.CheckFolder(route.Folder));
            if (revision != _revision || !IsLoaded) return;
            if (!Commit(next, _settings.RoutingSinceUtc.HasValue)) return;
            Edit(null);
            _notice.Text = _settings.RoutingSinceUtc.HasValue ? "Rule saved for new images." : "Rule saved. Turn on copying to start.";
        }
        catch (InvalidDataException ex) { if (revision == _revision) _notice.Text = ex.Message; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        { if (revision == _revision) _notice.Text = "Choose an accessible local folder."; }
        finally { _busy = false; _apply.IsEnabled = true; }
    }

    private bool Commit(List<SiteRoute> rules, bool armed)
    {
        var old = _settings.SiteRoutes;
        var previous = _settings.RoutingSinceUtc;
        _settings.SiteRoutes = rules;
        _settings.RoutingSinceUtc = armed ? DateTimeOffset.UtcNow : null;
        _changed();
        if (_save()) { Sync(); return true; }
        _settings.SiteRoutes = old;
        // A failed pause stays paused for this session. A failed edit never
        // arms a new path and keeps the editor contents available for retry.
        _settings.RoutingSinceUtc = armed ? previous : null;
        _changed();
        Sync();
        _notice.Text = "Save failed. Your draft is still here. Retry before closing.";
        return false;
    }
}

