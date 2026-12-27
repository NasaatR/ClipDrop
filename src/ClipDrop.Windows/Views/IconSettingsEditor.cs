using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClipDrop.Core;
using ClipDrop.Windows.Services;

namespace ClipDrop.Windows.Views;

internal sealed class IconSettingsEditor
{
    public Button PasteButton => _paste;
    public SegmentedControl StyleSelector => _iconStyle;
    public ListBox Gallery { get; } = new() { BorderThickness = new Thickness(0), Background = Brushes.Transparent };
    public Border Toolbar { get; } = new() { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 6, 12, 8) };
    private readonly TextBlock _role = new() { FontWeight = FontWeights.SemiBold, FontSize = 13, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, FontSize = 11, Margin = new Thickness(0, 4, 0, 0) };
    private readonly AppIcon _selected = new() { Width = 25, Height = 25, Margin = new Thickness(0, 0, 7, 0) };
    private readonly Button _paste = new() { Content = "Paste image", ToolTip = "Replace the selected icon with an image from the clipboard · Ctrl+V" };
    private readonly Button _browse = new() { Content = "Choose file…" };
    private readonly Button _reset = new() { Content = "Use default", ToolTip = "Restore the built-in artwork for the selected icon" };
    private readonly SegmentedControl _iconStyle;
    private readonly Dictionary<string, (WrapPanel Row, Button Default, Image DefaultPreview, string DefaultAsset, Button Alternate, Image AlternatePreview, string AlternateAsset, Func<bool> IsAlternate)> _builtInStyles = new();
    private readonly ShelfSettings _settings;
    private readonly string _folder;
    private readonly Action _changed;
    private bool _busy;

    public IconSettingsEditor(ShelfSettings settings, string root, Action changed)
    {
        _settings = settings; _folder = Path.Combine(root, "icons"); _changed = changed;
        Toolbar.SetResourceReference(Border.BackgroundProperty, "Raised");
        Toolbar.SetResourceReference(Border.BorderBrushProperty, "ControlStroke");
        var toolbar = new StackPanel();
        Toolbar.Child = toolbar;
        var controls = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        toolbar.Children.Add(controls);
        var row = new DockPanel { MinWidth = 188, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(_selected, Dock.Left); row.Children.Add(_selected); row.Children.Add(_role); controls.Children.Add(row);
        var actions = new WrapPanel();
        _paste.SetResourceReference(Control.BackgroundProperty, "Selected");
        foreach (var action in new[] { _paste, _browse, _reset }) actions.Children.Add(action);
        controls.Children.Add(actions);
        _iconStyle = new SegmentedControl(
            "Icon style",
            new[] { "Glass", "Line" },
            new[] { "Color glass", "Line (monochrome)" },
            _settings.UseMonochromeIcons ? "Line" : "Glass",
            new[] { "Default colored glass icon set", "Optional monochrome vector line icon set" });
        _iconStyle.SelectionChanged += value =>
        {
            var monochrome = value == "Line";
            if (_settings.UseMonochromeIcons == monochrome) return;
            _settings.UseMonochromeIcons = monochrome;
            _changed();
            Sync();
            _status.Text = monochrome ? "Monochrome line icons active" : "Color glass icons active";
        };
        var packRow = new WrapPanel { Margin = new Thickness(0, 5, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        var packLabel = new TextBlock { Text = "Built-in set", FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        packLabel.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        packRow.Children.Add(packLabel);
        packRow.Children.Add(_iconStyle);
        toolbar.Children.Add(packRow);
        AddStyles(toolbar, "Save", "Save clipboard", "Floppy disk", "Bookmark", IconAssets.SaveBookmark,
            () => _settings.UseSaveBookmarkIcon, value => _settings.UseSaveBookmarkIcon = value);
        AddStyles(toolbar, "Downloads", "Downloads", "Down arrow", "Folder + arrow", IconAssets.DownloadsFolder,
            () => _settings.UseDownloadsFolderIcon, value => _settings.UseDownloadsFolderIcon = value);
        _status.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        var statusStyle = new Style(typeof(TextBlock));
        var empty = new DataTrigger { Binding = new System.Windows.Data.Binding(nameof(TextBlock.Text)) { Source = _status }, Value = "" };
        empty.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Collapsed));
        statusStyle.Triggers.Add(empty);
        _status.Style = statusStyle;
        AutomationProperties.SetLiveSetting(_status, AutomationLiveSetting.Polite);
        toolbar.Children.Add(_status);

        var wrap = new FrameworkElementFactory(typeof(WrapPanel));
        Gallery.ItemsPanel = new ItemsPanelTemplate(wrap);
        ScrollViewer.SetHorizontalScrollBarVisibility(Gallery, ScrollBarVisibility.Disabled);
        ScrollViewer.SetVerticalScrollBarVisibility(Gallery, ScrollBarVisibility.Disabled);
        AutomationProperties.SetName(Gallery, "Customizable icons");
        Gallery.ItemContainerStyle = TileStyle();
        var primary = new[] { "Save", "Downloads", "Settings", "Library", "Keep", "Panels" };
        var roles = AppIcon.Roles.OrderBy(entry =>
        {
            var index = Array.IndexOf(primary, entry.Key);
            return index < 0 ? primary.Length : index;
        });
        foreach (var entry in roles)
        {
            var tile = new ListBoxItem { Tag = entry.Key, ToolTip = entry.Label };
            var body = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(3, 2, 3, 2) };
            body.Children.Add(new AppIcon { Kind = entry.Key, Width = 30, Height = 30, Margin = new Thickness(0, 2, 0, 4) });
            body.Children.Add(new TextBlock
            {
                Text = entry.Label, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center,
                FontSize = 11, LineHeight = 13, LineStackingStrategy = LineStackingStrategy.BlockLineHeight
            });
            tile.Content = body;
            AutomationProperties.SetName(tile, entry.Label);
            Gallery.Items.Add(tile);
        }
        Gallery.SelectionChanged += (_, _) => { _status.Text = ""; Sync(); };
        Gallery.SelectedIndex = 0;
        _paste.Click += async (_, _) => await Paste();
        _browse.Click += async (_, _) =>
        {
            var picker = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Choose an icon image", Filter = "Images|*.png;*.jpg;*.jpeg;*.webp;*.bmp;*.gif;*.ico;*.tif;*.tiff",
                CheckFileExists = true
            };
            if (picker.ShowDialog(Window.GetWindow(Toolbar)) == true)
            {
                var file = picker.FileName;
                await Replace(() => IconAssets.PrepareFile(file));
            }
        };
        _reset.Click += (_, _) =>
        {
            if (Gallery.SelectedItem is not ListBoxItem { Tag: string key } || !_settings.PngIcons.Remove(key)) return;
            _changed(); Sync(); _status.Text = _settings.UseMonochromeIcons ? "Line icon restored" : "Glass icon restored";
        };
        Gallery.PreviewKeyDown += OnPasteKey;
        Toolbar.PreviewKeyDown += OnPasteKey;
        Sync();
    }

    public void SelectDownloads()
    {
        var tile = Gallery.Items.OfType<ListBoxItem>().First(item => Equals(item.Tag, "Downloads"));
        Gallery.SelectedItem = tile;
        tile.Dispatcher.BeginInvoke(() =>
        {
            if (tile.IsVisible) tile.BringIntoView();
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void AddStyles(Panel toolbar, string role, string roleLabel, string defaultLabel, string alternateLabel,
        string alternateAsset, Func<bool> isAlternate, Action<bool> setAlternate)
    {
        var row = new WrapPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 5, 0, 0) };
        var defaultOption = Add(defaultLabel, role, false);
        var alternateOption = Add(alternateLabel, alternateAsset, true);
        _builtInStyles.Add(role, (row, defaultOption.Button, defaultOption.Preview, role, alternateOption.Button, alternateOption.Preview, alternateAsset, isAlternate));
        toolbar.Children.Add(row);

        (Button Button, Image Preview) Add(string label, string asset, bool alternate)
        {
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            var preview = new Image
            {
                Source = IconAssets.Default(asset, _settings.UseMonochromeIcons), Width = 19, Height = 19, Margin = new Thickness(0, 0, 6, 0),
                IsHitTestVisible = false
            };
            content.Children.Add(preview);
            content.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
            var button = new Button { Content = content, ToolTip = "Use this built-in icon for " + roleLabel };
            AutomationProperties.SetName(button, label);
            button.Click += (_, _) =>
            {
                if (!_settings.PngIcons.Remove(role) && isAlternate() == alternate) return;
                setAlternate(alternate);
                _changed();
                Sync();
                _status.Text = label + " applied to " + roleLabel;
            };
            row.Children.Add(button);
            return (button, preview);
        }
    }

    private static void MarkStyle(Button button, bool selected)
    {
        var status = selected ? "Current style" : "";
        if (AutomationProperties.GetItemStatus(button) == status) return;
        if (selected) button.SetResourceReference(Control.BackgroundProperty, "Selected");
        else button.ClearValue(Control.BackgroundProperty);
        AutomationProperties.SetItemStatus(button, status);
    }

    private async void OnPasteKey(object sender, KeyEventArgs e)
    {
        var key = Shortcuts.Read(e);
        if (key != Key.V || !Shortcuts.Control(Keyboard.Modifiers) || e.IsRepeat || Keyboard.FocusedElement is TextBox) return;
        e.Handled = true;
        await Paste();
    }

    public void Sync()
    {
        var builtInLabel = _settings.UseMonochromeIcons ? "Line icon" : "Glass icon";
        _iconStyle.Select(_settings.UseMonochromeIcons ? "Line" : "Glass");
        _iconStyle.IsEnabled = !_busy;
        foreach (ListBoxItem item in Gallery.Items)
        {
            var status = _settings.PngIcons.ContainsKey((string)item.Tag) ? "Custom image" : builtInLabel;
            if (AutomationProperties.GetItemStatus(item) != status) AutomationProperties.SetItemStatus(item, status);
        }
        if (Gallery.SelectedItem is not ListBoxItem { Tag: string key } selected) return;
        _selected.Kind = key;
        var custom = _settings.PngIcons.ContainsKey(key);
        _role.Text = AutomationProperties.GetName(selected) + (custom ? "  ·  Custom image" : "  ·  " + builtInLabel);
        _reset.IsEnabled = !_busy && custom;
        _paste.IsEnabled = _browse.IsEnabled = Gallery.IsEnabled = !_busy;
        foreach (var (role, styles) in _builtInStyles)
        {
            styles.Row.Visibility = key == role ? Visibility.Visible : Visibility.Collapsed;
            if (key != role) continue;
            styles.DefaultPreview.Source = IconAssets.Default(styles.DefaultAsset, _settings.UseMonochromeIcons);
            styles.AlternatePreview.Source = IconAssets.Default(styles.AlternateAsset, _settings.UseMonochromeIcons);
            styles.Default.IsEnabled = styles.Alternate.IsEnabled = !_busy;
            var alternate = styles.IsAlternate();
            MarkStyle(styles.Default, !custom && !alternate);
            MarkStyle(styles.Alternate, !custom && alternate);
        }
    }

    private async Task Paste()
    {
        if (_busy) return;
        try
        {
            var data = Clipboard.GetDataObject();
            if (data is null) throw new InvalidDataException("The clipboard is empty.");
            foreach (var format in new[] { "PNG", "image/png" })
            {
                if (!data.GetDataPresent(format, false)) continue;
                var bytes = data.GetData(format, false) switch
                {
                    byte[] array => array,
                    Stream stream => ImageFiles.ReadStream(stream),
                    _ => null
                };
                if (bytes is null) continue;
                await Replace(() => IconAssets.PrepareBytes(bytes));
                return;
            }
            if (data.GetData(DataFormats.Bitmap) is BitmapSource bitmap)
            {
                if ((long)bitmap.PixelWidth * bitmap.PixelHeight > 64_000_000)
                    throw new InvalidDataException("Choose an image up to 64 megapixels.");
                var frozen = bitmap.IsFrozen ? bitmap : (BitmapSource)bitmap.GetAsFrozen();
                await Replace(() => frozen);
                return;
            }
            if (data.GetData(DataFormats.FileDrop) is string[] { Length: 1 } images && MediaFiles.IsImage(images[0]))
            {
                // Leave file probing and decoding to the worker. Only the copied path leaves the STA.
                var file = images[0];
                await Replace(() => IconAssets.PrepareFile(file));
                return;
            }
            throw new InvalidDataException("Copy an image or a single image file, then click Paste image.");
        }
        catch (ExternalException) { _status.Text = "Clipboard busy · click Paste image again"; }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        { _status.Text = ex.Message; }
    }

    private async Task Replace(Func<BitmapSource> prepare)
    {
        if (_busy || Gallery.SelectedItem is not ListBoxItem { Tag: string key } selected) return;
        var lastHash = _settings.PngIcons.GetValueOrDefault(key);
        _busy = true; Sync();
        _status.Text = "Preparing image…";
        try
        {
            var asset = await Task.Run(() => IconAssets.Install(_folder, prepare()));
            if (!Gallery.IsLoaded) return;
            if (_settings.PngIcons.GetValueOrDefault(key) != lastHash)
            { _status.Text = "Icon changed while preparing · paste again to replace it"; return; }
            IconAssets.Adopt(asset.Hash, asset.Preview);
            _settings.PngIcons[key] = asset.Hash;
            _changed();
            _status.Text = AutomationProperties.GetName(selected) + " updated";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { _status.Text = "Could not update icon · " + ex.Message; }
        finally { _busy = false; Sync(); }
    }

    private static Style TileStyle()
    {
        var style = new Style(typeof(ListBoxItem));
        style.Setters.Add(new Setter(FrameworkElement.WidthProperty, 96d));
        style.Setters.Add(new Setter(FrameworkElement.HeightProperty, 76d));
        style.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(0, 0, 6, 6)));
        var face = new FrameworkElementFactory(typeof(Border), "Tile");
        face.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
        face.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        face.SetResourceReference(Border.BackgroundProperty, "Raised");
        face.SetResourceReference(Border.BorderBrushProperty, "Stroke");
        face.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
        var template = new ControlTemplate(typeof(ListBoxItem)) { VisualTree = face };
        void State(DependencyProperty property, DependencyProperty target, string color)
        {
            var trigger = new Trigger { Property = property, Value = true };
            trigger.Setters.Add(new Setter(target, new DynamicResourceExtension(color), "Tile"));
            template.Triggers.Add(trigger);
        }
        State(UIElement.IsMouseOverProperty, Border.BackgroundProperty, "Hover");
        State(Selector.IsSelectedProperty, Border.BackgroundProperty, "Selected");
        State(Selector.IsSelectedProperty, Border.BorderBrushProperty, "Accent");
        State(UIElement.IsKeyboardFocusWithinProperty, Border.BorderBrushProperty, "Accent");
        style.Setters.Add(new Setter(Control.TemplateProperty, template));
        return style;
    }
}
