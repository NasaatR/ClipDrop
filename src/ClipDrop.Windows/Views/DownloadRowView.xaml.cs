using System;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ClipDrop.Windows.Services;

namespace ClipDrop.Windows.Views;

public partial class DownloadRowView : UserControl
{
    public static readonly RoutedEvent ShowFolderRequestedEvent = EventManager.RegisterRoutedEvent(nameof(ShowFolderRequested), RoutingStrategy.Bubble, typeof(RoutedEventHandler), typeof(DownloadRowView));
    public event RoutedEventHandler ShowFolderRequested { add => AddHandler(ShowFolderRequestedEvent, value); remove => RemoveHandler(ShowFolderRequestedEvent, value); }
    private int _thumbnailRevision;
    private string? _thumbnailPath;
    private double _measuredTextScale = -1;
    private ListBoxItem? _hoverParent;
    private ItemsControl? _hoverOwner;
    private bool _hooksAttached;
    private static readonly ImageSource SampleImage = MakeSample();
    public DownloadRowView()
    {
        InitializeComponent(); Loaded += (_, _) => {
            AttachHooks();
            LoadThumbnail(); FitName(); UpdateHover();
        };
        Timestamp.IsVisibleChanged += (_, _) => FitName();
        DataContextChanged += (_, _) => { if (IsLoaded) { LoadThumbnail(); FitName(); UpdateHover(); } else ResetFeedback(); };
        Unloaded += (_, _) => {
            _thumbnailRevision++; _thumbnailPath = null; Thumbnail.Source = null; ResetFeedback();
            DetachHooks();
        };
    }
    private void AttachHooks()
    {
        DetachHooks();
        _hooksAttached = true;
        DependencyPropertyDescriptor.FromProperty(TagProperty, typeof(Button)).AddValueChanged(FolderButton, FolderModeChanged);
        DependencyPropertyDescriptor.FromProperty(TagProperty, typeof(Grid)).AddValueChanged(RowContent, EmphasisChanged);
        DependencyObject? parent = this;
        while (parent is not null && parent is not ListBoxItem) parent = VisualTreeHelper.GetParent(parent);
        _hoverParent = parent as ListBoxItem;
        if (_hoverParent is not null) { _hoverParent.MouseEnter += HoverChanged; _hoverParent.MouseLeave += HoverChanged; _hoverParent.IsKeyboardFocusWithinChanged += FocusChanged; _hoverParent.Selected += SelectionChanged; _hoverParent.Unselected += SelectionChanged; }
        _hoverOwner = _hoverParent is null ? null : ItemsControl.ItemsControlFromItemContainer(_hoverParent);
        if (_hoverOwner is not null) { _hoverOwner.MouseEnter += HoverChanged; _hoverOwner.MouseLeave += HoverChanged; _hoverOwner.IsKeyboardFocusWithinChanged += FocusChanged; }
    }
    private void DetachHooks()
    {
        if (!_hooksAttached) return;
        _hooksAttached = false;
        DependencyPropertyDescriptor.FromProperty(TagProperty, typeof(Button)).RemoveValueChanged(FolderButton, FolderModeChanged);
        DependencyPropertyDescriptor.FromProperty(TagProperty, typeof(Grid)).RemoveValueChanged(RowContent, EmphasisChanged);
        if (_hoverOwner is not null) { _hoverOwner.MouseEnter -= HoverChanged; _hoverOwner.MouseLeave -= HoverChanged; _hoverOwner.IsKeyboardFocusWithinChanged -= FocusChanged; _hoverOwner = null; }
        if (_hoverParent is not null) { _hoverParent.MouseEnter -= HoverChanged; _hoverParent.MouseLeave -= HoverChanged; _hoverParent.IsKeyboardFocusWithinChanged -= FocusChanged; _hoverParent.Selected -= SelectionChanged; _hoverParent.Unselected -= SelectionChanged; _hoverParent = null; }
    }
    private void HoverChanged(object sender, System.Windows.Input.MouseEventArgs e) => UpdateHover();
    private void FocusChanged(object sender, DependencyPropertyChangedEventArgs e) => UpdateHover();
    private void SelectionChanged(object sender, RoutedEventArgs e) => UpdateHover();
    private void FolderModeChanged(object? sender, EventArgs e) { FitName(); UpdateHover(); }
    private void EmphasisChanged(object? sender, EventArgs e) { if (_measuredTextScale != Motion.TextScale) FitName(); UpdateHover(); }
    private void ResetFeedback()
    {
        Motion.ResetHover(PreviewGraphic); Motion.ResetDownloadText(FileName);
        foreach (var part in new FrameworkElement[] { RowContent, PreviewGraphic, NameArea }) { part.BeginAnimation(OpacityProperty, null); part.Opacity = 1; }
    }
    private void UpdateHover()
    {
        var active = _hoverParent is { } row && (row.IsMouseOver ||
            row.IsKeyboardFocusWithin && _hoverOwner?.IsMouseOver != true);
        Motion.RowHover(PreviewGraphic, active, lift: 0);
        Motion.DownloadText(FileName, active);
        var dim = !active && _hoverParent?.IsSelected != true && (_hoverOwner?.IsMouseOver == true || _hoverOwner?.IsKeyboardFocusWithin == true);
        // Feedback applies to labels and fallback glyphs. Actual image and
        // video pixels keep their original opacity and color on every row.
        if (DataContext is DownloadsWindow.Row { RowItem.ImageVisible: Visibility.Visible })
        {
            PreviewGraphic.BeginAnimation(OpacityProperty, null);
            PreviewGraphic.Opacity = 1;
        }
        else Motion.DownloadEmphasis(PreviewGraphic, dim);
        Motion.DownloadEmphasis(NameArea, dim);
        var showingAction = _hoverParent is { IsMouseOver: true } or { IsKeyboardFocusWithin: true };
        Timestamp.Opacity = showingAction && FolderButton.Tag is not true ? 0 : 1;
    }
    private void OnRowSizeChanged(object sender, SizeChangedEventArgs e) => FitName();
    private void FitName()
    {
        if (DataContext is not DownloadsWindow.Row row || NameArea.ActualWidth <= 0) return;
        double Measure(string text, TextBlock block) => new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(block.FontFamily, block.FontStyle, block.FontWeight, block.FontStretch), block.FontSize, Brushes.Black, VisualTreeHelper.GetDpi(this).PixelsPerDip).WidthIncludingTrailingWhitespace;
        var time = Timestamp.Visibility == Visibility.Visible ? Measure(row.Time, Timestamp) + 5 : 0;
        var action = FolderButton.Width + 3;
        var reserve = FolderButton.Tag is true ? time + action : Math.Max(time, action);
        // Measure the total, never the already shortened filename slot. A
        // narrow stack prioritizes the extension and the folder button.
        var total = RowContent.ColumnDefinitions[1].ActualWidth;
        var withBadge = row.RowItem.Badge.Length > 0 && total - reserve - BadgeSlot.Width >= 74;
        BadgeSlot.Visibility = withBadge ? Visibility.Visible : Visibility.Collapsed;
        var available = total - reserve - (withBadge ? BadgeSlot.Width : 0);
        var scale = 1 + Motion.TextScale; _measuredTextScale = Motion.TextScale;
        var width = Math.Max(0, Math.Min(Measure(row.File.Name, FileName) * scale + 1, available - 2));
        if (double.IsNaN(NameSlot.Width) || Math.Abs(NameSlot.Width - width) > .1) NameSlot.Width = width;
        if (double.IsNaN(FileName.Width) || Math.Abs(FileName.Width - width / scale) > .1) FileName.Width = width / scale;
    }
    private void OnFolder(object sender, RoutedEventArgs e)
    { e.Handled = true; RaiseEvent(new RoutedEventArgs(ShowFolderRequestedEvent, this)); }
    private async void LoadThumbnail()
    {
        try
        {
            var revision = ++_thumbnailRevision;
            if (DataContext is not DownloadsWindow.Row row)
            { _thumbnailPath = null; Thumbnail.Source = null; return; }
            // Revalidating the same path must not flash the fallback icon first.
            if (!string.Equals(_thumbnailPath, row.File.Path, StringComparison.OrdinalIgnoreCase)) { Thumbnail.Source = null; ExtensionBadge.Visibility = Visibility.Collapsed; }
            _thumbnailPath = row.File.Path;
            var media = row.RowItem.ImageVisible == Visibility.Visible;
            if (row.IsPreview && media) { Thumbnail.Source = SampleImage; return; }
            var bitmap = media ? await ThumbnailCache.Shared.Get(row.File.Path) : null;
            var shell = bitmap is null ? await ShellFileIcons.Get(row.File.Path, row.IsPreview) : null;
            if (!IsLoaded || revision != _thumbnailRevision || !ReferenceEquals(DataContext, row)) return;
            Thumbnail.Source = bitmap ?? shell?.Image;
            var extension = Path.GetExtension(row.File.Path).TrimStart('.').ToUpperInvariant();
            ExtensionLabel.Text = extension switch { "TORRENT" => "TOR", "MARKDOWN" => "MD", _ => extension.Length > 4 ? extension[..4] : extension };
            ExtensionBadge.Visibility = !media && (shell is null || shell.IsGeneric) && extension.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { }
    }
    private static ImageSource MakeSample()
    {
        var drawing = new DrawingGroup();
        drawing.Children.Add(new GeometryDrawing(new SolidColorBrush(Color.FromRgb(58, 105, 154)), null, new RectangleGeometry(new Rect(0, 0, 32, 32), 4, 4)));
        drawing.Children.Add(new GeometryDrawing(new SolidColorBrush(Color.FromRgb(116, 196, 171)), null, Geometry.Parse("M0,28 L12,10 L22,23 L27,16 L32,25 L32,32 L0,32Z")));
        drawing.Children.Add(new GeometryDrawing(new SolidColorBrush(Color.FromRgb(255, 201, 111)), null, new EllipseGeometry(new Point(24, 8), 3, 3)));
        var image = new DrawingImage(drawing); image.Freeze(); return image;
    }
}
