using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using ClipDrop.Core;
using ClipDrop.Windows.Services;

namespace ClipDrop.Windows.Views;

// Persistent, synthetic 1:1 sample. Never watches folders, launches files or
// participates in clipboard/OLE; actual row visuals are shared with Downloads.
public sealed class DownloadsPreview : Border
{
    private readonly Border _surface = new() { CornerRadius = new CornerRadius(12), Padding = new Thickness(8), BorderThickness = new Thickness(1) };
    private readonly ListBox _files = new() { IsTabStop = false, SelectionMode = SelectionMode.Extended, BorderThickness = new Thickness(0), Background = Brushes.Transparent };
    private readonly Border _icon = new() { Name = "PreviewDownloadsIcon", CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 6, 0, 0) };
    private readonly AppIcon _glyph = new() { Kind = "Downloads" };
    private readonly TextBlock _summary = new() { FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 5) };
    private readonly TextBlock _feedback = new() { Text = "Sample files · folder button previews the action", FontSize = 10.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
    private readonly ScrollViewer _viewport = new() { Name = "DownloadsSampleViewport", HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 260 };
    private readonly StackPanel _sample = new() { HorizontalAlignment = HorizontalAlignment.Left };
    private readonly CheckBox _top = new() { Content = "Preview icon at top", FontSize = 11, Margin = new Thickness(0, 1, 0, 4), ToolTip = "Preview only · Auto follows the real icon position" };
    private readonly DownloadFile[] _examples;
    private ShelfSettings? _settings;
    private bool? _opensDown;
    private DownloadsSize _size;
    private bool _sampleScrollQueued;
    public ListBox Files => _files;
    public string Summary => _summary.Text;
    public DownloadsPreview()
    {
        Padding = new Thickness(10, 6, 10, 8); Margin = new Thickness(18, 0, 18, 8); CornerRadius = new CornerRadius(9);
        SetResourceReference(BackgroundProperty, "Raised");
        _surface.SetResourceReference(BackgroundProperty, "Surface"); _surface.SetResourceReference(BorderBrushProperty, "Stroke");
        _icon.SetResourceReference(BackgroundProperty, "Surface"); _icon.SetResourceReference(BorderBrushProperty, "Stroke"); _icon.Child = _glyph; _glyph.SetResourceReference(ArtworkClip.RadiusProperty, "ArtworkCorners");
        _summary.SetResourceReference(TextBlock.ForegroundProperty, "Muted"); _feedback.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        var root = new StackPanel(); Child = root;
        root.Children.Add(_summary); root.Children.Add(_top);
        _top.Click += (_, _) => { if (_settings is not null) Apply(_settings); };
        // Only constrain the preview viewport, not the 1:1 row width. At a small
        // window or extreme width the preview can scroll instead of clipping.
        var body = new StackPanel(); body.Children.Add(new TextBlock { Text = "Downloads", FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(3, 0, 0, 5) });
        _files.SetResourceReference(ItemsControl.ItemContainerStyleProperty, "DownloadRowStyle");
        _files.Resources[typeof(ScrollBar)] = FindResource("DownloadsScrollBarStyle");
        var template = new DataTemplate(); template.VisualTree = new FrameworkElementFactory(typeof(DownloadRowView)); _files.ItemTemplate = template;
        var names = new[] { "Mosaic_campaign_moodboard_references_final_v12.webp", "Project layout.fig", "Product presentation.pdf", "Motion_study_vertical_1080x1920_v07.mp4", "Source_images_approved_2026-11-14.tar.gz", "Notes.txt" };
        _examples = names.Select((name, i) => new DownloadFile(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ClipDrop-preview", name), name, 184320 + i * 50000, DateTimeOffset.Now.AddMinutes(-i * 6))).ToArray();
        _files.AddHandler(DownloadRowView.ShowFolderRequestedEvent, new RoutedEventHandler((_, e) => { e.Handled = true; _feedback.Text = "Preview only · a real row opens its containing folder"; }));
        body.Children.Add(_files); _surface.Child = body;
        _viewport.Content = _sample; root.Children.Add(_viewport); root.Children.Add(_feedback);
    }
    public void Fit(double settingsHeight)
    {
        _viewport.MaxHeight = Math.Clamp(settingsHeight - 400, 80, 260); FitSample();
    }
    private void FitSample()
    {
        if (_size.RowStride <= 0) return;
        // Keep the icon visible beside the sample journey whenever one row fits;
        // only the smallest extreme needs vertical preview scrolling.
        var rows = Math.Clamp((int)Math.Floor((_viewport.MaxHeight - _size.IconSize - 45) / _size.RowStride), 1, 3);
        _files.Height = rows * _size.RowStride;
    }
    public void Apply(ShelfSettings settings)
    {
        _settings = settings; Appearance.Apply(settings, this, true);
        var down = DownloadsGeometry.Place(settings, 1200, 900, new(1100, _top.IsChecked == true ? 70 : 820)).OpensDown;
        var reordered = _opensDown != down;
        if (reordered)
        {
            _opensDown = down; _sample.Children.Clear();
            _icon.Margin = down ? new Thickness(0, 0, 0, 6) : new Thickness(0, 6, 0, 0);
            if (down) { _sample.Children.Add(_icon); _sample.Children.Add(_surface); }
            else { _sample.Children.Add(_surface); _sample.Children.Add(_icon); }
            _files.ItemsSource = DownloadsGeometry.Order(_examples, down).Select(f => new DownloadsWindow.Row(f, preview: true)).ToArray();
        }
        var previous = _size;
        var size = _size = DownloadsPresentation.Apply(this, settings);
        _surface.Width = size.Width - 20; // Floating Details has 10-DIP side margins.
        FitSample();
        _icon.Width = _icon.Height = size.IconSize;
        _icon.CornerRadius = new CornerRadius(SurfaceSizing.DownloadsCorner(settings));
        _glyph.Width = _glyph.Height = SurfaceSizing.PanelGlyph(size.IconSize);
        if ((reordered || previous != size) && !_sampleScrollQueued)
        {
            _sampleScrollQueued = true;
            Dispatcher.BeginInvoke(() =>
            {
                _sampleScrollQueued = false;
                if (_files.Items.Count > 0)
                    _files.ScrollIntoView(_files.Items[_opensDown == true ? 0 : _files.Items.Count - 1]);
            }, System.Windows.Threading.DispatcherPriority.Loaded);
        }
        var summary = $"Preview · {size.Rows} rows · {size.Width:0} px wide";
        if (_summary.Text != summary) _summary.Text = summary;
    }
}
