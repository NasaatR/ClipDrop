using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Windows.Threading;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using ClipDrop.Core;
using ClipDrop.Windows.Services;
namespace ClipDrop.Windows.Views;

// The exact same dock surface renders in the floating window and Settings preview.
public partial class DockStrip : UserControl
{
    public event RoutedEventHandler? SaveRequested, ClearRequested, LibraryRequested, PinRequested, PinLoaded, ImageLoaded, KeepRequested, SelectionRequested, DoneRequested;
    public event MouseButtonEventHandler? PinDown, PinUp, PinMenu, PinAuxDown, AppendRequested;
    public event MouseEventHandler? PinMove;
    private readonly ObservableCollection<ItemRow> _rows = new();
    private double _slot = 40;
    private int _capacity;
    private ItemRow? _cue;
    private long _lastScroll;
    private string _surfaceSignature = "";
    private static readonly Brush ExpandedHitArea = CreateHitArea();
    private static Brush CreateHitArea()
    {
        var brush = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));
        brush.Freeze();
        return brush;
    }
    private readonly RectangleGeometry _revealClip = new();
    private int _surfaceRevision;
    private Rect _surfaceTarget = Rect.Empty;
    private double _radiusTarget;
    private bool _measuringPreview;
    private bool _softMotion;
    private bool _middleSavePressed;
    public bool FitCompactPreview { get; set; }
    public bool IsCompact { get; private set; }
    public bool OpensLeft { get; private set; }
    public double SaveCenter => SaveButton.TranslatePoint(new Point(SaveButton.ActualWidth / 2, 0), this).X;
    public void SetOpensLeft(bool left)
    {
        if (OpensLeft == left) return;
        OpensLeft = left;
        // Reorder controls, never mirror text/thumbnails or the logical pin list.
        DockLine.Children.Clear();
        if (left) { DockLine.Children.Add(Details); DockLine.Children.Add(SaveButton); }
        else { DockLine.Children.Add(SaveButton); DockLine.Children.Add(Details); }
        var children = Details.Children.Cast<UIElement>().Reverse().ToArray();
        Details.Children.Clear(); foreach (var child in children) Details.Children.Add(child);
        UpdateLayout(); SurfaceSize(false);
    }
    public DockStrip()
    {
        void Settle() { if (_revealClip.HasAnimatedProperties) SurfaceSize(false); }
        Loaded += (_, _) => Motion.Settling += Settle;
        Unloaded += (_, _) => Motion.Settling -= Settle;
        InitializeComponent(); PinnedItems.ItemsSource = _rows;
        Stage.SizeChanged += (_, _) => SurfaceSize(false);
        SaveButton.SizeChanged += (_, _) => SurfaceSize(false);
        Loaded += (_, _) => SurfaceSize(false);
    }

    private void SurfaceSize(bool animate)
    {
        if (_measuringPreview || SaveButton.ActualWidth <= 0 || Stage.ActualWidth <= 0) return;
        var full = new Rect(Stage.RenderSize);
        var center = SaveButton.TranslatePoint(new Point(SaveButton.ActualWidth / 2, SaveButton.ActualHeight / 2), Stage);
        var tile = new Rect(center.X - SaveButton.ActualWidth / 2, center.Y - SaveButton.ActualHeight / 2,
            SaveButton.ActualWidth, SaveButton.ActualHeight);
        var target = IsCompact ? tile : full;
        var trayRadius = Surface.CornerRadius.TopLeft;
        var tileRadius = TryFindResource("DockTileCorners") is CornerRadius corners ? corners.TopLeft : 0;
        var radius = Math.Min(IsCompact ? tileRadius : trayRadius, target.Height / 2);
        var moving = _revealClip.HasAnimatedProperties;
        if (!animate && moving && Motion.Allowed && _surfaceTarget == target && _radiusTarget == radius) return;

        var from = Stage.Clip == _revealClip ? _revealClip.Rect : full;
        var radiusFrom = Stage.Clip == _revealClip ? _revealClip.RadiusX : trayRadius;
        var trayOpacity = Surface.IsVisible ? Surface.Opacity : 0;
        var detailsOpacity = Details.IsVisible ? Details.Opacity : 0;
        var opacity = IsCompact ? 0d : 1d;
        var revision = ++_surfaceRevision;
        _surfaceTarget = target;
        _radiusTarget = radius;
        Stage.Clip = _revealClip;

        void Settle()
        {
            if (revision != _surfaceRevision) return;
            _revealClip.Rect = target;
            _revealClip.RadiusX = _revealClip.RadiusY = radius;
            _revealClip.BeginAnimation(RectangleGeometry.RectProperty, null);
            _revealClip.BeginAnimation(RectangleGeometry.RadiusXProperty, null);
            _revealClip.BeginAnimation(RectangleGeometry.RadiusYProperty, null);
            Surface.Opacity = Details.Opacity = opacity;
            Surface.BeginAnimation(OpacityProperty, null);
            Details.BeginAnimation(OpacityProperty, null);
            Surface.Visibility = IsCompact ? Visibility.Hidden : Visibility.Visible;
            Details.Visibility = IsCompact
                ? (FitCompactPreview ? Visibility.Collapsed : Visibility.Hidden)
                : Visibility.Visible;
            Stage.Clip = IsCompact ? _revealClip : null;
        }

        if ((!animate && !moving) || !Motion.Allowed ||
            (from == target && radiusFrom == radius && trayOpacity == opacity && detailsOpacity == opacity))
        {
            Settle();
            return;
        }

        Surface.Visibility = Details.Visibility = Visibility.Visible;
        var duration = TimeSpan.FromMilliseconds(Motion.DurationMs * (IsCompact ? .82 : 1));
        KeySpline Curve()
        {
            if (_softMotion) return new KeySpline(.32, .08, .34, 1);
            return IsCompact ? new KeySpline(.34, 0, .48, 1) : new KeySpline(.16, .82, .26, 1);
        }
        DoubleAnimationUsingKeyFrames Blend(double start, double end)
        {
            var animation = new DoubleAnimationUsingKeyFrames { Duration = duration };
            animation.KeyFrames.Add(new DiscreteDoubleKeyFrame(start, KeyTime.FromPercent(0)));
            animation.KeyFrames.Add(new SplineDoubleKeyFrame(end, KeyTime.FromPercent(1), Curve()));
            return animation;
        }

        // Start at the currently painted frame so changing direction keeps both
        // the Save anchor and the rounded edge continuous.
        var reveal = new RectAnimationUsingKeyFrames { Duration = duration };
        reveal.KeyFrames.Add(new DiscreteRectKeyFrame(from, KeyTime.FromPercent(0)));
        reveal.KeyFrames.Add(new SplineRectKeyFrame(target, KeyTime.FromPercent(1), Curve()));
        reveal.Completed += (_, _) => Settle();
        _revealClip.BeginAnimation(RectangleGeometry.RectProperty, reveal);
        _revealClip.BeginAnimation(RectangleGeometry.RadiusXProperty, Blend(radiusFrom, radius));
        _revealClip.BeginAnimation(RectangleGeometry.RadiusYProperty, Blend(radiusFrom, radius));
        Surface.BeginAnimation(OpacityProperty, Blend(trayOpacity, opacity));
        Details.BeginAnimation(OpacityProperty, Blend(detailsOpacity, opacity));
    }

    public void SetCompact(bool compact)
    {
        if (IsCompact == compact) return;
        IsCompact = compact;
        Stage.Background = compact ? null : ExpandedHitArea;
        SaveButton.SetResourceReference(BackgroundProperty, compact ? "Surface" : "Selected");
        Details.IsHitTestVisible = !compact;
        var expandedFromCollapsed = false;
        if (!compact && Details.Visibility == Visibility.Collapsed)
        {
            Details.Visibility = Visibility.Visible;
            _measuringPreview = true;
            try { UpdateLayout(); }
            finally { _measuringPreview = false; }
            expandedFromCollapsed = true;
        }
        if (expandedFromCollapsed && SaveButton.ActualWidth > 0 && Stage.ActualWidth > 0)
        {
            var center = SaveButton.TranslatePoint(new Point(SaveButton.ActualWidth / 2, SaveButton.ActualHeight / 2), Stage);
            _revealClip.Rect = new Rect(center.X - SaveButton.ActualWidth / 2, center.Y - SaveButton.ActualHeight / 2, SaveButton.ActualWidth, SaveButton.ActualHeight);
        }
        SurfaceSize(true);
    }

    public void Apply(ShelfSettings settings)
    {
        Appearance.Apply(settings, this, true);
        _softMotion = settings.MotionStyle == "Soft";
        if (!Motion.Allowed && _revealClip.HasAnimatedProperties) SurfaceSize(false);
        var signature = string.Join("|", settings.DockButtonSize, settings.DockSpacing, settings.DockRadius, settings.DockTileRadius, settings.IconArtworkRadius, settings.DockOpacity,
            ((SolidColorBrush)FindResource("Surface")).Color, ((SolidColorBrush)FindResource("Ink")).Color);
        if (_surfaceSignature == signature) return;
        _surfaceSignature = signature;
        var buttonSize = SurfaceSizing.DockButton(settings);
        Resources["DockSize"] = buttonSize;
        Resources["DockGlyphSize"] = SurfaceSizing.PanelGlyph(buttonSize);
        Resources["DockThumbnailSize"] = SurfaceSizing.ClipThumbnail(buttonSize);
        _slot = (double)Resources["DockSize"] + Appearance.Bound(settings.DockSpacing, 0, 24, 4);
        Resources["DockSlot"] = _slot;
        Resources["DockGap"] = new Thickness(Appearance.Bound(settings.DockSpacing, 0, 24, 4) / 2);
        Resources["DockTileCorners"] = new CornerRadius(SurfaceSizing.DockCorner(settings));
        Resources["ArtworkCorners"] = settings.IconArtworkRadius;
        Resources["DockRadius"] = new CornerRadius(Appearance.Bound(settings.DockRadius, 0, 36, SurfaceSizing.DefaultTrayRadius));
        var bg = ((SolidColorBrush)FindResource("Surface")).Color;
        bg.A = (byte)Math.Round(255 * Appearance.Bound(settings.DockOpacity, 0, 100, 100) / 100);
        var background = new SolidColorBrush(bg); background.Freeze(); Resources["DockBackground"] = background;
        var ink = ((SolidColorBrush)FindResource("Ink")).Color; ink.A = 28;
        var outline = new SolidColorBrush(ink); outline.Freeze(); Resources["DockOutline"] = outline;
        SetCapacity(_capacity);
        SurfaceSize(false);
    }
    public void SetPins(IEnumerable<ShelfItem> pins, int capacity)
        => SetTiles(pins.Select(i => new DockTile(i.Id, null, new[] { i })), capacity);
    public void SetTiles(IEnumerable<DockTile> pins, int capacity)
    {
        var all = pins.ToArray();
        var ids = all.Select(i => i.Key).ToHashSet();
        for (var i = _rows.Count - 1; i >= 0; i--) if (!ids.Contains(_rows[i].Key)) _rows.RemoveAt(i);
        var inserted = false;
        var lookup = _rows.ToDictionary(r => r.Key);
        for (var i = 0; i < all.Length; i++)
        {
            if (i < _rows.Count && _rows[i].Key == all[i].Key) { _rows[i].SetTile(all[i]); continue; }
            lookup.TryGetValue(all[i].Key, out var existing);
            if (existing is not null) { existing.SetTile(all[i]); _rows.Move(_rows.IndexOf(existing), i); }
            else { var row = new ItemRow(all[i].Items[0]); row.SetTile(all[i]); _rows.Insert(i, row); inserted = true; }
        }
        SetCapacity(capacity);
        if (inserted && _rows.Count > capacity)
            Dispatcher.BeginInvoke(() => { if (_rows.Count > 0) PinnedItems.ScrollIntoView(_rows[^1]); }, DispatcherPriority.Loaded);
        EmptyHint.Visibility = all.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }
    public void SetCapacity(int capacity)
    {
        _capacity = capacity;
        PinnedItems.Width = Math.Min(_rows.Count, capacity) * _slot;
        PinnedItems.Height = _slot + 2;
        var extra = _rows.Count - capacity;
        OverflowButton.Visibility = extra > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (extra > 0) OverflowButton.Content = "+" + extra;
    }
    public void SetSelection(IReadOnlySet<string> selected, bool mode)
    {
        foreach (var row in _rows) row.Selected = selected.Contains(row.Key);
        SelectedButton.Content = selected.Count + " selected";
        SelectedButton.Visibility = selected.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        DoneButton.Visibility = mode || selected.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyHint.Text = mode && _rows.Count == 0 ? "No clips to select" : "Drop here";
    }
    public void ShowInsertion(int? index)
    {
        var row = index is int position && _rows.Count > 0 ? _rows[Math.Clamp(position, 0, _rows.Count - 1)] : null;
        var mark = index >= _rows.Count ? 2 : 1;
        if (_cue == row && (row is null || row.DropMark == mark)) return;
        if (_cue is not null) _cue.DropMark = 0;
        _cue = row; if (row is not null) row.DropMark = mark;
    }
    public int? InsertionAt(Point point)
    {
        if (_rows.Count == 0)
        {
            var hint = PinnedItems.TranslatePoint(point, EmptyHint);
            return hint.X >= -8 && hint.X <= EmptyHint.ActualWidth + 8 && hint.Y >= -12 && hint.Y <= EmptyHint.ActualHeight + 12 ? 0 : null;
        }
        if (point.X < 0 || point.Y < 0 || point.X > PinnedItems.ActualWidth || point.Y > PinnedItems.ActualHeight) return null;
        if (FindScroll(PinnedItems) is { ScrollableWidth: > 0 } scroll && Environment.TickCount64 - _lastScroll > 90)
        {
            var direction = point.X < 18 ? -1 : point.X > PinnedItems.ActualWidth - 18 ? 1 : 0;
            if (direction != 0) { scroll.ScrollToHorizontalOffset(scroll.HorizontalOffset + direction * _slot); _lastScroll = Environment.TickCount64; }
        }
        var hit = PinnedItems.InputHitTest(point) as DependencyObject;
        while (hit is not null && hit is not ListBoxItem) hit = VisualTreeHelper.GetParent(hit);
        if (hit is ListBoxItem { DataContext: ItemRow row } container)
        {
            var local = PinnedItems.TranslatePoint(point, container);
            return _rows.IndexOf(row) + (local.X >= container.ActualWidth / 2 ? 1 : 0);
        }
        var offset = FindScroll(PinnedItems)?.HorizontalOffset ?? 0;
        return Math.Clamp((int)Math.Round((offset + point.X) / _slot), 0, _rows.Count);
    }
    public int PinIndex(int slot) => _rows.Take(slot).Sum(r => r.Members.Length);
    public ItemRow? CenterAt(Point point)
    {
        var hit = PinnedItems.InputHitTest(point) as DependencyObject;
        while (hit is not null && hit is not ListBoxItem) hit = VisualTreeHelper.GetParent(hit);
        if (hit is not ListBoxItem { DataContext: ItemRow row } container) return null;
        var local = PinnedItems.TranslatePoint(point, container);
        return local.Y >= 0 && local.Y <= container.ActualHeight && local.X >= container.ActualWidth * .28 && local.X <= container.ActualWidth * .72 ? row : null;
    }
    public void ShowStackTarget(ItemRow? target)
    {
        if (target is null) return;
        if (ReferenceEquals(_cue, target) && target.DropMark == 3) return;
        ShowInsertion(null); _cue = target; target.DropMark = 3;
    }
    private static ScrollViewer? FindScroll(DependencyObject node)
    {
        if (node is ScrollViewer viewer) return viewer;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++) if (FindScroll(VisualTreeHelper.GetChild(node, i)) is ScrollViewer child) return child;
        return null;
    }
    private void OnPinWheel(object sender, MouseWheelEventArgs e)
    {
        if (FindScroll(PinnedItems) is { ScrollableWidth: > 0 } scroll) { scroll.ScrollToHorizontalOffset(scroll.HorizontalOffset - Math.Sign(e.Delta) * _slot * 2); e.Handled = true; }
    }
    private void OnKeep(object sender, RoutedEventArgs e) => KeepRequested?.Invoke(sender, e);
    private void OnSelection(object sender, RoutedEventArgs e) => SelectionRequested?.Invoke(sender, e);
    private void OnSelectionRight(object sender, MouseButtonEventArgs e) { e.Handled = true; SelectionRequested?.Invoke(sender, new RoutedEventArgs()); }
    private void OnDone(object sender, RoutedEventArgs e) => DoneRequested?.Invoke(sender, e);
    private void OnAppend(object sender, MouseButtonEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0) return;
        if (AppendRequested is not null) { e.Handled = true; AppendRequested.Invoke(sender, e); }
    }
    private void OnSaveAuxDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Middle || ClearRequested is null) return;
        _middleSavePressed = true;
        e.Handled = true;
    }
    private void OnSaveLeave(object sender, MouseEventArgs e) => _middleSavePressed = false;
    private void OnSaveAuxUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Middle || !_middleSavePressed) return;
        _middleSavePressed = false;
        e.Handled = true;
        ClearRequested?.Invoke(sender, e);
    }
    private void OnSave(object sender, RoutedEventArgs e) => SaveRequested?.Invoke(sender, e);
    private void OnLibrary(object sender, RoutedEventArgs e) => LibraryRequested?.Invoke(sender, e);
    public void SetPanelName(string name, bool independent = false)
    {
        Body.ToolTip = name + " · double-click free space for Library · right-click for options · drag free space or Save to move";
        SaveButton.ToolTip = "Save to " + name + "\nClick: save clipboard or Figma selection · Middle-click: clear dock\nDrag: move · Right-click: add to last stack";
        PanelTitle.Text = name; PanelTitle.ToolTip = name;
        PanelTitle.Visibility = independent ? Visibility.Visible : Visibility.Collapsed;
    }
    private void OnPin(object sender, RoutedEventArgs e) => PinRequested?.Invoke(sender, e);
    private void OnPinLoaded(object sender, RoutedEventArgs e) => PinLoaded?.Invoke(sender, e);
    private void OnImageContext(object sender, DependencyPropertyChangedEventArgs e) { if (sender is Image { IsLoaded: true }) ImageLoaded?.Invoke(sender, new RoutedEventArgs()); }
    private void OnImageLoaded(object sender, RoutedEventArgs e) => ImageLoaded?.Invoke(sender, e);
    private void OnPinAuxDown(object sender, MouseButtonEventArgs e) => PinAuxDown?.Invoke(sender, e);
    private void OnPinMenu(object sender, MouseButtonEventArgs e) => PinMenu?.Invoke(sender, e);
    private void OnPinDown(object sender, MouseButtonEventArgs e) => PinDown?.Invoke(sender, e);
    private void OnPinUp(object sender, MouseButtonEventArgs e) => PinUp?.Invoke(sender, e);
    private void OnPinMove(object sender, MouseEventArgs e) => PinMove?.Invoke(sender, e);
}
