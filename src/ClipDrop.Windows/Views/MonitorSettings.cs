using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using ClipDrop.Core;
using ClipDrop.Windows.Services;

namespace ClipDrop.Windows.Views;

public sealed class MonitorSettings : StackPanel, IDisposable
{
    private readonly ShelfSettings _settings;
    private readonly DockCoordinator _docks;
    private readonly Action _changed;
    public MonitorSettings(ShelfSettings settings, DockCoordinator docks, Action changed)
    { _settings = settings; _docks = docks; _changed = changed; docks.DisplaysChanged += Refresh; Refresh(); }
    private void Commit() { _changed(); Refresh(); }
    public void RefreshPreferences() => Refresh();
    private void Refresh()
    {
        var focusedName = IsKeyboardFocusWithin && System.Windows.Input.Keyboard.FocusedElement is DependencyObject focused
            ? System.Windows.Automation.AutomationProperties.GetName(focused) : "";
        Children.Clear(); var displays = _docks.Displays;
        void ResetRow(FrameworkElement control, string name, Action reset, bool changed)
        {
            var row = new Grid { Margin = new Thickness(0, 3, 0, 3) }; row.ColumnDefinitions.Add(new ColumnDefinition()); row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(38) });
            row.Children.Add(control);
            var button = ResetButton.Create(name); button.IsEnabled = changed && control.IsEnabled;
            System.Windows.Automation.AutomationProperties.SetName(button, "Reset " + name); button.Click += (_, _) => reset(); Grid.SetColumn(button, 1); row.Children.Add(button); Children.Add(row);
        }
        if (displays.Count == 0) { Children.Add(new TextBlock { Text = "No attached display detected. Use Refresh displays." }); }
        else
        {
            var minX = displays.Min(d => d.Left); var minY = displays.Min(d => d.Top);
            var width = displays.Max(d => d.Left + d.Width) - minX; var height = displays.Max(d => d.Top + d.Height) - minY;
            if (width > 0 && height > 0)
            {
                var scale = Math.Min(400 / width, 100 / height);
                var map = new Canvas { Width = width * scale, Height = height * scale, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 2, 0, 12) };
                foreach (var display in displays)
                {
                    var box = new Border { Width = Math.Max(30, display.Width * scale - 3), Height = Math.Max(24, display.Height * scale - 3), CornerRadius = new CornerRadius(5), BorderThickness = new Thickness(1), ToolTip = display.Label,
                        Child = new TextBlock { Text = display.Label.Split('·')[0].Trim(), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
                    box.SetResourceReference(Border.BackgroundProperty, "Control"); box.SetResourceReference(Border.BorderBrushProperty, "Stroke");
                    Canvas.SetLeft(box, (display.Left - minX) * scale); Canvas.SetTop(box, (display.Top - minY) * scale); map.Children.Add(box);
                }
                Children.Add(map);
            }
            Children.Add(new TextBlock { Text = "Clip panel", Margin = new Thickness(0, 0, 0, 4) });
            var modeValues = new[] { "Single", "All", "Selected" };
            var modeLabels = new[] { "One panel", "Every display", "Selected displays" };
            var currentMode = !_settings.MirrorDocks ? "Single" : _settings.AllDockDisplays ? "All" : "Selected";
            var mode = new SegmentedControl("Clip panel mode", modeValues, modeLabels, currentMode, new[] { "One movable panel", "Duplicate on every display", "Duplicate on selected displays" });
            ResetRow(mode, "Clip panel mode", () => { _settings.MirrorDocks = false; _settings.AllDockDisplays = false; Commit(); }, _settings.MirrorDocks);
            mode.SelectionChanged += value =>
            {
                _settings.MirrorDocks = value != "Single";
                _settings.AllDockDisplays = value == "All";
                if (_settings.AllDockDisplays) foreach (var layout in _settings.Docks) layout.Visible = true;
                Commit();
            };
            Children.Add(new TextBlock { Text = "Main panel on", Margin = new Thickness(0, 8, 0, 4) });
            var home = new ComboBox { ItemsSource = displays, DisplayMemberPath = nameof(DisplayArea.Label), SelectedItem = displays.FirstOrDefault(d => DockPlanning.Same(d.Id, _settings.HomeDisplayId)), MinHeight = 32 };
            System.Windows.Automation.AutomationProperties.SetName(home, "Main dock display"); ResetRow(home, "Main dock display", () => { _settings.HomeDisplayId = (displays.FirstOrDefault(d => d.Primary) ?? displays[0]).Id; var target = _settings.Docks.FirstOrDefault(d => DockPlanning.Same(d.DisplayId, _settings.HomeDisplayId)); if (target is not null) { target.Enabled = true; target.Visible = true; } Commit(); }, !DockPlanning.Same(_settings.HomeDisplayId, (displays.FirstOrDefault(d => d.Primary) ?? displays[0]).Id));
            home.SelectionChanged += (_, _) => {
                if (home.SelectedItem is not DisplayArea selected) return;
                _settings.HomeDisplayId = selected.Id;
                var record = _settings.Docks.FirstOrDefault(d => DockPlanning.Same(d.DisplayId, selected.Id)); if (record is not null) { record.Enabled = true; record.Visible = true; }
                Commit();
            };
            var squareStyle = (Style)Application.Current.FindResource("SquareCheckBoxStyle");
            foreach (var display in displays.Where(_ => _settings.MirrorDocks && !_settings.AllDockDisplays))
            {
                var record = _settings.Docks.FirstOrDefault(d => DockPlanning.Same(d.DisplayId, display.Id)); if (record is null) continue;
                var isHome = DockPlanning.Same(display.Id, _settings.HomeDisplayId);
                var check = new CheckBox { Style = squareStyle, Content = display.Label + $" · {display.Width:N0} × {display.Height:N0}", IsChecked = isHome || record.Enabled, IsEnabled = _settings.MirrorDocks && !isHome, Margin = new Thickness(0, 4, 0, 4) };
                ResetRow(check, display.Label, () => { record.Enabled = false; Commit(); }, record.Enabled && !isHome); check.Click += (_, _) => { record.Enabled = check.IsChecked == true; if (record.Enabled) record.Visible = true; Commit(); };
            }
            var downloads = new CheckBox { Content = "Downloads on every display", IsChecked = _settings.MirrorDownloads, Margin = new Thickness(0, 14, 0, 6), Style = (Style)Application.Current.FindResource("SettingsToggleStyle") };
            System.Windows.Automation.AutomationProperties.SetName(downloads, "Duplicate Downloads on every display"); ResetRow(downloads, "Downloads duplication", () => { _settings.MirrorDownloads = true; Commit(); }, !_settings.MirrorDownloads);
            downloads.Click += (_, _) => { _settings.MirrorDownloads = downloads.IsChecked == true; Commit(); };
            if (!_settings.MirrorDownloads)
            {
                Children.Add(new TextBlock { Text = "Downloads on", Margin = new Thickness(0, 4, 0, 4) });
                var location = new ComboBox { ItemsSource = displays, DisplayMemberPath = nameof(DisplayArea.Label),
                    SelectedItem = displays.FirstOrDefault(d => DockPlanning.Same(d.Id, _settings.DownloadsLayout.DisplayId)), MinHeight = 32 };
                System.Windows.Automation.AutomationProperties.SetName(location, "Downloads display"); ResetRow(location, "Downloads display", () => { location.SelectedItem = displays.FirstOrDefault(d => d.Primary) ?? displays[0]; }, !DockPlanning.Same(_settings.DownloadsLayout.DisplayId, (displays.FirstOrDefault(d => d.Primary) ?? displays[0]).Id));
                location.SelectionChanged += (_, _) => {
                    if (location.SelectedItem is not DisplayArea selected) return;
                    var record = _settings.DownloadsLayouts.FirstOrDefault(l => DockPlanning.Same(l.DisplayId, selected.Id));
                    var single = _settings.DownloadsLayout;
                    single.DisplayId = selected.Id; single.OffsetX = record?.OffsetX; single.OffsetY = record?.OffsetY; single.AnchorX = record?.AnchorX; single.AnchorY = record?.AnchorY; single.Visible = true;
                    Commit();
                };
            }
        }
        var actions = new WrapPanel { Margin = new Thickness(0, 8, 0, 4) }; Children.Add(actions);
        void ActionButton(string label, Action action) { var button = label.StartsWith("Reset ", StringComparison.Ordinal) ? ResetButton.Create(label[6..]) : new Button { Content = label }; button.Click += (_, _) => action(); actions.Children.Add(button); }
        ActionButton("Show all", _docks.ShowAll); ActionButton("Hide all", _docks.HideAll); ActionButton("Refresh displays", _docks.RefreshDisplays);
        ActionButton("Reset positions", () => {
            foreach (var layout in _settings.Docks.Concat(_settings.DownloadsLayouts).Append(_settings.DownloadsLayout)) { layout.OffsetX = null; layout.OffsetY = null; layout.AnchorX = null; layout.AnchorY = null; }
            Commit();
        });
        var hint = new TextBlock { Text = "Drag free space to move a single panel between screens. Duplicated panels share content and keep separate positions on their screens. Downloads duplication is independent and on by default. Ctrl+Alt+Space uses the active app's screen. Disconnected layouts are kept.", TextWrapping = TextWrapping.Wrap, FontSize = 11, Margin = new Thickness(0, 5, 0, 0) };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "Muted"); Children.Add(new Expander { Header = "Display help", Content = hint, Margin = new Thickness(0, 6, 0, 0) });
        var offline = _settings.Docks.Count(d => !displays.Any(s => DockPlanning.Same(s.Id, d.DisplayId)));
        if (offline > 0) Children.Add(new TextBlock { Text = $"{offline} disconnected display layout(s) kept", FontSize = 11, Margin = new Thickness(0, 5, 0, 0) });
        if (!string.IsNullOrEmpty(focusedName)) RestoreFocus(this, focusedName);
    }
    private static bool RestoreFocus(DependencyObject node, string name)
    {
        if (node is UIElement { Focusable: true, IsEnabled: true } element && System.Windows.Automation.AutomationProperties.GetName(node) == name)
        { element.Focus(); return true; }
        foreach (var child in LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>())
            if (RestoreFocus(child, name)) return true;
        return false;
    }
    public void Dispose() => _docks.DisplaysChanged -= Refresh;
}
