using ClipDrop.Windows.Services;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;

namespace ClipDrop.Windows.Views;

public sealed partial class SettingsWindow
{
    private sealed record SearchTarget(string Name, string Section, string Group, FrameworkElement Element, string Keywords, Func<bool>? IsModified = null)
    {
        public string Context => Section + (Group.Length > 0 && Group != Name ? " · " + Group : "") + (IsModified?.Invoke() == true ? " · customized" : "");
        public string SearchText { get; } = string.Join(" ", Name, Section, Group, Keywords);
        public override string ToString() => Name;
    }
    private readonly List<SearchTarget> _searchTargets = new();
    private readonly Dictionary<string, List<SearchTarget>> _pageGroups = new();
    private readonly StackPanel _groupLinks = new();
    private readonly Border _groupRail = new() { Width = 142, Margin = new Thickness(16, 10, 0, 10), Visibility = Visibility.Collapsed };
    private readonly ComboBox _groupPicker = new() { MinHeight = 32, Visibility = Visibility.Collapsed };
    private readonly Dictionary<string, double> _pageOffsets = new();
    private SearchTarget? _activeGroup;
    private List<SearchTarget>? _displayedGroups;
    private bool _pickingGroup;
    private bool _wideNavigation;
    private readonly TextBlock _sectionTitle = new() { FontSize = 19, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    private int _navigationRevision;
    private readonly ComboBox _destination = new() { MinWidth = 108, MinHeight = 32 };
    private readonly TextBox _find = new() { MinHeight = 32, Padding = new Thickness(9, 5, 9, 5), MaxLength = 80 };
    private readonly Button _modifiedChip = new() { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0), Padding = new Thickness(6, 2, 6, 2), MinHeight = 24, MinWidth = 0, FontSize = 10.5, Visibility = Visibility.Collapsed, ToolTip = "Show customized settings" };
    private readonly Button _clearFind = new() { Content = "×", Width = 24, Height = 24, MinHeight = 0, MinWidth = 0, Padding = new Thickness(0), Margin = new Thickness(0, 0, 4, 0), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, FontSize = 12, Visibility = Visibility.Collapsed, ToolTip = "Clear search · Escape" };
    private TextBlock? _findPrompt;
    private readonly ListBox _results = new() { MaxHeight = 320, BorderThickness = new Thickness(0) };
    private Popup _findPopup = null!;
    internal (TextBox Box, Popup Popup, ListBox Results) FindSearchControls => (_find, _findPopup, _results);
    private string _buildingSection = "Appearance", _searchGroup = "";
    private bool _choosingDestination;
    private bool _suppressFindOpenOnFocus;
    private void DismissFindPopup(bool returnFocus)
    {
        _findPopup.IsOpen = false;
        if (!returnFocus) return;
        _suppressFindOpenOnFocus = true;
        try
        {
            _find.Focus();
            _find.CaretIndex = _find.Text.Length;
        }
        finally { _suppressFindOpenOnFocus = false; }
    }
    private void RefreshModifiedBadge()
    {
        if (_findPrompt is null) return;
        var hasQuery = _find.Text.Length > 0;
        var modifiedCount = _searchTargets.Count(t => t.IsModified?.Invoke() == true);
        _clearFind.Visibility = hasQuery ? Visibility.Visible : Visibility.Collapsed;
        _modifiedChip.Visibility = !hasQuery && modifiedCount > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (!hasQuery && modifiedCount > 0)
        {
            _modifiedChip.Content = $"{modifiedCount} modified";
            _findPrompt.Text = "Find settings";
            _find.Padding = new Thickness(9, 5, 78, 5);
        }
        else if (hasQuery)
        {
            _find.Padding = new Thickness(9, 5, 30, 5);
        }
        else
        {
            _findPrompt.Text = "Find settings  Ctrl+F";
            _find.Padding = new Thickness(9, 5, 9, 5);
        }
        _findPrompt.Visibility = hasQuery ? Visibility.Collapsed : Visibility.Visible;
    }
    private static readonly string[] Destinations =
    {
        "Capture", "Naming & Routing", "Hotkeys",
        "Appearance", "Icons", "Dock", "Downloads",
        "Export & Import", "App"
    };

