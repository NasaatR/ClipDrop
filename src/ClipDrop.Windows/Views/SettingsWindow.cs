using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Linq.Expressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ClipDrop.Core;
using ClipDrop.Windows.Services;

namespace ClipDrop.Windows.Views;

public sealed partial class SettingsWindow : Window
{
    private sealed record Preset(string Label, AppearanceStyle? Style = null, string? SavedId = null, AppearanceLayout? Layout = null)
    { public override string ToString() => Label; }
    private readonly ShelfSettings _settings;
    private readonly string _navigationPath;
    private readonly Action _changed;
    private readonly List<Action> _syncControls = new();
    private readonly StackPanel _panel = new() { Margin = new Thickness(12, 0, 12, 12) };
    private readonly ComboBox _presets = new();
    private readonly TextBox _presetName = new() { MaxLength = 40, ToolTip = "Name for your saved style" };
    private readonly Button _deleteStyle = new() { Content = "Delete", ToolTip = "Delete the selected saved style" };
    private readonly TextBlock _notice = new() { FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 5, 0, 0) };
    private bool _sync;
    private readonly CheckBox _showPreview = new() { Content = "Live preview", IsChecked = true, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 2, 12, 2) };
    private bool _previewIdle;
    private bool _previewCompact = true;
    private readonly Viewbox _dockPreviewBox = new() { StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Center };
    private Action _syncDownloadSource = () => { };
    private Action _syncPanelSizes = () => { };
    private StackPanel _section = null!;
    private readonly Dictionary<string, (Border Frame, Button Button)> _sections = new();
    private readonly ScrollViewer _scroll;
    public string SelectedSection { get; private set; } = "";
    private readonly List<ColorFieldControl> _colors = new();
    private readonly List<NumberField> _numbers = new();
    private readonly Dictionary<string, string> _aliases = new(StringComparer.OrdinalIgnoreCase) { ["Style"] = "Appearance", ["Library"] = "Appearance", ["Screens"] = "Dock", ["ShareX"] = "Capture",
        ["Backups"] = "Export & Import", ["Snapshot"] = "Export & Import", ["Routing"] = "Naming & Routing" };
    private readonly Dictionary<StackPanel, StackPanel> _help = new();
    private readonly Border _appearancePreview = new();
    private SettingsTransferSection? _transfer;
    private IconSettingsEditor? _iconEditor;
    private readonly Border _librarySample = new();
    private readonly TextBlock _libraryText = new();
    private readonly Border _libraryCard = new();
    private readonly Border _downloadsColorSample = new();
    private readonly Border _downloadsButtonSample = new();
    private readonly AppIcon _downloadsSampleGlyph = new() { Kind = "Downloads" };
    private Action _syncColorScope = () => { };
    private readonly Func<bool> _saveShortcut;
    internal bool SaveFromShortcut() => _saveShortcut();
    private Func<string> _diagnosticReport = () => "";
    internal string DiagnosticReport() => _diagnosticReport();
    internal bool ExportDiagnosticsTo(string path)
    {
        try
        {
            SettingsBundle.WriteAtomic(path, System.Text.Encoding.UTF8.GetBytes(_diagnosticReport()));
            _notice.Text = "Diagnostics exported · " + System.IO.Path.GetFileName(path);
            return true;
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            _notice.Text = "Diagnostics export failed · " + ex.Message;
            return false;
        }
    }
    private readonly Action<string>? _copyPreferenceText;
    private readonly List<FrameworkElement> _fieldBoxes = new();
    public DockStrip Preview { get; } = new() { FitCompactPreview = true };
    public DownloadsPreview DownloadPreview { get; } = new() { Visibility = Visibility.Collapsed };

    public SettingsWindow(ShelfSettings settings, Action changed, Func<bool> save, Func<string> report, string dataRoot, DockCoordinator? docks = null, Func<byte[]>? captureBackup = null, Action<string>? copyPreferenceText = null, ShelfSession? backupSession = null, DesktopIntegration? desktop = null)
    {
        _navigationPath = System.IO.Path.Combine(dataRoot, "settings-ui.json");
        _settings = settings;
        _copyPreferenceText = copyPreferenceText;
        _changed = () =>
        {
            changed();
            Topmost = settings.AlwaysOnTop;
            DwmWindowChrome.Apply(this);
            RefreshPreviews();
            foreach (var color in _colors) color.Sync();
            _syncColorScope();
            _syncDownloadSource();
            _syncPanelSizes();
            RefreshModifiedBadge();
        };
        _section = _panel;
        Topmost = settings.AlwaysOnTop; Title = "ClipDrop settings"; Width = 884; Height = 740; MinWidth = 500; MinHeight = 460;
        SetResourceReference(BackgroundProperty, "Surface");
        SetResourceReference(ForegroundProperty, "Ink");
        DwmWindowChrome.Attach(this);
        _saveShortcut = () =>
        {
            FlushColors();
            var ok = save();
            _notice.Text = ok ? "Settings saved" : "Save failed · copy diagnostics";
            return ok;
        };
        PreviewKeyDown += async (_, e) =>
        {
            var key = Shortcuts.Read(e);
            var modifiers = System.Windows.Input.Keyboard.Modifiers;
            if (key == System.Windows.Input.Key.S && Shortcuts.Control(modifiers))
            {
                e.Handled = true;
                if (!e.IsRepeat) SaveFromShortcut();
            }
            else if (Shortcuts.Control(modifiers, shift: true) && key is System.Windows.Input.Key.C or System.Windows.Input.Key.V &&
                _transfer is { } transfer && System.Windows.Input.Keyboard.FocusedElement is not System.Windows.Controls.Primitives.TextBoxBase)
            {
                e.Handled = true;
                if (e.IsRepeat) return;
                _findPopup.IsOpen = false;
                ShowSection("Backups");
                transfer.BringIntoView();
                await transfer.RunShortcut(key == System.Windows.Input.Key.C);
            }
            else if (key == System.Windows.Input.Key.Escape && _findPopup.IsOpen)
            {
                DismissFindPopup(returnFocus: _results.IsKeyboardFocusWithin);
                e.Handled = true;
            }
        };
        var buttons = new Style(typeof(Button), (Style)Application.Current.FindResource(typeof(Button)));
        buttons.Setters.Add(new Setter(Control.BackgroundProperty, new DynamicResourceExtension("Control")));
        buttons.Setters.Add(new Setter(Control.BorderBrushProperty, new DynamicResourceExtension("Stroke")));
        buttons.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(1)));
        buttons.Setters.Add(new Setter(Control.FocusVisualStyleProperty, null));
        buttons.Setters.Add(new Setter(Control.FontSizeProperty, 12d)); Resources[typeof(Button)] = buttons;
        _notice.Text = "";
        FontFamily = new FontFamily("Segoe UI"); FontSize = 13;
        WindowStartupLocation = WindowStartupLocation.CenterOwner; ShowInTaskbar = false;
        var layout = new DockPanel(); Content = layout;
        layout.SetResourceReference(Panel.BackgroundProperty, "Surface");
        var nav = new StackPanel();
        var sidebar = new Border
        {
            Width = 187, Visibility = Visibility.Collapsed, Padding = new Thickness(9, 14, 9, 8),
            BorderThickness = new Thickness(0, 0, 1, 0)
        };
        sidebar.SetResourceReference(Border.BackgroundProperty, "Raised");
        sidebar.SetResourceReference(Border.BorderBrushProperty, "Stroke");
        var title = new TextBlock { Text = "Settings", FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(9, 1, 0, 4) };
        nav.Children.Add(title);
        sidebar.Child = new ScrollViewer { Content = nav, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        DockPanel.SetDock(sidebar, Dock.Left); layout.Children.Add(sidebar);
        var heading = BuildNavigation(sidebar);
        var scroll = _scroll = new ScrollViewer { Name = "SettingsControls", FocusVisualStyle = null, Content = _panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var footer = new TextBlock { Text = "Made by Nasaat · " + Diagnostics.Version, FontSize = 11, Margin = new Thickness(18, 8, 18, 12) };
        footer.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        var footerRow = new DockPanel();
        DockPanel.SetDock(footer, Dock.Right); footerRow.Children.Add(footer);
        DockPanel.SetDock(_showPreview, Dock.Left); footerRow.Children.Add(_showPreview);
        _showPreview.Click += (_, _) => { UpdatePreviewVisibility(); SaveNavigation(); };
        _notice.Margin = new Thickness(8, 8, 18, 12); _notice.VerticalAlignment = VerticalAlignment.Center; _notice.SetResourceReference(TextBlock.ForegroundProperty, "Muted"); footerRow.Children.Add(_notice);
        DockPanel.SetDock(footerRow, Dock.Bottom); layout.Children.Add(footerRow);
        var body = new DockPanel();
        DockPanel.SetDock(heading, Dock.Top); body.Children.Add(heading);
        DockPanel.SetDock(_groupRail, Dock.Right); body.Children.Add(_groupRail);
        var page = new DockPanel();
        DownloadPreview.Apply(settings);
        DockPanel.SetDock(DownloadPreview, Dock.Top); page.Children.Add(DownloadPreview);
        DockPanel.SetDock(_appearancePreview, Dock.Top); page.Children.Add(_appearancePreview);
        page.Children.Add(scroll); body.Children.Add(page); layout.Children.Add(body);
        void Section(string name)
        {
            FinishHelp(_section);
            SearchSection(name);
            _section = new StackPanel();
            var block = new Border { Padding = new Thickness(10, 0, 12, 14), Child = _section };
            block.SetResourceReference(Border.BackgroundProperty, "Surface");
            _panel.Children.Add(block);
            var jump = new Button { Padding = new Thickness(8, 6, 8, 6), MinHeight = 36, Margin = new Thickness(0, 0, 0, 3) };
            var navLabel = new DockPanel { Width = 136 };
            var icon = new AppIcon
            {
                Kind = name switch
                {
                    "Appearance" => "Image", "Icons" => "Panels", "Dock" => "Save", "Downloads" => "Downloads",
                    "Export & Import" => "Copy", "Capture" => "Clipboard", "Naming & Routing" => "Folder",
                    "Hotkeys" => "Text", _ => "Settings"
                },
                Width = 18, Height = 18, Margin = new Thickness(0, 0, 7, 0)
            };
            DockPanel.SetDock(icon, Dock.Left); navLabel.Children.Add(icon);
            navLabel.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
            jump.Content = navLabel;
            jump.Background = Brushes.Transparent;
            jump.BorderThickness = new Thickness(1); jump.BorderBrush = Brushes.Transparent;
            System.Windows.Automation.AutomationProperties.SetName(jump, "Settings: " + name);
            jump.Click += (_, _) => ShowSection(name);
            _sections.Add(name, (block, jump));
        }
        Section("Appearance");
        var previewStage = _appearancePreview;
        previewStage.CornerRadius = new CornerRadius(9); previewStage.Padding = new Thickness(10, 6, 10, 6); previewStage.Margin = new Thickness(12, 0, 12, 8);
        previewStage.SetResourceReference(Border.BackgroundProperty, "Surface");
        var previewLayout = new StackPanel(); previewStage.Child = previewLayout;
        var idlePreview = new CheckBox { Content = "Idle", Margin = new Thickness(0, 4, 0, 0) };
        idlePreview.Checked += (_, _) => { _previewIdle = true; UpdatePreviewOpacity(); };
        idlePreview.Unchecked += (_, _) => { _previewIdle = false; UpdatePreviewOpacity(); };
        var compactPreview = new CheckBox { Content = "Collapsed", IsChecked = _previewCompact, ToolTip = "Compare the resting Dock and Downloads tiles at actual size", Margin = new Thickness(0, 2, 0, 0) };
        compactPreview.Checked += (_, _) => { _previewCompact = true; UpdatePreviewOpacity(); };
        compactPreview.Unchecked += (_, _) => { _previewCompact = false; UpdatePreviewOpacity(); };
        var samples = new Grid(); samples.ColumnDefinitions.Add(new ColumnDefinition()); samples.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); samples.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(152) });
        _dockPreviewBox.Child = Preview;
        samples.Children.Add(_dockPreviewBox);
        var libraryText = _libraryText; libraryText.Text = "Saved clip"; libraryText.TextWrapping = TextWrapping.Wrap; libraryText.VerticalAlignment = VerticalAlignment.Center; libraryText.Margin = new Thickness(8);
        libraryText.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
        _librarySample.Width = 90;
        var libraryCard = _libraryCard; libraryCard.Child = libraryText; libraryCard.Margin = new Thickness(6); libraryCard.SetResourceReference(Border.BackgroundProperty, "Raised");
        _librarySample.Child = libraryCard; _librarySample.CornerRadius = new CornerRadius(8); _librarySample.Margin = new Thickness(8, 4, 0, 4);
        _librarySample.SetResourceReference(Border.BackgroundProperty, "Surface"); UpdateLibraryPreview();
        Grid.SetColumn(_librarySample, 1); samples.Children.Add(_librarySample); previewLayout.Children.Add(samples);
        _downloadsColorSample.CornerRadius = new CornerRadius(8); _downloadsColorSample.Margin = new Thickness(8, 4, 0, 4); _downloadsColorSample.Padding = new Thickness(7);
        _downloadsColorSample.SetResourceReference(Border.BackgroundProperty, "Surface");
        var downloadSample = new DockPanel { LastChildFill = false, VerticalAlignment = VerticalAlignment.Center };
        _downloadsButtonSample.BorderThickness = new Thickness(1);
        _downloadsButtonSample.SetResourceReference(Border.BorderBrushProperty, "Stroke");
        _downloadsButtonSample.SetResourceReference(Border.BackgroundProperty, "Surface");
        _downloadsButtonSample.Child = _downloadsSampleGlyph;
        _downloadsButtonSample.ToolTip = "Downloads button at actual size";
        DockPanel.SetDock(_downloadsButtonSample, Dock.Left); downloadSample.Children.Add(_downloadsButtonSample);
        var downloadLabel = new TextBlock { Text = "Downloads", FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) };
        downloadLabel.SetResourceReference(TextBlock.ForegroundProperty, "Ink"); downloadSample.Children.Add(downloadLabel);
        _downloadsColorSample.Child = downloadSample;
        Grid.SetColumn(_downloadsColorSample, 2); samples.Children.Add(_downloadsColorSample);
        var previewModes = new WrapPanel(); idlePreview.Margin = new Thickness(0, 2, 16, 0); compactPreview.Margin = new Thickness(0, 2, 0, 0);
        previewModes.Children.Add(idlePreview); previewModes.Children.Add(compactPreview);
        var sizesLink = JumpButton("Panel size", "Dock", "Panel size");
        sizesLink.Padding = new Thickness(8, 2, 8, 2); sizesLink.MinHeight = 26;
        previewModes.Children.Add(sizesLink); previewLayout.Children.Add(previewModes);
        Preview.Apply(settings); Preview.SetPins(new[] { ShelfItem.FromText("Saved note"), ShelfItem.FromText("https://example.com") }, 2);

        Group("Colors");
        Choice("App theme", () => settings.Theme, new[] { "Dark", "Light", "Midnight" }, new[] { "Graphite", "Paper", "Midnight" }, value => {
            settings.SetSharedTheme(value);
        });
        ColorField("Shared background", () => settings.SharedBackgroundColor, settings.SetSharedBackground);
        ColorField("Accent", () => settings.AccentColor, settings.SetSharedAccent);
        var colorActions = new WrapPanel();
        var shareColors = new Button { Content = "Use shared colors everywhere", ToolTip = "Make Dock and Library inherit the app theme and background. Layout and saved styles stay unchanged." }; colorActions.Children.Add(shareColors);
        shareColors.Click += (_, _) => { settings.UseSharedColors(); Change(); SyncFields(); _ = save(); _notice.Text = "Dock, Downloads, Library and menus follow shared colors"; };
        var resetColors = ResetButton.Create("shared colors", "Clear shared background and accent · keep the chosen theme and layout"); colorActions.Children.Add(resetColors);
        resetColors.Click += (_, _) => { settings.SharedBackgroundColor = settings.AccentColor = ""; settings.UseSharedColors(); Change(); SyncFields(); };
        Hint("Dock, Downloads, Library and menus use grayscale. RGB values stay in your settings for export. Editing a shared color links all surfaces.");
        var styleSection = _section;
        var overrides = new StackPanel();
        var advancedColors = new Expander { Header = "Per-surface colors", Content = overrides, Margin = new Thickness(4, 5, 4, 3) };
        _section.Children.Add(advancedColors);
        RegisterSearch("Per-surface colors", advancedColors, "overrides palette цвета панели");
        overrides.Children.Add(colorActions); _section = overrides;
        var dockColors = Choice("Dock palette", () => settings.DockPalette, new[] { "Shared", "Dark", "Light", "Midnight" }, new[] { "Shared colors", "Graphite", "Paper", "Midnight" }, value => settings.DockPalette = value);
        ColorField("Dock + Downloads", () => settings.DockColor, value => settings.DockColor = value, Preview);
        var libraryColors = Choice("Library palette", () => settings.LibraryPalette, new[] { "Shared", "Dark", "Light", "Midnight" }, new[] { "Shared colors", "Graphite", "Paper", "Midnight" }, value => settings.LibraryPalette = value);
        ColorField("Library background", () => settings.LibraryColor, value => settings.LibraryColor = value, _librarySample);
        _section = styleSection;
        _syncColorScope = () => {
            var wasSync = _sync; _sync = true;
            try {
                dockColors.Select(settings.DockPalette);
                libraryColors.Select(settings.LibraryPalette);
                shareColors.IsEnabled = settings.HasColorOverrides;
                advancedColors.Header = settings.HasColorOverrides ? "Per-surface colors · Custom" : "Per-surface colors";
            } finally { _sync = wasSync; }
        }; _syncColorScope();
        Group("Presets and sharing");
        var appearanceActions = new AppearanceActions(settings, dataRoot, () => { _changed(); SyncFields(); RebuildPresets(); }, save, copyPreferenceText, FlushColors);
        _section.Children.Add(appearanceActions);
        RegisterSearch("Copy or export appearance", appearanceActions, "copy share import export reset defaults настройки пресет копировать сброс");
        _presets.SetValue(System.Windows.Automation.AutomationProperties.NameProperty, "Style preset");
        _presets.SelectionChanged += (_, _) => {
            _deleteStyle.IsEnabled = (_presets.SelectedItem as Preset)?.SavedId is not null;
            if (_sync || _presets.SelectedItem is not Preset { Style: { } style }) return;
            ApplyStyle(style, (_presets.SelectedItem as Preset)?.Layout);
        };
        Row("Preset", _presets);
        var names = new Grid(); names.ColumnDefinitions.Add(new ColumnDefinition()); names.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); names.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _presetName.SetValue(System.Windows.Automation.AutomationProperties.NameProperty, "Style name");
        names.Children.Add(_presetName);
        var saveStyle = new Button { Content = "Save preset", ToolTip = "Save colors, icons, layout, Downloads and motion as a named preset" };
        Grid.SetColumn(saveStyle, 1); names.Children.Add(saveStyle); Grid.SetColumn(_deleteStyle, 2); names.Children.Add(_deleteStyle);
        Row("Save as", names);
        saveStyle.Click += (_, _) => {
            FlushColors();
            var name = _presetName.Text.Trim();
            if (name.Length == 0) { name = "My appearance"; _presetName.Text = name; }
            var existing = settings.SavedStyles.FirstOrDefault(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (existing is null && settings.SavedStyles.Count >= 20) { _notice.Text = "20 styles saved. Reuse a name to update one."; return; }
            existing ??= new SavedStyle { Name = name };
            if (!settings.SavedStyles.Contains(existing)) settings.SavedStyles.Add(existing);
            existing.Style = settings.Snapshot(); existing.Layout = AppearanceLayout.Capture(settings); existing.Name = name;
            RebuildPresets(existing.Id); _changed(); _notice.Text = save() ? "Preset saved · " + name : "Preset kept open · save failed";
        };
        _deleteStyle.Click += (_, _) => {
            if (_presets.SelectedItem is not Preset { SavedId: { } id }) return;
            settings.SavedStyles.RemoveAll(s => s.Id == id); RebuildPresets(); _changed(); _notice.Text = save() ? "Preset deleted · current appearance kept" : "Preset change remains open · save failed";
        };

        Group("Motion");
        Check("Animations", () => settings.AnimationsEnabled, value => settings.AnimationsEnabled = value, false);
        Choice("Motion", () => settings.MotionStyle, new[] { "Soft", "Spring" }, new[] { "Soft · calm easing", "Spring · gentle settle" }, value => settings.MotionStyle = value, false);
        Range("Animation duration", () => settings.MotionDuration, 40, 2000, value => settings.MotionDuration = value, false, 10, "ms", sliderMax: 600, sliderMin: 100);
        Hint("This duration controls panel reveal and fade. Row hover feedback stays fast.");
        Hint("Windows animation preferences are respected. Colors and changes preview live.");
        var appearanceSection = _section;
        Section("Icons");
        _iconEditor = new IconSettingsEditor(settings, dataRoot, () => Change());
        _iconEditor.Toolbar.Margin = new Thickness(12, 0, 12, 9);
        DockPanel.SetDock(_iconEditor.Toolbar, Dock.Top);
        page.Children.Insert(page.Children.IndexOf(scroll), _iconEditor.Toolbar);
        _syncControls.Add(_iconEditor.Sync);
        _section.Children.Add(_iconEditor.Gallery);
        RegisterSearch("Icon gallery", _iconEditor.Gallery);
        RegisterSearch("Icon style", _iconEditor.StyleSelector, "icon style color glass monochrome line иконки цветные чёрно-белые стиль");
        RegisterSearch("Paste image", _iconEditor.PasteButton);
        Group("Icon packs");
        var packLinks = appearanceActions.CreatePackLinks();
        _section.Children.Add(packLinks);
        RegisterSearch("Copy or paste icon pack", packLinks, "copy paste import export appearance clipboard settings default icon pack настройки перенести набор иконок");
        Section("Dock");
        Group("Panel size");
        var dockSize = Range("Dock size", () => settings.DockButtonSize, SurfaceSizing.DockMinimum, SurfaceSizing.DockMaximum, value => settings.DockButtonSize = value, true, 1, "px");
        dockSize.ToolTip = "Outer edge of the collapsed square, in logical pixels";
        Check("Match Downloads to dock size", () => settings.MatchDownloadsDockSize, value => settings.MatchDownloadsDockSize = value, false);
        var independentSize = Range("Downloads button size", () => settings.DownloadsIconSize, SurfaceSizing.DownloadsMinimum, SurfaceSizing.DownloadsMaximum, value => settings.DownloadsIconSize = value, false, 1, "px");
        var dockCorners = Range("Dock icon corners", () => settings.DockTileRadius, 0, 36, value => settings.DockTileRadius = value, true, 1, "px");
        dockCorners.ToolTip = "Outer corner radius of Save and clip buttons";
        var downloadsCorners = Range("Downloads icon corners", () => settings.DownloadsTileRadius, 0, 32, value => settings.DownloadsTileRadius = value, true, 1, "px");
        var artworkCorners = Range("Artwork corners", () => settings.IconArtworkRadius, 0, 36, value => settings.IconArtworkRadius = value, true, 1, "px");
        artworkCorners.ToolTip = "Round the image inside Dock and Downloads buttons, including clip thumbnails";
        var linkedSize = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 0, 0) };
        linkedSize.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        Row("Downloads size", linkedSize);
        var independentRow = (FrameworkElement)independentSize.Parent;
        var linkedRow = (FrameworkElement)linkedSize.Parent;
        _syncPanelSizes = () =>
        {
            independentRow.Visibility = settings.MatchDownloadsDockSize ? Visibility.Collapsed : Visibility.Visible;
            ((FrameworkElement)downloadsCorners.Parent).Visibility = independentRow.Visibility;
            linkedRow.Visibility = settings.MatchDownloadsDockSize ? Visibility.Visible : Visibility.Collapsed;
            linkedSize.Text = $"{SurfaceSizing.DownloadsButton(settings):0.##} px · uses Dock size and corners";
        };
        _syncPanelSizes();
        Group("Dock layout");
        Choice("Expand clips", () => settings.DockDirection, new[] { "Auto", "Left", "Right" }, new[] { "Auto", "Left", "Right" }, value => settings.DockDirection = value, false, new[] { "Auto · toward free space", "Left", "Right" });
        Range("Maximum panel width", () => settings.DockMaxWidth, 240, 3840, value => settings.DockMaxWidth = value, false, 20, "px", sliderMax: 1200);
        Range("Spacing", () => settings.DockSpacing, 0, 24, value => settings.DockSpacing = value, true, 1, "px");
        Range("Tray corners", () => settings.DockRadius, 0, 36, value => settings.DockRadius = value, true, 1, "px");
        Range("Opacity", () => settings.DockOpacity, 0, 100, value => settings.DockOpacity = value, true, 1, "%");
        Group("Idle behavior");
        Range("Idle delay", () => settings.DockIdleDelay, 0, 3000, value => settings.DockIdleDelay = value, false, 10, "ms", 2, sliderMax: 1500);
        Range("Idle fade", () => settings.DockFadeDuration, 80, 1200, value => settings.DockFadeDuration = value, false, 10, "ms", sliderMax: 600);
        Range("Idle visibility", () => settings.IdleDockOpacity, 5, 100, value => settings.IdleDockOpacity = value);
        Check("Collapse when idle", () => settings.CollapseWhenIdle, value => settings.CollapseWhenIdle = value, false);
        Group("Save button");
        Hint("Left-click to save the clipboard. In Figma Desktop, Save pins the selected PNG and keeps it after use. Right-click adds the clipboard to the last stack. Drag to move the dock.");
        Hint("Middle-click Save to clear this dock. Clips stay in Library. Use Undo clear dock in the dock menu to restore the layout.");
        Group("Clip actions");
        Check("Middle-click removes clip or stack", () => settings.MiddleClickDeletes, value => settings.MiddleClickDeletes = value, false);
        Hint("Dock clips and stacks go to Trash. In History, middle-click removes the history entry.");
        Group("Shake gesture");
        Check("Shake to show", () => settings.ShakeToShow, value => settings.ShakeToShow = value, false);
        Choice("Gesture", () => settings.ShakeTrigger, new[] { "Pointer", "Drag" }, new[] { "Shake pointer", "Shake while holding left button" }, value => settings.ShakeTrigger = value, false);
        var sensitivity = Range("Sensitivity", () => settings.ShakeSensitivity, 0, 100, value => settings.ShakeSensitivity = value, false, 1, "%");
        var testLine = new DockPanel { Margin = new Thickness(0, 1, 0, 4) };
        var test = new Button { Content = "Test gesture", Padding = new Thickness(8, 3, 8, 3), MinHeight = 30 };
        var stroke = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 8, 0), FontSize = 12 };
        stroke.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        System.Windows.Automation.AutomationProperties.SetLiveSetting(stroke, System.Windows.Automation.AutomationLiveSetting.Polite);
        var testing = false;
        void DescribeStroke() => stroke.Text = $"{ShakeDetector.StrokeDistance(settings.ShakeSensitivity):0} logical px per stroke";
        DescribeStroke();
        sensitivity.Rail.ValueChanged += (_, _) => { if (!testing) stroke.Text = $"{ShakeDetector.StrokeDistance(sensitivity.Rail.Value):0} logical px per stroke"; };
        if (desktop is not null)
        {
            void StopTest()
            {
                if (!testing) return;
                desktop.CancelShakeTest(); testing = false; test.Content = "Test gesture"; DescribeStroke();
            }
            test.Click += (_, _) =>
            {
                if (testing) { StopTest(); return; }
                testing = true; test.Content = "Cancel";
                stroke.Text = settings.ShakeTrigger == "Drag" ? "Hold left and shake twice · 6 s" : "Shake twice, back and forth · 6 s";
                desktop.TestShake(matched => {
                    testing = false; test.Content = "Test again";
                    stroke.Text = matched ? "Gesture detected" : "No match · try a wider or faster shake";
                });
            };
            test.IsVisibleChanged += (_, _) => { if (!test.IsVisible) StopTest(); };
            Closed += (_, _) => StopTest();
            DockPanel.SetDock(test, Dock.Right); testLine.Children.Add(test);
            RegisterSearch("Test gesture", test, "shake test sensitivity проверить жест чувствительность");
        }
        testLine.Children.Add(stroke); Row("", testLine);
        Check("Show near pointer", () => settings.ShakeNearPointer, value => settings.ShakeNearPointer = value, false);
        Check("Pause in fullscreen", () => settings.ShakeIgnoreFullscreen, value => settings.ShakeIgnoreFullscreen = value, false);
        Hint("Move back and forth twice along one line in a quick burst. Higher sensitivity needs shorter strokes. Pointer mode requires released buttons. Pause between gestures. Test gesture listens for six seconds and leaves the dock in place. Show near pointer moves the panel to the gesture on its display; turn it off to reveal its saved position.");
        if (docks is not null)
        {
            Group("Displays"); var monitorSettings = new MonitorSettings(settings, docks, () => Change(false));
            _section.Children.Add(monitorSettings);
            RegisterSearch("Dock and Downloads on displays", monitorSettings, "mirroring monitors duplicate position мониторы дублировать экраны положение");
            _syncControls.Add(monitorSettings.RefreshPreferences); Closed += (_, _) => monitorSettings.Dispose();
        }
        Section("Downloads");
        Group("List layout");
        var layoutActions = new WrapPanel();
        layoutActions.Children.Add(JumpButton("Panel size", "Dock", "Panel size"));
        var chooseDownloadsIcon = new Button { Content = "Choose icon…", ToolTip = "Choose a built-in or custom Downloads icon" };
        chooseDownloadsIcon.Click += (_, _) => { ShowSection("Icons"); _iconEditor!.SelectDownloads(); };
        layoutActions.Children.Add(chooseDownloadsIcon);
        RegisterSearch("Downloads icon style", chooseDownloadsIcon, "download arrow folder icon загрузки значок папка стрелка");
        if (docks is not null) layoutActions.Children.Add(JumpButton("Displays", "Dock", "Displays"));
        _section.Children.Add(layoutActions);
        Range("Downloads width", () => settings.DownloadsWidth, 220, 480, value => settings.DownloadsWidth = value, false, 10, "px");
        Range("Visible rows", () => settings.DownloadsRows, 4, 20, value => settings.DownloadsRows = value, false);
        Range("Download row height", () => settings.DownloadsRowHeight, 28, 52, value => settings.DownloadsRowHeight = value, false, 2, "px");
        Range("Space between rows", () => settings.DownloadsRowSpacing, 0, 12, value => settings.DownloadsRowSpacing = value, false, 1, "px");
        Check("Show download time", () => settings.DownloadsShowTime, value => settings.DownloadsShowTime = value, false);
        Check("Always show folder button", () => settings.DownloadsAlwaysShowFolder, value => settings.DownloadsAlwaysShowFolder = value, false);
        Choice("Show in Explorer", () => settings.DownloadsRevealMode, new[] { "Default", "WindowsExplorer" }, new[] { "Default file manager", "Windows Explorer · select file" }, value => settings.DownloadsRevealMode = value, false);
        Hint("Default file manager opens the containing folder using your Windows folder association, including configured File Pilot. Selecting a file is specific to the manager; the Explorer option selects it in Windows Explorer.");
        Choice("List opens", () => settings.DownloadsDirection, new[] { "Auto", "Above", "Below" }, new[] { "Auto · toward free space", "Above icon", "Below icon" }, value => settings.DownloadsDirection = value, false);
        Hint("Panel settings keep the icon center fixed. Auto follows its screen position; edge limits can override a direction. Newest files stay nearest the icon. Compare top/bottom placement in the preview.");
        var resetDownloads = ResetButton.Create("Downloads layout", "Restore list geometry, separate button size and labels");
        resetDownloads.Click += (_, _) => { settings.DownloadsWidth = 272; settings.DownloadsRows = SurfaceSizing.DefaultRows; settings.DownloadsRowHeight = SurfaceSizing.DefaultRowHeight; settings.DownloadsIconSize = 44; settings.DownloadsRowSpacing = SurfaceSizing.DefaultRowSpacing; settings.DownloadsShowTime = true; settings.DownloadsAlwaysShowFolder = false; Change(false); SyncFields(); };
        layoutActions.Children.Add(resetDownloads);
        Hint("One icon · click to open, drag it to move. Width and density update every copy; small screens still clamp the window. Values are logical pixels.");
        Group("Hover feedback");
        Range("Icon zoom", () => settings.HoverIconScale, 0, InteractionSettings.MaximumIconZoom, value => settings.HoverIconScale = value, false, .5, "%", sliderMax: 50);
        Range("Text zoom", () => settings.HoverTextScale, 0, 15, value => settings.HoverTextScale = value, false, .1, "%");
        Range("Hover response", () => settings.HoverResponse, InteractionSettings.MinimumHoverResponse, InteractionSettings.MaximumHoverResponse, value => settings.HoverResponse = value, false, 10, "ms", sliderMax: 900);
        Range("Inactive visibility", () => settings.InactiveVisibility, 0, 100, value => settings.InactiveVisibility = value, false, .5, "%", 2);
        Check("Dim inactive labels", () => settings.DimInactiveLabels, value => settings.DimInactiveLabels = value, false);
        Range("Dimming transition", () => settings.DimmingDuration, 0, 400, value => settings.DimmingDuration = value, false, 10, "ms", 2);
        Hint("Use the Icon zoom slider up to 50%, or type a value up to 200%. Inactive visibility applies while another row is hovered. Text keeps a readable contrast floor. Set zoom or dimming transition to zero for no zoom or instant fading. Hold Shift while dragging any slider for fine control; double-click its thumb or rail to reset.");
        Group("Source");
        Check("Downloads stack", () => settings.DownloadsEnabled, value => settings.DownloadsEnabled = value, false);
        Choice("Source", () => settings.EffectiveDownloadsSource, new[] { "Chrome", "Folder" }, new[] { "Chrome · all save locations", "One watched folder" }, value => settings.DownloadsSource = value, false);
        var connectChrome = new Button { Content = "Connect Chrome", HorizontalAlignment = HorizontalAlignment.Left };
        _section.Children.Add(connectChrome);
        RegisterSearch("Connect Chrome", connectChrome, "browser extension install sync хром расширение");
        connectChrome.Click += (_, _) => {
            try
            {
                ChromeConnection.Connect(); settings.DownloadsSource = "Chrome"; Change(false);
                SyncFields(); _ = save();
                _notice.Text = "Chrome connection registered · follow the opened instructions, then Sync now in the companion";
            }
            catch (Exception ex) { _notice.Text = "Could not connect Chrome: " + ex.Message; }
        };
        Hint("Chrome companion: one-time Load unpacked in each Chrome profile. Finished downloads appear from any folder, even while ClipDrop is closed. No browsing-history, page or cookie access. The popup can pause sharing and clear that profile's list.");
        var downloadPath = new TextBlock { FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 6) };
        downloadPath.SetResourceReference(TextBlock.ForegroundProperty, "Muted"); _section.Children.Add(downloadPath);
        void SyncDownloadsFolder() => downloadPath.Text = settings.DownloadsFolder.Length > 0 ? settings.DownloadsFolder : "Windows Downloads folder";
        SyncDownloadsFolder(); _syncControls.Add(SyncDownloadsFolder);
        var downloadActions = new WrapPanel(); _section.Children.Add(downloadActions);
        var chooseDownloads = new Button { Content = "Choose folder" }; downloadActions.Children.Add(chooseDownloads);
        chooseDownloads.Click += (_, _) => {
            var picker = new Microsoft.Win32.OpenFolderDialog { Title = "Folder for recent downloads", Multiselect = false };
            if (picker.ShowDialog(this) != true) return;
            settings.DownloadsFolder = picker.FolderName; settings.DownloadsSource = "Folder"; Change(false); SyncFields();
        };
        RegisterSearch("Choose Downloads folder", chooseDownloads, "source path папка загрузки");
        var defaultDownloads = new Button { Content = "Use Windows Downloads" }; downloadActions.Children.Add(defaultDownloads);
        defaultDownloads.Click += (_, _) => { settings.DownloadsFolder = ""; settings.DownloadsSource = "Folder"; Change(false); SyncFields(); };
        if (docks is not null)
        {
            var showDownloads = new Button { Content = "Show stack" }; _section.Children.Add(showDownloads); showDownloads.HorizontalAlignment = HorizontalAlignment.Left;
            showDownloads.Click += (_, _) => { docks.OpenDownloads(); foreach (var sync in _syncControls) sync(); };
        }
        _syncDownloadSource = () =>
        {
            var chrome = settings.EffectiveDownloadsSource == "Chrome";
            connectChrome.Visibility = chrome ? Visibility.Visible : Visibility.Collapsed;
            downloadPath.Visibility = downloadActions.Visibility = chrome ? Visibility.Collapsed : Visibility.Visible;
        };
        _syncDownloadSource();
        Hint("Folder mode watches only the selected folder and omits temporary, empty and actively written files. Chrome mode shows the newest 40 available files from up to 200 completed downloads per connected profile, ordered by completion time. Renamed/moved files need a fresh download or Chrome history update.");
        FinishHelp(_section);
        _section = appearanceSection;
        SearchSection("Appearance");
        Group("Library");
        Check("Follow dock", () => settings.LibraryFollowsDock, value => settings.LibraryFollowsDock = value, false);
        Hint("Move Library to detach it. More → Follow dock attaches it again.");
        Hint("Colors follow Appearance → Colors. Optional individual overrides are grouped there.");
        Range("Text size", () => settings.FontSize, 10, 24, value => settings.FontSize = value);
        Range("Row spacing", () => settings.RowSpacing, 0, 24, value => settings.RowSpacing = value);
        Range("Row corners", () => settings.CornerRadius, 0, 24, value => settings.CornerRadius = value);
        Section("Export & Import");
        Group("Settings snapshot");
        var settingsTransfer = _transfer = new SettingsTransferSection(settings, dataRoot,
            () => { Change(false); SyncFields(); RebuildPresets(); }, save, copyPreferenceText, FlushColors);
        _section.Children.Add(settingsTransfer);
        RegisterSearch("Copy settings", settingsTransfer, "backup full settings copy import snapshot defaults paste бэкап скопировать настройки экспорт импорт вставить снимок");
        RegisterSearch("Import mode", settingsTransfer.ImportModeSelector, "merge replace presets объединить заменить слияние режим");
        if (captureBackup is not null)
        {
            Group("Full library backup");
            var backups = new BackupSection(dataRoot, captureBackup, backupSession); _section.Children.Add(backups);
            Closed += (_, _) => backups.Dispose();
        }
        Section("Naming & Routing");
        Group("Site rules");
        var routing = new RoutingSection(settings, _changed, save, docks);
        _section.Children.Add(routing);
        _syncControls.Add(routing.Sync);
        RegisterSearch("Filename and folder rules", routing, "filename naming routing rules domain site template имя файла шаблон домен папка правила",
            () => settings.SiteRoutes.Count > 0);

        Section("Hotkeys");
        BuildShortcutGuide(desktop);

        Section("Capture");
        Group("Clipboard and drops");
        Check("Auto-save clipboard", () => settings.AutoSaveClipboard, value => settings.AutoSaveClipboard = value, false);
        Check("Fetch image URLs on drop", () => settings.FetchDroppedImages, value => settings.FetchDroppedImages = value, false);
        Group("Chrome downloads");
        var captureLinks = new WrapPanel();
        var sourceLink = JumpButton("Downloads source", "Downloads", "Source");
        captureLinks.Children.Add(sourceLink);
        captureLinks.Children.Add(JumpButton("Naming & Routing", "Naming & Routing", "Site rules"));
        _section.Children.Add(captureLinks);
        RegisterSearch("Chrome capture", sourceLink, "browser companion connect chrome подключить хром браузер загрузки");
        Group("ShareX");
        Check("Receive ShareX screenshots", () => settings.ShareXEnabled, value => settings.ShareXEnabled = value, false);
        Choice("Save screenshots to", () => settings.ShareXHistoryOnly ? "History" : "Dock", new[] { "Dock", "History" }, new[] { "Dock + History", "History only" }, value => settings.ShareXHistoryOnly = value == "History", false);
        var sharex = new ShareXSection(settings, dataRoot, () => { Change(false); SyncFields(); }, save, copyPreferenceText); _section.Children.Add(sharex); Closed += (_, _) => sharex.Dispose();
        Hint("Images are copied locally in their original encoding. Originals stay untouched. Pause rejects new handoffs, even when ClipDrop is closed; already accepted receipts stay recoverable. Clipboard auto-save is independent and may also capture a copy of a ShareX screenshot. Native clipboard formats are preserved.");
        Group("Send to Figma");
        Hint("Install Send to Figma 1.3.1 or later and run its receiver in your Figma Desktop file. Choose a collection, then right-click images in ClipDrop and select Send to Figma.");
        var figmaSetup = new Button { Content = "Open Send to Figma setup", HorizontalAlignment = HorizontalAlignment.Left };
        figmaSetup.Click += (_, _) =>
        {
            try { Process.Start(new ProcessStartInfo("https://github.com/NasaatR/Send_to_Figma#install-the-ready-made-package") { UseShellExecute = true }); }
            catch (System.ComponentModel.Win32Exception) { _notice.Text = "Could not open the Send to Figma setup page."; }
        };
        _section.Children.Add(figmaSetup);
        RegisterSearch("Send to Figma", figmaSetup, "figma export send receiver отправка в фигму");
        Section("App");
        Group("Window and startup");
        Check("Always on top", () => settings.AlwaysOnTop, value => settings.AlwaysOnTop = value, false);
        Check("Start hidden in tray", () => settings.StartHidden, value => settings.StartHidden = value, false);
        Check("Alt+F4 hides to tray", () => settings.CloseToTray, value => settings.CloseToTray = value, false);
        Hint("Ctrl+Alt+Space: dock · Ctrl+Alt+L: Library. Shake gestures live in Dock → Shake to show.");
        Group("Support");
        var actions = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) }; _section.Children.Add(actions);
        var retry = new Button { Content = "Save now" };
        retry.Click += (_, _) => _notice.Text = save() ? "Library saved" : "Save failed. Changes remain open; copy diagnostics.";
        actions.Children.Add(retry);
        _diagnosticReport = () => backupSession is not null
            ? backupSession.Report(docks?.Displays.Count ?? 0, desktop?.HotkeyAvailable, desktop?.LibraryHotkeyAvailable)
            : report();
        var diagnostics = new Button { Content = "Copy diagnostics", ToolTip = "Copy sanitized version, runtime state, and recent logs (zero clip contents or paths)" };
        diagnostics.Click += (_, _) =>
        {
            var text = _diagnosticReport();
            try
            {
                (copyPreferenceText ?? Clipboard.SetText)(text);
                _notice.Text = "Diagnostics copied · zero clip contents or paths";
            }
            catch (System.Runtime.InteropServices.ExternalException)
            {
                _notice.Text = "Clipboard busy · copy diagnostics from dialog or export TXT";
                ThemedDialog.ShowText(this, "Copy diagnostics · Ctrl+A, Ctrl+C",
                    "Clipboard access was busy. Copy the sanitized diagnostic report below.", text);
            }
        };
        actions.Children.Add(diagnostics);
        RegisterSearch("Copy diagnostics", diagnostics, "diagnostics log support report копировать диагностика отчёт");
        var exportDiagnostics = new Button { Content = "Export diagnostics…", ToolTip = "Save sanitized diagnostic report as a TXT file" };
        exportDiagnostics.Click += (_, _) =>
        {
            var picker = new Microsoft.Win32.SaveFileDialog
            {
                Title = "Export ClipDrop diagnostics",
                Filter = "Diagnostic report (*.txt)|*.txt",
                DefaultExt = ".txt",
                FileName = "ClipDrop-diagnostics-" + DateTime.Now.ToString("yyyy-MM-dd-HHmmss") + ".txt",
                AddExtension = true,
                OverwritePrompt = true
            };
            if (picker.ShowDialog(this) == true) ExportDiagnosticsTo(picker.FileName);
        };
        actions.Children.Add(exportDiagnostics);
        RegisterSearch("Export diagnostics", exportDiagnostics, "diagnostics log support report txt копировать экспорт диагностика отчёт");
        var folder = new Button { Content = "Data folder" };
        folder.Click += (_, _) => { try { Process.Start(new ProcessStartInfo(dataRoot) { UseShellExecute = true }); } catch (Exception ex) { MessageBox.Show(ex.Message, "ClipDrop"); } }; actions.Children.Add(folder);
        FinishHelp(_section);
        PopulateNavigation(nav);
        RebuildPresets();
        var lastSection = "Capture";
        try
        {
            if (new System.IO.FileInfo(_navigationPath) is { Exists: true, Length: <= 4096 })
            {
                using var doc = System.Text.Json.JsonDocument.Parse(System.IO.File.ReadAllBytes(_navigationPath));
                lastSection = doc.RootElement.GetProperty("Section").GetString() ?? lastSection;
                if (doc.RootElement.TryGetProperty("ShowPreview", out var show))
                    _showPreview.IsChecked = show.ValueKind != System.Text.Json.JsonValueKind.False;
            }
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException) { }
        if (!_sections.ContainsKey(_aliases.GetValueOrDefault(lastSection, lastSection))) lastSection = "Appearance";
        RefreshModifiedBadge();
        ShowSection(lastSection);
        void FitFields()
        {
            var width = scroll.ActualWidth;
            foreach (var field in _fieldBoxes.OfType<Grid>())
                if (field.ColumnDefinitions.Count == 2) field.ColumnDefinitions[0].Width = new GridLength(width < 610 ? 132 : 164);
        }
        scroll.ScrollChanged += (_, e) => {
            if (ReferenceEquals(e.OriginalSource, scroll)) TrackVisibleGroup();
        };
        scroll.SizeChanged += (_, _) => FitFields();
        Closed += (_, _) =>
        {
            _findPopup.IsOpen = false;
            foreach (var number in _numbers) number.DisposeTimers();
            foreach (var color in _colors) color.DisposeBindings();
        };
        SizeChanged += (_, _) => { DownloadPreview.Fit(ActualHeight); UpdatePreviewVisibility(); };
        void FitSettings()
        {
            WindowPlacement.FitToMonitor(this);
            FitFields(); DownloadPreview.Fit(ActualHeight); UpdatePreviewOpacity();
        }
        Loaded += (_, _) => FitSettings();
        WindowPlacement.OnScaleChanged(this, FitSettings);
    }
    private void FinishHelp(StackPanel section)
    {
        if (_help.TryGetValue(section, out var help) && help.Parent is Expander details)
        {
            section.Children.Remove(details);
            section.Children.Add(details);
        }
    }
    private void RefreshPreviews()
    {
        if (SelectedSection is "Appearance" or "Dock")
        {
            Preview.Apply(_settings);
            UpdateLibraryPreview();
            UpdatePreviewOpacity();
        }
        else if (SelectedSection == "Downloads") DownloadPreview.Apply(_settings);
        // Icons and imported preferences also update shared resources when
        // Library has never been shown and no dock preview is mounted.
        else Appearance.Apply(_settings);
    }
    private void UpdateLibraryPreview()
    {
        Appearance.Apply(_settings, _librarySample, false);
        Appearance.Apply(_settings, _downloadsColorSample, true);
        var buttonSize = SurfaceSizing.DownloadsButton(_settings);
        _downloadsButtonSample.Width = _downloadsButtonSample.Height = buttonSize;
        _downloadsButtonSample.CornerRadius = new CornerRadius(SurfaceSizing.DownloadsCorner(_settings));
        ArtworkClip.SetRadius(_downloadsSampleGlyph, _settings.IconArtworkRadius);
        _downloadsSampleGlyph.Width = _downloadsSampleGlyph.Height = SurfaceSizing.PanelGlyph(buttonSize);
        _libraryText.FontSize = Appearance.Bound(_settings.FontSize, 10, 24, 13);
        _libraryCard.CornerRadius = new CornerRadius(Appearance.Bound(_settings.CornerRadius, 0, 24, 8));
        _libraryCard.Padding = new Thickness(0, Appearance.Bound(_settings.RowSpacing, 0, 24, 4) / 2, 0, Appearance.Bound(_settings.RowSpacing, 0, 24, 4) / 2);
    }
    private void UpdatePreviewOpacity()
    {
        Preview.SetOpensLeft(_settings.DockDirection == "Left");
        Preview.Opacity = _previewIdle ? Appearance.Bound(_settings.IdleDockOpacity, 5, 100, 20) / 100 : 1;
        _downloadsButtonSample.Opacity = Preview.Opacity;
        _dockPreviewBox.Stretch = _previewCompact ? Stretch.None : Stretch.Uniform;
        _dockPreviewBox.MaxHeight = _previewCompact ? double.PositiveInfinity : 108;
        Preview.SetCompact(_previewCompact);
    }
    public void SetStorageStatus(string text) => _notice.Text = text;
    private void ApplyStyle(AppearanceStyle style, AppearanceLayout? layout = null)
    {
        _sync = true;
        try { style.CopyTo(_settings); layout?.Apply(_settings); _changed(); foreach (var sync in _syncControls) sync(); }
        finally { _sync = false; }
    }
    private void Change(bool appearance = true)
    {
        if (_sync) return;
        if (appearance || _presets.SelectedItem is Preset { Layout: { } selectedLayout } && !selectedLayout.Matches(AppearanceLayout.Capture(_settings))) { _sync = true; _presets.SelectedIndex = 0; _sync = false; }
        _changed();
    }
    private void RebuildPresets(string? selected = null)
    {
        _sync = true;
        var choices = new List<Preset> { new("Custom") };
        choices.AddRange(AppearanceStyle.BuiltIns.Select(p => new Preset(p.Name, p.Style)));
        choices.AddRange(_settings.SavedStyles.Select(p => new Preset(p.Name + (p.IsDefault ? " · default" : " · saved"), p.Style, p.Id, p.Layout)));
        _presets.ItemsSource = choices; _presets.SelectedItem = choices.FirstOrDefault(p => p.SavedId == selected && selected is not null) ?? choices.Skip(1).Reverse().FirstOrDefault(p => p.Style?.EquivalentTo(_settings) == true && (p.Layout is null || p.Layout.Matches(AppearanceLayout.Capture(_settings)))) ?? choices[0];
        _deleteStyle.IsEnabled = (_presets.SelectedItem as Preset)?.SavedId is not null;
        _sync = false;
    }
    private void SyncFields()
    {
        _sync = true;
        try { foreach (var sync in _syncControls) sync(); } finally { _sync = false; }
    }
    private void FlushColors()
    {
        foreach (var number in _numbers) number.CommitIfFocused();
        foreach (var color in _colors) color.CommitIfFocused();
    }
    private void Group(string title)
    {
        _searchGroup = title;
        var first = _section.Children.Count == 0;
        if (!first)
        {
            var divider = new Border { Height = 1, Margin = new Thickness(0, 15, 0, 0) };
            divider.SetResourceReference(Border.BackgroundProperty, "Stroke");
            _section.Children.Add(divider);
        }
        var heading = new TextBlock { Text = title, FontSize = 18, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, first ? 5 : 10, 0, 5) };
        System.Windows.Automation.AutomationProperties.SetHeadingLevel(heading, System.Windows.Automation.AutomationHeadingLevel.Level2);
        _section.Children.Add(heading);
        RegisterGroup(title, heading);
    }
    private void Row(string label, FrameworkElement control, Func<bool>? isModified = null)
    {
        var field = new Grid { Margin = new Thickness(0, 1, 0, 2), MinHeight = 32, HorizontalAlignment = HorizontalAlignment.Stretch };
        if (label.Length > 0)
        {
            field.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(164) }); field.ColumnDefinitions.Add(new ColumnDefinition());
            field.Children.Add(new TextBlock { Text = label, FontSize = 13, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) });
            Grid.SetColumn(control, 1);
        }
        control.MinHeight = 32; field.Children.Add(control); _section.Children.Add(field); _fieldBoxes.Add(field); RegisterSearch(label, control, isModified: isModified);
    }
    private Button ScopedReset(string name, FrameworkElement control, Action reset, string? description = null, Func<bool>? isModified = null)
    {
        var container = new Grid(); container.ColumnDefinitions.Add(new ColumnDefinition()); container.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(38) });
        container.Children.Add(control);
        var button = ResetButton.Create(name, description);
        System.Windows.Automation.AutomationProperties.SetName(button, "Reset " + name);
        Grid.SetColumn(button, 1); container.Children.Add(button); button.Click += (_, _) => reset(); Row(name, container, isModified); return button;
    }
    private void Hint(string text)
    {
        if (!_help.TryGetValue(_section, out var help))
        {
            help = new StackPanel(); _help.Add(_section, help);
            // Section creation moves this footer to the end once its controls are complete.
            var details = new Expander { Header = "Help & details", Content = help, Margin = new Thickness(4, 8, 4, 2), FontSize = 11 };
            _section.Children.Add(details);
        }
        var hint = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 11, Margin = new Thickness(0, 4, 0, 4) };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "Muted"); help.Children.Add(hint);
    }
    private void Check(string label, Expression<Func<bool>> expression, Action<bool> write, bool appearance)
    {
        var read = expression.Compile(); var initial = SettingDefaults.Value(expression);
        var check = new CheckBox { Content = label, IsChecked = read(), Margin = new Thickness(0), Style = (Style)FindResource("SettingsToggleStyle") };
        System.Windows.Automation.AutomationProperties.SetName(check, label); RegisterSearch(label, check, isModified: () => read() != initial);
        Button reset = null!;
        reset = ScopedReset("", check, () => { write(initial); Change(appearance); Sync(); });
        System.Windows.Automation.AutomationProperties.SetName(reset, "Reset " + label); reset.ToolTip = "Default: " + (initial ? "On" : "Off");
        check.Click += (_, _) => { write(check.IsChecked == true); Change(appearance); check.IsChecked = read(); reset.IsEnabled = read() != initial; };
        void Sync() { check.IsChecked = read(); reset.IsEnabled = read() != initial; } _syncControls.Add(Sync); Sync();
    }
    private SegmentedControl Choice(string label, Expression<Func<string>> expression, string[] values, string[] labels, Action<string> write, bool appearance = true, string[]? tooltips = null)
    {
        var read = expression.Compile(); var initial = SettingDefaults.Value(expression);
        var segment = new SegmentedControl(label, values, labels, read(), tooltips);
        bool IsModified() => label == "Source" ? _settings.DownloadsSource != "Auto" : read() != initial;
        void Restore()
        {
            if (label == "App theme") _settings.Theme = new ShelfSettings().Theme;
            else if (label == "Source") _settings.DownloadsSource = "Auto";
            else write(initial);
            Change(appearance); Sync();
        }
        Button reset = null!;
        reset = ScopedReset(label, segment, Restore, isModified: IsModified);
        void Sync()
        {
            var wasSync = _sync; _sync = true;
            try { segment.Select(read()); reset.IsEnabled = IsModified(); }
            finally { _sync = wasSync; }
        }
        segment.SelectionChanged += value =>
        {
            if (_sync) return;
            write(value);
            Change(appearance);
            Sync();
        };
        _syncControls.Add(Sync); Sync(); return segment;
    }
    private void SaveNavigation()
    {
        try
        {
            var bytes = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new { Version = 1, Section = SelectedSection, ShowPreview = _showPreview.IsChecked == true });
            SettingsBundle.WriteAtomic(_navigationPath, bytes);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { }
    }
    private void UpdatePreviewVisibility()
    {
        // Preserve the choice when only the monitor's work area is too short.
        var enoughRoom = ActualHeight <= 0 || ActualHeight >= 430;
        var show = enoughRoom && _showPreview.IsChecked == true;
        var appearance = SelectedSection is "Appearance" or "Dock";
        var downloads = SelectedSection == "Downloads";
        _showPreview.Visibility = enoughRoom && (appearance || downloads) ? Visibility.Visible : Visibility.Collapsed;
        DownloadPreview.Visibility = show && downloads ? Visibility.Visible : Visibility.Collapsed;
        _librarySample.Visibility = SelectedSection == "Appearance" ? Visibility.Visible : Visibility.Collapsed;
        _appearancePreview.Visibility = show && appearance ? Visibility.Visible : Visibility.Collapsed;
        if (_iconEditor is not null) _iconEditor.Toolbar.Visibility = SelectedSection == "Icons" ? Visibility.Visible : Visibility.Collapsed;
    }
    public void ShowSection(string name)
    {
        name = _aliases.GetValueOrDefault(name, name);
        if (!_sections.ContainsKey(name) || SelectedSection == name) return;
        if (SelectedSection.Length > 0) _pageOffsets[SelectedSection] = _scroll.VerticalOffset;
        SelectedSection = name; SyncDestination(name);
        SaveNavigation();
        UpdatePreviewVisibility();
        foreach (var pair in _sections)
        {
            var active = pair.Key == name;
            pair.Value.Frame.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
            if (active)
            {
                pair.Value.Button.SetResourceReference(Control.BackgroundProperty, "Selected");
                pair.Value.Button.SetResourceReference(Control.BorderBrushProperty, "Stroke");
            }
            else pair.Value.Button.Background = pair.Value.Button.BorderBrush = Brushes.Transparent;
            pair.Value.Button.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
            System.Windows.Automation.AutomationProperties.SetItemStatus(pair.Value.Button, active ? "Current section" : "");
        }
        RefreshPreviews();
        _scroll.ScrollToVerticalOffset(_pageOffsets.GetValueOrDefault(name));
    }
    private NumberField Range(string name, Expression<Func<double>> expression, double min, double max, Action<double> write, bool appearance = true, double step = 1, string unit = "", double exponent = 1, double? sliderMax = null, double? sliderMin = null)
    {
        var read = expression.Compile(); var initial = SettingDefaults.Value(expression);
        var field = new NumberField(name, read, min, max, value => { write(value); Change(appearance); }, step, unit, initial, name == "Visible rows" ? 0 : 2, exponent, sliderMax, sliderMin);
        _numbers.Add(field); Row(name, field, () => Math.Abs(read() - initial) > .00001); _syncControls.Add(field.Sync);
        return field;
    }
    private void ColorField(string name, Func<string> read, Action<string> write, FrameworkElement? surface = null)
    {
        RgbColor DefaultColor()
        {
            var style = _settings.Snapshot(); string hex;
            if (name == "Shared background") { style.SharedBackgroundColor = ""; hex = ThemeColors.ResolvedBackground(style); }
            else if (name == "Accent") { style.AccentColor = ""; hex = ThemeColors.Resolve(style)["Accent"]; }
            else if (name == "Library background") { style.LibraryColor = ""; hex = ThemeColors.ResolvedBackground(style, false); }
            else { style.DockColor = ""; hex = ThemeColors.ResolvedBackground(style, true); }
            ColorValues.TryParse(hex, out var rgb); return rgb;
        }
        // Editing a shared color also changes the two surface inheritance settings.
        // Compare/restore must put back precisely those fields in a single update.
        Action CaptureSharedColor()
        {
            var value = read();
            var dockColor = _settings.DockColor; var dockPalette = _settings.DockPalette;
            var libraryColor = _settings.LibraryColor; var libraryPalette = _settings.LibraryPalette;
            return () =>
            {
                write(value);
                _settings.DockColor = dockColor; _settings.DockPalette = dockPalette;
                _settings.LibraryColor = libraryColor; _settings.LibraryPalette = libraryPalette;
                Change();
            };
        }
        var shared = name is "Shared background" or "Accent";
        var field = new ColorFieldControl(name, read, value => { if (!_sync) { write(value); Change(); } },
            () => { var rgb = DefaultColor(); return Color.FromRgb(rgb.R, rgb.G, rgb.B); }, _copyPreferenceText,
            shared ? () => _settings.HasColorOverrides : null, DefaultColor, shared ? CaptureSharedColor : null);
        _colors.Add(field); _syncControls.Add(() => field.Sync(true)); Row(name, field, () => read().Length > 0);
    }
}