    private void PopulateNavigation(StackPanel nav)
    {
        foreach (var destination in Destinations)
        {
            var category = destination switch
            {
                "Capture" => "Workflow", "Appearance" => "Workspace",
                "Export & Import" => "Data & support", _ => null
            };
            if (category is not null)
            {
                var heading = new TextBlock
                {
                    Text = category, Margin = new Thickness(9, 10, 0, 5),
                    FontSize = 11, FontWeight = FontWeights.SemiBold
                };
                heading.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
                nav.Children.Add(heading);
            }
            nav.Children.Add(_sections[destination].Button);
        }
    }

    private FrameworkElement BuildNavigation(Border sidebar)
    {
        var heading = new Grid { Margin = new Thickness(16, 10, 16, 8) };
        heading.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        heading.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        heading.ColumnDefinitions.Add(new ColumnDefinition());
        heading.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        heading.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(184) });
        _groupRail.Child = new ScrollViewer { Content = _groupLinks, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        _groupPicker.Width = 130;
        _groupPicker.Margin = new Thickness(0, 0, 8, 0);
        AutomationProperties.SetName(_groupPicker, "Settings group");
        _groupPicker.SelectionChanged += (_, _) =>
        {
            var index = _groupPicker.SelectedIndex;
            if (!_pickingGroup && _displayedGroups is { } groups && index >= 0 && index < groups.Count)
                NavigateTo(groups[index], false);
        };
        Grid.SetColumn(_groupPicker, 1); heading.Children.Add(_groupPicker);
        var destinations = new Grid { Margin = new Thickness(0, 0, 10, 0) };
        destinations.Children.Add(_sectionTitle); destinations.Children.Add(_destination); heading.Children.Add(destinations);
        AutomationProperties.SetName(_destination, "Settings destination");
        _destination.SelectionChanged += (_, _) => { if (!_choosingDestination && _destination.SelectedItem is string name) ShowSection(name); };
        var search = new Grid(); Grid.SetColumn(search, 2); heading.Children.Add(search);
        AutomationProperties.SetName(_find, "Find settings"); _find.ToolTip = "Find a setting · Ctrl+F";
        search.Children.Add(_find);
        var prompt = _findPrompt = new TextBlock { Text = "Find settings  Ctrl+F", Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, FontSize = 11, IsHitTestVisible = false };
        prompt.SetResourceReference(TextBlock.ForegroundProperty, "Muted"); search.Children.Add(prompt);
        _modifiedChip.SetResourceReference(Control.BackgroundProperty, "Control");
        _modifiedChip.SetResourceReference(Control.BorderBrushProperty, "ControlStroke");
        _modifiedChip.BorderThickness = new Thickness(1);
        AutomationProperties.SetName(_modifiedChip, "Filter modified settings");
        _modifiedChip.Click += (_, _) => { _find.Focus(); _find.Text = "modified"; _find.CaretIndex = _find.Text.Length; };
        AutomationProperties.SetName(_clearFind, "Clear settings search");
        _clearFind.Click += (_, _) => { _find.Clear(); _findPopup.IsOpen = false; _find.Focus(); };
        search.Children.Add(_modifiedChip);
        search.Children.Add(_clearFind);
        var resultBody = new StackPanel(); resultBody.Children.Add(_results);
        var empty = new TextBlock { Text = "No matching settings", Margin = new Thickness(10, 9, 10, 9), Visibility = Visibility.Collapsed }; empty.SetResourceReference(TextBlock.ForegroundProperty, "Muted"); resultBody.Children.Add(empty);
        var resultFace = new Border { Child = resultBody, Padding = new Thickness(4), CornerRadius = new CornerRadius(7), BorderThickness = new Thickness(1), MinWidth = 300, MaxWidth = 430 };
        resultFace.SetResourceReference(Border.BackgroundProperty, "Raised"); resultFace.SetResourceReference(Border.BorderBrushProperty, "ControlStroke");
        _results.SetResourceReference(Control.BackgroundProperty, "Raised"); _results.SetResourceReference(Control.ForegroundProperty, "Ink");
        var line = new FrameworkElementFactory(typeof(StackPanel)); line.SetValue(MarginProperty, new Thickness(7, 5, 7, 5));
        var label = new FrameworkElementFactory(typeof(TextBlock)); label.SetBinding(TextBlock.TextProperty, new Binding(nameof(SearchTarget.Name))); line.AppendChild(label);
        var context = new FrameworkElementFactory(typeof(TextBlock)); context.SetBinding(TextBlock.TextProperty, new Binding(nameof(SearchTarget.Context))); context.SetValue(TextBlock.FontSizeProperty, 11d); context.SetResourceReference(TextBlock.ForegroundProperty, "Muted"); line.AppendChild(context);
        _results.ItemTemplate = new DataTemplate { VisualTree = line };
        _findPopup = new Popup { Child = resultFace, PlacementTarget = _find, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true, VerticalOffset = 5 };
        search.Children.Add(_findPopup);
        _find.TextChanged += (_, _) => {
            RefreshModifiedBadge();
            var query = _find.Text.Trim();
            var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var filterModified = words.Any(w => w.Equals("modified", StringComparison.OrdinalIgnoreCase) || w.Equals("custom", StringComparison.OrdinalIgnoreCase) || w.Equals("changed", StringComparison.OrdinalIgnoreCase) || w.Equals("изменено", StringComparison.OrdinalIgnoreCase));
            var textWords = filterModified ? words.Where(w => !w.Equals("modified", StringComparison.OrdinalIgnoreCase) && !w.Equals("custom", StringComparison.OrdinalIgnoreCase) && !w.Equals("changed", StringComparison.OrdinalIgnoreCase) && !w.Equals("изменено", StringComparison.OrdinalIgnoreCase)).ToArray() : words;
            var matches = words.Length == 0 ? Array.Empty<SearchTarget>() : _searchTargets
                .Where(t => (!filterModified || t.IsModified?.Invoke() == true) && textWords.All(w => Contains(t.SearchText, w)))
                .OrderByDescending(t => string.Equals(t.Name, query, StringComparison.OrdinalIgnoreCase))
                .ThenByDescending(t => t.Name.StartsWith(query, StringComparison.OrdinalIgnoreCase))
                .ThenByDescending(t => Contains(t.Name, query))
                .ThenByDescending(t => t.IsModified?.Invoke() == true)
                .ThenByDescending(t => t.Section == SelectedSection)
                .Take(16).ToArray();
            _results.ItemsSource = matches; _results.SelectedIndex = matches.Length > 0 ? 0 : -1;
            _results.Visibility = matches.Length > 0 ? Visibility.Visible : Visibility.Collapsed; empty.Visibility = matches.Length > 0 ? Visibility.Collapsed : Visibility.Visible;
            _findPopup.IsOpen = _find.IsKeyboardFocusWithin && words.Length > 0;
            AutomationProperties.SetHelpText(_find, words.Length > 0 && matches.Length == 0 ? "No matching setting" : "Type a name, then press Enter to jump");
        };
        _find.GotKeyboardFocus += (_, _) =>
        {
            if (_suppressFindOpenOnFocus)
            {
                _suppressFindOpenOnFocus = false;
                return;
            }
            if (_find.Text.Trim().Length > 0) _findPopup.IsOpen = true;
        };
        _find.PreviewKeyDown += (_, e) => {
            if (e.Key == Key.Down && _results.Items.Count > 0) { _findPopup.IsOpen = true; _results.Focus(); e.Handled = true; }
            else if (e.Key == Key.Enter) { JumpToResult(); e.Handled = true; }
            else if (e.Key == Key.Escape) { _findPopup.IsOpen = false; _find.Clear(); e.Handled = true; }
        };
        _results.PreviewKeyDown += (_, e) => {
            if (e.Key == Key.Enter) { JumpToResult(); e.Handled = true; }
            else if (e.Key == Key.Up && _results.SelectedIndex <= 0) { _find.Focus(); _find.CaretIndex = _find.Text.Length; e.Handled = true; }
            else if (e.Key == Key.Escape) { DismissFindPopup(returnFocus: true); e.Handled = true; }
        };
        _results.PreviewMouseLeftButtonUp += (_, e) => { if (ItemsControl.ContainerFromElement(_results, e.OriginalSource as DependencyObject) is ListBoxItem item) { _results.SelectedItem = item.DataContext; JumpToResult(); e.Handled = true; } };
        PreviewKeyDown += (_, e) =>
        {
            var key = Shortcuts.Read(e);
            if (!Shortcuts.Control(Keyboard.Modifiers)) return;
            if (key == Key.F) { _find.Focus(); _find.SelectAll(); e.Handled = true; }
            if (key is Key.PageUp or Key.PageDown && !_findPopup.IsOpen &&
                Keyboard.FocusedElement is not TextBoxBase && !_destination.IsDropDownOpen && !_groupPicker.IsDropDownOpen)
            {
                e.Handled = true;
                if (e.IsRepeat) return;
                int index = Array.IndexOf(Destinations, SelectedSection);
                int step = key == Key.PageDown ? 1 : -1;
                ShowSection(Destinations[(index + step + Destinations.Length) % Destinations.Length]);
                if (_wideNavigation) _sections[SelectedSection].Button.Focus();
                else _destination.Focus();
            }
        };
        void FitNavigation()
        {
            _wideNavigation = ActualWidth >= 756;
            var stacked = ActualWidth < 590;
            Grid.SetRow(_groupPicker, stacked ? 1 : 0);
            Grid.SetColumn(_groupPicker, stacked ? 0 : 1);
            _groupPicker.Width = stacked ? double.NaN : 150;
            _groupPicker.Margin = stacked ? new Thickness(0, 4, 10, 0) : new Thickness(0, 0, 8, 0);
            sidebar.Visibility = _wideNavigation ? Visibility.Visible : Visibility.Collapsed;
            _sectionTitle.Visibility = _wideNavigation ? Visibility.Visible : Visibility.Collapsed;
            _destination.Visibility = _wideNavigation ? Visibility.Collapsed : Visibility.Visible;
            _choosingDestination = true;
            _destination.ItemsSource ??= Destinations;
            _destination.SelectedItem = SelectedSection;
            _choosingDestination = false;
            ShowGroupNavigation();
        }
        SizeChanged += (_, _) => { _findPopup.IsOpen = false; FitNavigation(); }; Loaded += (_, _) => FitNavigation();
        LocationChanged += (_, _) => _findPopup.IsOpen = false;
        Deactivated += (_, _) => _findPopup.IsOpen = false;
        return heading;
    }
    private void SearchSection(string name) { _buildingSection = _aliases.GetValueOrDefault(name, name); _searchGroup = ""; }
    private static bool Contains(string text, string value) => text.Contains(value, StringComparison.OrdinalIgnoreCase);
    private void RegisterSearch(string name, FrameworkElement element, string keywords = "", Func<bool>? isModified = null)
    {
        if (!string.IsNullOrWhiteSpace(name))
            _searchTargets.Add(new(name, _buildingSection, _searchGroup, element, keywords + " " + SearchKeywords(name) + " " + SearchKeywords(_searchGroup), isModified));
    }

    private static string SearchKeywords(string name) => name switch
    {
        "Dock icon corners" or "Downloads icon corners" or "Artwork corners" or "Tray corners" => "radius corner round tile image thumbnail corners радиус скругление закругление углы иконки подложка картинка",
        "Sensitivity" => "shake sensitivity distance амплитуда чувствительность движение жест",
        "Colors" or "App theme" or "Shared background" or "Accent" => "theme color palette custom HEX цвет фон тема палитра",
        "Panel size" or "Dock size" or "Downloads button size" or "Downloads size" or "Match Downloads to dock size"
            => "icon button scale link same size размер иконка одинаковый масштаб",
        "Dock layout" or "Expand clips" => "side direction left right направление слева справа",
        "Displays" => "screens monitors mirror duplication position монитор экран дублировать положение",
        "Idle behavior" or "Idle visibility" or "Opacity" or "Inactive visibility" => "transparency fade alpha прозрачность затухание неактивные",
        "Hover feedback" or "Motion" => "animation speed zoom motion наведение анимация скорость",
        "Shake gesture" or "Shake to show" => "shake gesture mouse trigger показать мышь встряхнуть жест",
        "ShareX" or "Receive ShareX screenshots" or "Save screenshots to" => "screenshot capture inbox скриншот снимок скриншоты куда сохранять",
        "Presets and sharing" or "Preset" or "Save as" => "copy style presets export оформление пресеты стиль копировать сохранить",
        "Clipboard and drops" or "Auto-save clipboard" => "capture history буфер обмена история автосохранение",
        "App" or "Window and startup" => "tray startup launch трей запуск окно поверх окон",
        "List layout" => "downloads rows list width height список загрузок ширина строки размеры",
        "Source" => "browser chrome folder источник папка хром загрузки",
        "Icons" or "Icon gallery" => "change replace png image artwork emoji иконки значки эмодзи картинка заменить",
        "Paste image" => "paste image icon clipboard скопировать вставить картинку из буфера",
        "Icon packs" => "copy paste import export appearance settings defaults pack иконки оформление пак набор копировать вставить",
        "Library" => "history text font библиотека история шрифт",
        "Settings snapshot" or "Full library backup" => "backup restore snapshot settings export import бэкап резерв копия снимок импорт экспорт",
        "Site rules" => "routing site folder domain template destination имя шаблон домен папка правила",
        "Global hotkeys" or "Library shortcuts" or "Settings shortcuts" => "hotkey shortcut keyboard горячие клавиши сочетания раскладка",
        _ => ""
    };

    private void RegisterGroup(string name, FrameworkElement heading)
    {
        if (!_pageGroups.TryGetValue(_buildingSection, out var groups))
            _pageGroups.Add(_buildingSection, groups = new());
        var target = new SearchTarget(name, _buildingSection, name, heading, SearchKeywords(name));
        groups.Add(target);
        _searchTargets.Add(target);
    }

    private Button JumpButton(string label, string section, string group)
    {
        var button = new Button { Content = label };
        button.Click += (_, _) => ShowGroup(section, group);
        return button;
    }

    private void ShowGroup(string section, string name)
    {
        var target = _pageGroups.GetValueOrDefault(section)?.FirstOrDefault(g => g.Name == name);
        if (target is not null) NavigateTo(target, false);
        else ShowSection(section);
    }

    private void ShowGroupNavigation()
    {
        var hasGroups = _pageGroups.TryGetValue(SelectedSection, out var groups) && groups.Count > 1;
        var hasRoomForGroups = ActualWidth >= 1040;
        _groupRail.Visibility = hasGroups && hasRoomForGroups ? Visibility.Visible : Visibility.Collapsed;
        _groupPicker.Visibility = hasGroups && !hasRoomForGroups ? Visibility.Visible : Visibility.Collapsed;
        if (!hasGroups || ReferenceEquals(_displayedGroups, groups)) return;
        _displayedGroups = groups;
        _activeGroup = null;
        _pickingGroup = true;
        _groupPicker.ItemsSource = groups!.Select(group => group.Name).ToArray();
        _pickingGroup = false;
        _groupLinks.Children.Clear();
        foreach (var target in groups!)
        {
            var button = new Button
            {
                Tag = target, Background = System.Windows.Media.Brushes.Transparent,
                BorderThickness = new Thickness(0), Margin = new Thickness(0, 0, 4, 3),
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(8, 4, 6, 4), MinHeight = 30
            };
            // The normal button template centers its content. TextBlock fills the available width here.
            button.Content = new TextBlock { Text = target.Name, Width = 108, TextWrapping = TextWrapping.Wrap };
            AutomationProperties.SetName(button, target.Name);
            button.Click += (_, _) => NavigateTo(target, false);
            _groupLinks.Children.Add(button);
        }
        SelectGroup(groups[0]);
    }

    private void SelectGroup(SearchTarget? group)
    {
        if (group is null || group == _activeGroup || group.Section != SelectedSection ||
            _displayedGroups is not { } groups) return;
        var index = groups.IndexOf(group);
        if (index < 0) return;
        _activeGroup = group;
        _pickingGroup = true;
        try { _groupPicker.SelectedIndex = index; }
        finally { _pickingGroup = false; }
        foreach (Button button in _groupLinks.Children)
        {
            var active = Equals(button.Tag, group);
            if (active) button.SetResourceReference(Control.BackgroundProperty, "Selected");
            else button.Background = System.Windows.Media.Brushes.Transparent;
            button.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
            AutomationProperties.SetItemStatus(button, active ? "Current group" : "");
        }
    }

    private void TrackVisibleGroup()
    {
        if (_groupPicker.Visibility != Visibility.Visible && _groupRail.Visibility != Visibility.Visible) return;
        if (!_pageGroups.TryGetValue(SelectedSection, out var groups) || groups.Count < 2) return;
        var current = groups[0];
        foreach (var group in groups)
        {
            if (!group.Element.IsVisible || !group.Element.IsArrangeValid) return;
            var y = group.Element.TranslatePoint(new Point(), _panel).Y;
            if (y > _scroll.VerticalOffset + 12) break;
            current = group;
        }
        if (_scroll.ScrollableHeight > 0 && _scroll.VerticalOffset >= _scroll.ScrollableHeight - 1)
            current = groups[^1];
        SelectGroup(current);
    }

    private void JumpToResult()
    {
        if (_results.SelectedItem is SearchTarget target) NavigateTo(target, true);
    }

    private void NavigateTo(SearchTarget target, bool focus)
    {
        _findPopup.IsOpen = false;
        ShowSection(target.Section);
        var group = _pageGroups.GetValueOrDefault(target.Section)?.FirstOrDefault(g => g.Name == target.Group);
        var revision = ++_navigationRevision;
        SelectGroup(group);
        DependencyObject? ancestor = target.Element;
        while (ancestor is not null)
        {
            if (ancestor is Expander expander) expander.IsExpanded = true;
            ancestor = LogicalTreeHelper.GetParent(ancestor);
        }
        Dispatcher.BeginInvoke(() =>
        {
            if (revision != _navigationRevision || SelectedSection != target.Section) return;
            var element = target.Element.IsVisible ? target.Element : group?.Element;
            if (element is null) return;
            if (element.IsDescendantOf(_panel))
                _scroll.ScrollToVerticalOffset(Math.Max(0, element.TransformToAncestor(_panel).Transform(new Point()).Y - 8));
            if (focus && element is not TextBlock && !element.Focus())
                element.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
            else if (focus && element is TextBlock) _scroll.Focus();
        }, DispatcherPriority.Loaded);
    }

    private void SyncDestination(string name)
    {
        _choosingDestination = true;
        _destination.SelectedItem = name;
        _sectionTitle.Text = name;
        _choosingDestination = false;
        if (_findPopup is not null) _findPopup.IsOpen = false;
        ShowGroupNavigation();
    }
}
