using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using ClipDrop.Core;
using ClipDrop.Windows.Services;
using ClipDrop.Windows.Views;

namespace ClipDrop.Windows;

// The existing shelf becomes the focused library. The session owns all mutable data.
public partial class MainWindow : Window
{
    public ShelfSession Session { get; }
    private readonly RowCollection _rows = new();
    private readonly System.Collections.Generic.Dictionary<string, ItemRow> _rowCache = new();
    private LibraryIndex? _index;
    private System.Collections.Generic.IReadOnlyList<ShelfItem>? _shown;
    private bool _refreshing;
    private double _rowSpacing = double.NaN;
    private readonly System.Windows.Threading.DispatcherTimer _searchDelay = new() { Interval = TimeSpan.FromMilliseconds(65) };
    private readonly System.Windows.Threading.DispatcherTimer _dragLeaveReset = new(System.Windows.Threading.DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(35) };
    private readonly ThumbnailCache _thumbnails = ThumbnailCache.Shared;
    private Point? _origin;
    private ItemRow? _pendingSingle;
    private bool _dragging;
    private Point? _batchOrigin;
    private DockWindow? _dock;
    public DockCoordinator? Docks { get; set; }
    private bool _placing;
    private bool _geometryHooked;
    private string _filter = "All";
    private string? PanelContext => _dock?.PanelId is string id && Session.State.Panels.Any(p => p.Id == id && p.ClosedUtc is null) ? id : null;
    private bool _updatingGroups;
    private ShelfItem? _editing;
    public Diagnostics DiagnosticLog => Session.Diagnostics;
    public MainWindow(StateStore store, ShelfState state, bool integration = true) : this(new ShelfSession(store, state)) { }
    public MainWindow(ShelfSession session)
    {
        Session = session;
        InitializeComponent();
        if (ContextMenu is not null)
        {
            PopupDismiss.Attach(ContextMenu, this);
            ContextMenu.Opened += (_, _) => {
                var saved = Session.State.Panels.SelectMany(p => p.ClipIds).ToHashSet();
                ClearOption.IsEnabled = Session.State.Items.Any(i => !i.HistoryOnly && !i.IsPinned && !saved.Contains(i.Id));
            };
        }
        var detachedOnDrag = false;
        _ = new WindowDrag(this, () => { detachedOnDrag = Session.State.Settings.LibraryFollowsDock; Session.State.Settings.LibraryFollowsDock = false; UpdateAttachment(); }, () => { var wasDetached = detachedOnDrag; detachedOnDrag = false; QueueGeometrySave(wasDetached); });
        ItemList.ItemsSource = _rows;
        _searchDelay.Tick += (_, _) => FlushSearch();
        _dragLeaveReset.Tick += (_, _) => ClearDropCue();
        IsVisibleChanged += (_, _) => {
            if (IsVisible) Refresh();
            else { _searchDelay.Stop(); ClearDropCue(); }
        };
        Session.Changed += OnSessionChanged;
        Session.StatusChanged += SetStatus;
        Session.PanelsRequested += OpenPanels;
        Loaded += (_, _) => {
            RestoreGeometry();
            if (_geometryHooked) return;
            _geometryHooked = true;
            LocationChanged += (_, _) => QueueGeometrySave();
            SizeChanged += (_, _) => { PositionNearDock(); QueueGeometrySave(); };
        };
        WindowPlacement.OnScaleChanged(this, () => {
            _placing = true;
            try { WindowPlacement.FitToMonitor(this); }
            finally { _placing = false; }
            PositionNearDock();
        });
        Closing += OnClosing;
        PreviewDragEnter += (_, _) => _dragLeaveReset.Stop();
        PreviewDragOver += (_, _) => _dragLeaveReset.Stop();
        DragLeave += (_, e) => {
            var point = e.GetPosition(this);
            if (point.X < 0 || point.Y < 0 || point.X > ActualWidth || point.Y > ActualHeight) ClearDropCue();
            else { _dragLeaveReset.Stop(); _dragLeaveReset.Start(); }
        };
        // The dock can run for the whole session without opening Library.
        // Build its index and rows only when the window first becomes visible.
        ApplyAppearance();
    }
    private void OnSessionChanged()
    {
        _index = null;
        _shown = null;
        Refresh();
    }
    public void AttachDock(DockWindow dock)
    {
        if (ReferenceEquals(_dock, dock)) return;
        if (_dock is not null) DetachDock(_dock);
        _dock = dock; _index = null;
        dock.LocationChanged += DockMoved; dock.SizeChanged += DockResized; dock.IsVisibleChanged += DockVisibility;
        PositionNearDock(); if (IsVisible) Refresh();
    }
    public void DetachDock(DockWindow dock)
    {
        if (!ReferenceEquals(_dock, dock)) return;
        dock.LocationChanged -= DockMoved; dock.SizeChanged -= DockResized; dock.IsVisibleChanged -= DockVisibility; _dock = null; _index = null;
        if (IsVisible) Refresh();
    }
    private void DockMoved(object? sender, EventArgs e) => PositionNearDock();
    private void DockResized(object sender, SizeChangedEventArgs e) => PositionNearDock();
    private void DockVisibility(object sender, DependencyPropertyChangedEventArgs e) => PositionNearDock();
    private void PositionNearDock()
    {
        if (_placing || !IsVisible || _dock?.IsVisible != true || !Session.State.Settings.LibraryFollowsDock) return;
        _placing = true;
        try { UpdateLayout(); WindowPlacement.Near(this, _dock); }
        finally { _placing = false; }
    }
    private void UpdateAttachment()
    {
        var follows = Session.State.Settings.LibraryFollowsDock;
        AttachOption.IsChecked = follows;
    }
    private void OnAttach(object sender, RoutedEventArgs e)
    {
        Session.State.Settings.LibraryFollowsDock = !Session.State.Settings.LibraryFollowsDock;
        Session.Change(); PositionNearDock();
    }
    public void ShowShelf()
    {
        Session.Paster?.CaptureTarget(); var opening = !IsVisible; Show(); if (!opening) Refresh(); PositionNearDock(); Activate();
        if (opening) Motion.Reveal(LibrarySurface);
    }
    public void OpenSettings() => OpenSettings(null);
    public void OpenSettings(string? section)
    {
        var existing = Application.Current.Windows.OfType<SettingsWindow>().FirstOrDefault();
        if (existing is not null)
        {
            if (section is not null) existing.ShowSection(section);
            existing.Activate();
            return;
        }
        Session.Paster?.CaptureTarget();
        var settings = new SettingsWindow(Session.State.Settings, Session.ChangeSettings, () => TrySave(), Session.Report, Session.Root, Docks, Session.BackupSnapshot, Session.CopyPreferenceText, Session, (Application.Current as App)?.DesktopCommands) { Owner = IsVisible ? this : null, WindowStartupLocation = IsVisible ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen };
        void StorageStatus(string _) => settings.SetStorageStatus(Session.StorageStatus);
        Session.StatusChanged += StorageStatus; settings.Closed += (_, _) => Session.StatusChanged -= StorageStatus;
        settings.SetStorageStatus(Session.StorageStatus);
        if (section is not null) settings.ShowSection(section);
        settings.Show();
    }
    public void OpenPanels(System.Collections.Generic.IReadOnlyList<ShelfItem>? clips = null)
    {
        Session.Paster?.CaptureTarget();
        var window = Application.Current.Windows.OfType<PanelsWindow>().FirstOrDefault();
        if (window is null)
        {
            window = new PanelsWindow(Session, Docks) { Owner = IsVisible ? this : null,
                WindowStartupLocation = IsVisible ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen };
            window.SetSource(PanelContext); window.OfferSelection(clips); window.Show();
        }
        else { window.SetSource(PanelContext); window.OfferSelection(clips); window.Activate(); }
    }
    private void OnPanels(object sender, RoutedEventArgs e) => OpenPanels(Selected());
    private static double Bound(double value, double min, double max, double fallback) => double.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;
    public void ApplyAppearance()
    {
        var settings = Session.State.Settings;
        Appearance.Apply(settings, this);
        UpdateAttachment(); PositionNearDock();
        Topmost = settings.AlwaysOnTop; TopOption.IsChecked = Topmost;
        FontSize = Bound(settings.FontSize, 10, 24, 13);
        var spacing = Bound(settings.RowSpacing, 0, 24, 4);
        if (_rowSpacing != spacing)
        {
            _rowSpacing = spacing;
            var style = new Style(typeof(ListBoxItem), (Style)Application.Current.FindResource(typeof(ListBoxItem)));
            style.Setters.Add(new Setter(MarginProperty, new Thickness(0, 0, 0, spacing))); style.Seal();
            ItemList.ItemContainerStyle = style;
        }
    }
    private LibraryIndex BuildIndex()
    {
        var panel = PanelContext;
        var index = new LibraryIndex(Session.State, Session.Pins(panel));
        _shown = null;
        foreach (var (id, row) in _rowCache)
        {
            if (!index.Contains(row.Item)) _rowCache.Remove(id);
            else row.Refresh();
        }
        _updatingGroups = true;
        try
        {
            var group = GroupFilter.SelectedIndex > 0 ? GroupFilter.SelectedItem as string : null;
            if (GroupFilter.ItemsSource is not string[] old || !old.SequenceEqual(index.Groups))
            {
                GroupFilter.ItemsSource = index.Groups;
                GroupFilter.SelectedIndex = group == null ? 0 : Math.Max(0, Array.IndexOf(index.Groups, group, 1));
            }
        }
        finally { _updatingGroups = false; }
        PinnedFilter.ToolTip = "Clips in " + Session.PanelName(panel);
        HistoryCapture.IsChecked = Session.State.Settings.AutoSaveClipboard;
        HistoryFilter.ToolTip = index.HistoryCount + " saved clips · used clips stay here";
        TrashFilter.Content = "Trash " + Session.State.Trash.Count;
        if (_editing is not null && !Session.State.Items.Contains(_editing)) { EditPanel.Visibility = Visibility.Collapsed; _editing = null; }
        return index;
    }

    private void Refresh(bool applyAppearance = true)
    {
        _searchDelay.Stop();
        if (ItemList is null || !IsVisible) return;
        if (applyAppearance) ApplyAppearance();
        var index = _index ??= BuildIndex();
        var isHistory = _filter == "History";
        var shareX = isHistory && HistorySource.SelectedIndex == 1;
        var group = GroupFilter.SelectedIndex > 0 ? GroupFilter.SelectedItem as string : null;
        var result = index.Filter(_filter, SearchBox.Text, group, shareX);
        if (!ReferenceEquals(_shown, result.Items))
        {
            var selected = ItemList.SelectedItems.Cast<ItemRow>().Select(r => r.Item.Id).ToHashSet();
            var next = new ItemRow[result.Items.Count];
            for (var i = 0; i < next.Length; i++)
            {
                var item = result.Items[i];
                if (!_rowCache.TryGetValue(item.Id, out var row)) _rowCache[item.Id] = row = new ItemRow(item);
                row.SetLibraryScope(_filter);
                next[i] = row;
            }
            _refreshing = true;
            try
            {
                _rows.Reconcile(next);
                if (selected.Count > 0)
                {
                    foreach (ItemRow row in ItemList.SelectedItems) selected.Remove(row.Item.Id);
                    if (selected.Count > 0)
                        foreach (var row in next)
                            if (selected.Contains(row.Item.Id)) ItemList.SelectedItems.Add(row);
                }
                _shown = result.Items;
            }
            finally { _refreshing = false; }
            UpdateSelection();
        }
        EmptyState.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyTitle.Text = result.IsFiltered ? (isHistory ? "No matching history" : "No matching items")
            : _filter switch { "Trash" => "Trash is empty", "History" => "History is empty", "Pinned" => "No pinned clips", _ => "Your library is ready" };
        EmptyHint.Text = result.IsFiltered ? "Try another search or filter" : _filter switch {
            "Trash" => "Removed clips can be restored here", "History" => "Saved clips appear here",
            "Pinned" => "Pin a clip to this panel with Ctrl+P", _ => "Files, images, links and text" };
        EmptyPasteHint.Visibility = !result.IsFiltered && _filter == "All" ? Visibility.Visible : Visibility.Collapsed;
        HistoryTools.Visibility = isHistory ? Visibility.Visible : Visibility.Collapsed;
        ClearHistoryButton.IsEnabled = isHistory && (shareX ? index.HasShareXHistory : index.HistoryCount != 0);
        AddHistoryButton.Visibility = isHistory ? Visibility.Visible : Visibility.Collapsed;
        RestoreButton.Visibility = _filter == "Trash" ? Visibility.Visible : Visibility.Collapsed;
        CountLabel.Text = result.IsFiltered ? $"{_rows.Count} / {result.Total}" : result.Total.ToString();
        SyncSearchChrome();
        if (_activeFilter == _filter) return;
        foreach (var button in new[] { AllFilter, PinnedFilter, HistoryFilter, TrashFilter })
        {
            var active = (string)button.Tag == _filter;
            button.SetResourceReference(BackgroundProperty, active ? "Selected" : "Raised");
            System.Windows.Automation.AutomationProperties.SetItemStatus(button, active ? "Selected filter" : "");
        }
        if (_activeFilter != null && IsVisible) Motion.FilterChanged(_rows.Count == 0 ? EmptyState : ItemList);
        _activeFilter = _filter;
    }
    private string? _activeFilter;
    internal void FlushSearch()
    {
        if (_searchDelay.IsEnabled) Refresh(false);
    }
    private System.Collections.Generic.List<ShelfItem> Selected() => ItemList?.SelectedItems.Cast<ItemRow>().Select(r => r.Item).ToList() ?? new();
    private void UpdateSelection()
    {
        var selected = Selected();
        ActiveActions.Visibility = _filter != "Trash" && selected.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        PasteButton.IsEnabled = selected.Count > 0;
        var figmaCount = selected.Count(ShelfSession.CanSendToFigma);
        SendFigmaButton.Visibility = _filter != "Trash" && figmaCount is > 0 and <= FigmaDelivery.MaximumImages ? Visibility.Visible : Visibility.Collapsed;
        DragSelectedButton.Content = "Drag " + selected.Count;
        RestoreButton.IsEnabled = selected.Count > 0;
    }
    private void SyncSearchChrome()
    {
        var hasQuery = SearchBox.Text.Length > 0;
        ClearSearchButton.Visibility = hasQuery ? Visibility.Visible : Visibility.Collapsed;
        SearchBox.Padding = new Thickness(8, 6, hasQuery ? 30 : 8, 6);
    }
    private void OnSelection(object sender, SelectionChangedEventArgs e) { if (!_refreshing) UpdateSelection(); }
    private void OnSearch(object sender, TextChangedEventArgs e)
    {
        SyncSearchChrome();
        _searchDelay.Stop();
        if (SearchBox.Text.Length == 0) Refresh(false);
        else if (IsVisible) _searchDelay.Start();
    }
    private void OnClearSearch(object sender, RoutedEventArgs e)
    {
        SearchBox.Clear();
        SearchBox.Focus();
    }
    private void ClearDropCue()
    {
        _dragLeaveReset.Stop();
        DropCue.Visibility = Visibility.Collapsed;
    }
    private void RestoreGeometry()
    {
        _placing = true;
        try
        {
            var settings = Session.State.Settings;
            var width = Appearance.Bound(settings.Width, 320, 900, 376);
            var height = Appearance.Bound(settings.Height, 300, 1000, 500);
            var layout = settings.LibraryLayout;
            if (!settings.LibraryFollowsDock && layout is not null && !string.IsNullOrWhiteSpace(layout.DisplayId) &&
                layout.OffsetX is double ox && layout.OffsetY is double oy && double.IsFinite(ox) && double.IsFinite(oy))
            {
                var displays = Docks?.Displays is { Count: > 0 } known ? known : new DisplayService().GetDisplays();
                var display = displays.FirstOrDefault(d => DockPlanning.Same(d.Id, layout.DisplayId));
                if (display is not null)
                {
                    WindowPlacement.RestoreOnDisplay(this, display, ox, oy, width, height);
                    return;
                }
            }
            WindowPlacement.Restore(this, settings.Left, settings.Top, width, height);
        }
        finally { _placing = false; }
    }
    private void QueueGeometrySave(bool forceDetached = false)
    {
        if (_placing || !IsVisible || WindowState != WindowState.Normal) return;
        if (!double.IsFinite(Width) || !double.IsFinite(Height) || !double.IsFinite(Left) || !double.IsFinite(Top)) return;
        var settings = Session.State.Settings;
        var changed = forceDetached;
        if (Math.Abs(settings.Width - Width) > 0.5 || Math.Abs(settings.Height - Height) > 0.5)
        {
            settings.Width = Width; settings.Height = Height; changed = true;
        }
        if (!settings.LibraryFollowsDock)
        {
            var displays = Docks?.Displays is { Count: > 0 } known ? known : new DisplayService().GetDisplays();
            var bounds = WindowPlacement.PixelBounds(this);
            var scale = WindowPlacement.Scale(this);
            var display = DockPlanning.DisplayForBounds(displays, settings.LibraryLayout?.DisplayId ?? "", bounds.Left, bounds.Top, bounds.Width, bounds.Height);
            if (display is not null)
            {
                var offsetX = (bounds.Left - display.Left) / scale;
                var offsetY = (bounds.Top - display.Top) / scale;
                var current = settings.LibraryLayout;
                if (current is null || !DockPlanning.Same(current.DisplayId, display.Id) ||
                    current.OffsetX is not double oldOx || current.OffsetY is not double oldOy ||
                    Math.Abs(oldOx - offsetX) > 0.5 || Math.Abs(oldOy - offsetY) > 0.5)
                {
                    settings.LibraryLayout = new DockLayout { DisplayId = display.Id, Enabled = true, Visible = true, OffsetX = offsetX, OffsetY = offsetY };
                    changed = true;
                }
            }
            if (settings.Left is not double oldLeft || settings.Top is not double oldTop ||
                Math.Abs(oldLeft - Left) > 0.5 || Math.Abs(oldTop - Top) > 0.5)
            {
                settings.Left = Left; settings.Top = Top; changed = true;
            }
        }
        if (changed) Session.Change(false);
    }
    public bool TrySave() => Session.TrySave();
    private void SetStatus(string text) => StatusLabel.Text = text;
    private void OnPaste(object sender, RoutedEventArgs e) => Collect(() => Session.SaveClipboard(false));
    private void Collect(Action capture)
    {
        var before = Session.State.Items.Select(i => i.Id).ToHashSet();
        capture();
        var added = Session.State.Items.Where(i => !before.Contains(i.Id)).Select(i => i.Id).ToArray();
        if (added.Length == 0) return;
        _filter = "All"; SearchBox.Clear(); GroupFilter.SelectedIndex = 0; Refresh();
        var rows = _rows.ToDictionary(r => r.Item.Id); _refreshing = true;
        try
        {
            ItemList.SelectedItems.Clear();
            foreach (var id in added) if (rows.TryGetValue(id, out var row)) ItemList.SelectedItems.Add(row);
        }
        finally { _refreshing = false; UpdateSelection(); }
        if (ItemList.SelectedItem is not null) ItemList.ScrollIntoView(ItemList.SelectedItem);
    }
    private void OnPasteSelected(object sender, RoutedEventArgs e) => Session.Paste(Selected());
    private void OnAddFiles(object sender, RoutedEventArgs e)
    {
        var picker = new Microsoft.Win32.OpenFileDialog { Multiselect = true, Title = "Add files to ClipDrop", Filter = "All files|*.*" };
        if (picker.ShowDialog(this) != true) return;
        try { Collect(() => Session.Add(picker.FileNames.Select(ShelfItem.FromPath).ToList(), false)); }
        catch (Exception ex) { Session.Error("Add files", ex); }
    }
    private void OnDragOver(object sender, DragEventArgs e)
    {
        _dragLeaveReset.Stop();
        try
        {
            var supported = Session.OwnDrag(e.Data) is not null || TransferService.Supports(e.Data);
            e.Effects = supported ? DragDropEffects.Copy : DragDropEffects.None;
            DropCue.Visibility = supported ? Visibility.Visible : Visibility.Collapsed;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            e.Effects = DragDropEffects.None;
            DropCue.Visibility = Visibility.Collapsed;
        }
        e.Handled = true;
    }
    private void OnDrop(object sender, DragEventArgs e)
    {
        ClearDropCue(); e.Handled = true; e.Effects = DragDropEffects.None;
        try
        {
            if (Session.OwnDrag(e.Data) is { } own)
            {
                own.InternalHandled = true; e.Effects = DragDropEffects.Copy;
                Session.Notify("Already in Library · clips kept"); return;
            }
            if (!TransferService.Supports(e.Data)) return;
            Collect(() => { if (Session.Capture(e.Data, false)) e.Effects = DragDropEffects.Copy; });
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { Session.Error("Drop", ex); }
    }
    private static ListBoxItem? Container(DependencyObject? node)
    {
        while (node is not null && node is not ListBoxItem) node = node is Visual ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node);
        return node as ListBoxItem;
    }
    private void OnItemAuxDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Middle || !Session.State.Settings.MiddleClickDeletes ||
            IsSelector(e.OriginalSource as DependencyObject) ||
            Container(e.OriginalSource as DependencyObject) is not { DataContext: ItemRow row }) return;
        e.Handled = true; _origin = null; _pendingSingle = null;
        if (_filter == "Trash") return;
        PopupDismiss.CloseAll();
        if (_filter == "History") Session.ForgetHistory(new[] { row.Item.Id });
        else Session.Remove(new System.Collections.Generic.List<ShelfItem> { row.Item });
    }
    private void OnItemDown(object sender, MouseButtonEventArgs e)
    {
        if (IsSelector(e.OriginalSource as DependencyObject)) { _origin = null; _pendingSingle = null; return; }
        if (_filter == "Trash" || Container(e.OriginalSource as DependencyObject) is null) { _origin = null; _pendingSingle = null; return; }
        _origin = e.GetPosition(ItemList); _pendingSingle = null;
        if (Container(e.OriginalSource as DependencyObject) is { IsSelected: true, DataContext: ItemRow row } && ItemList.SelectedItems.Count > 1 && Keyboard.Modifiers == ModifierKeys.None)
        { _pendingSingle = row; e.Handled = true; }
    }
    private void OnItemUp(object sender, MouseButtonEventArgs e)
    {
        if (_pendingSingle is not null) { ItemList.SelectedItems.Clear(); ItemList.SelectedItem = _pendingSingle; }
        _origin = null; _pendingSingle = null;
    }
    private void OnItemMove(object sender, MouseEventArgs e)
    {
        if (_dragging || e.LeftButton != MouseButtonState.Pressed || _origin is not Point start) return;
        var current = e.GetPosition(ItemList);
        if (Math.Abs(current.X - start.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(current.Y - start.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        _origin = null; _pendingSingle = null;
        StartDrag(ItemList);
    }
    private void StartDrag(DependencyObject source)
    {
        var selected = Selected().ToArray(); if (_dragging || selected.Length == 0 || _filter == "Trash") return;
        try
        {
            _dragging = true;
            using var transfer = Session.BeginDrag(selected);
            var result = DragDrop.DoDragDrop(source, transfer.Data, DragDropEffects.Copy);
            Session.CompleteDrag(transfer, result);
        }
        catch (Exception ex) { Session.Error("Drag", ex); }
        finally { _dragging = false; ClearDropCue(); }
    }
    private static bool IsSelector(DependencyObject? source)
    {
        while (source is not null && source is not ListBoxItem)
        { if (source is ButtonBase) return true; source = source is Visual ? VisualTreeHelper.GetParent(source) : LogicalTreeHelper.GetParent(source); }
        return false;
    }
    private void OnBatchDown(object sender, MouseButtonEventArgs e) => _batchOrigin = e.GetPosition(this);
    private void OnBatchUp(object sender, MouseButtonEventArgs e) => _batchOrigin = null;
    private void OnBatchMove(object sender, MouseEventArgs e)
    {
        if (_batchOrigin is not Point start || e.LeftButton != MouseButtonState.Pressed || _dragging) return;
        var point = e.GetPosition(this);
        if (Math.Abs(point.X - start.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(point.Y - start.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        _batchOrigin = null; ((Button)sender).ReleaseMouseCapture(); StartDrag((Button)sender);
    }
    private void OnDragHint(object sender, RoutedEventArgs e) => Session.SetStatus("Drag this button or any selected clip into your app");
    private void OnSelectAll(object sender, RoutedEventArgs e) => ItemList.SelectAll();
    private void OnLibraryMenu(object sender, RoutedEventArgs e)
    {
        ClipMenu.Show(ContextMenu, (FrameworkElement)sender, true);
    }
    private void OnSelectionMenu(object sender, RoutedEventArgs e)
    {
        var selected = Selected(); if (selected.Count == 0) return;
        Session.Paster?.CaptureTarget();
        ClipMenu.Show((_filter == "History" ? HistoryMenu(selected) : ClipMenu.Create(Session, selected, this, false, _filter == "Trash", EditItem, PanelContext)), (FrameworkElement)sender, true);
    }
    public void EditItem(ShelfItem item)
    {
        ShowShelf(); _filter = "All"; SearchBox.Clear(); GroupFilter.SelectedIndex = 0; Refresh();
        var row = _rows.FirstOrDefault(r => r.Item.Id == item.Id);
        if (row is null) return;
        ItemList.SelectedItems.Clear(); ItemList.SelectedItem = row; ItemList.ScrollIntoView(row); OnEdit(this, new RoutedEventArgs());
    }
    private void OnItemRightDown(object sender, MouseButtonEventArgs e)
    {
        if (Container(e.OriginalSource as DependencyObject) is not { DataContext: ItemRow row } container) return;
        if (!container.IsSelected) { ItemList.SelectedItems.Clear(); ItemList.SelectedItem = row; }
    }
    private void OnClipMenu(object sender, ContextMenuEventArgs e)
    {
        e.Handled = true;
        var selected = Selected(); if (selected.Count == 0) return;
        Session.Paster?.CaptureTarget();
        var target = ItemList.ItemContainerGenerator.ContainerFromItem(ItemList.SelectedItem) as FrameworkElement ?? ItemList;
        ItemList.ContextMenu = _filter == "History" ? HistoryMenu(selected) : ClipMenu.Create(Session, selected, this, false, _filter == "Trash", EditItem, PanelContext);
        ClipMenu.Show(ItemList.ContextMenu, target, e.CursorLeft < 0);
    }
    private ContextMenu HistoryMenu(System.Collections.Generic.IReadOnlyList<ShelfItem> clips)
    {
        var selected = clips.ToArray(); var menu = new ContextMenu { FontSize = 11.5, MaxWidth = 260 };
        Appearance.Apply(Session.State.Settings, menu); PopupDismiss.Attach(menu, this);
        void Add(string text, string tag, Action action)
        {
            var item = new MenuItem { Header = text, Tag = tag, Padding = new Thickness(6, 3, 6, 3) };
            item.Click += (_, _) => { menu.IsOpen = false; Dispatcher.BeginInvoke(action); }; menu.Items.Add(item);
        }
        Add("Copy", "Copy", () => Session.Copy(selected));
        Add("Paste", "Paste", () => Session.Paste(selected));
        if (selected.Any(ShelfSession.CanSendToFigma)) Add("Send to Figma", "SendToFigma", () => Session.SendToFigma(selected));
        Add("Add to panel", "HistoryPin", () => Session.AddHistoryToPanel(selected, PanelContext));
        menu.Items.Add(new Separator());
        Add(selected.Length > 1 ? $"Remove {selected.Length} from History" : "Remove from History", "ForgetHistory", () => Session.ForgetHistory(selected.Select(i => i.Id)));
        return menu;
    }
    private void OnAddHistory(object sender, RoutedEventArgs e) => Session.AddHistoryToPanel(Selected(), PanelContext);
    private void OnHistoryCapture(object sender, RoutedEventArgs e)
    {
        Session.State.Settings.AutoSaveClipboard = HistoryCapture.IsChecked == true; Session.ChangeSettings();
        Session.SetStatus(Session.State.Settings.AutoSaveClipboard ? "Auto-save on · new copies stay in History" : "Auto-save paused · saved clips stay in History");
    }
    private bool InHistorySource(ShelfItem item) => HistorySource.SelectedIndex != 1 || item.CaptureOrigin == "ShareX";
    private void OnHistorySource(object sender, SelectionChangedEventArgs e) { if (ItemList is not null) Refresh(false); }
    private void OnClearHistory(object sender, RoutedEventArgs e)
    {
        var count = ClipHistory.Entries(Session.State).Count(InHistorySource); if (count == 0) return;
        var menu = new ContextMenu { FontSize = 11.5, MaxWidth = 300 }; Appearance.Apply(Session.State.Settings, menu); PopupDismiss.Attach(menu, this);
        var action = new MenuItem { Header = HistorySource.SelectedIndex == 1 ? $"Clear {count} ShareX history entries" : $"Clear all {count} history entries", Tag = "ClearHistory", Padding = new Thickness(7, 4, 7, 4), ToolTip = "Saved Library, Trash and panel clips stay available. Unused auto-captures are removed." };
        // Recompute at the click boundary; capture events between open and confirm
        // must not silently delete copies the user never saw in this confirmation.
        var versions = ClipHistory.Entries(Session.State).Where(InHistorySource).ToDictionary(i => i.Id, i => i.LastSavedUtc);
        action.Click += (_, _) => {
            menu.IsOpen = false;
            Session.ForgetHistory(ClipHistory.Entries(Session.State).Where(i => versions.TryGetValue(i.Id, out var saved) && saved == i.LastSavedUtc).Select(i => i.Id).ToArray());
        };
        menu.Items.Add(action); ClearHistoryButton.ContextMenu = menu; ClipMenu.Show(menu, ClearHistoryButton, true);
    }
    private void OnFilter(object sender, RoutedEventArgs e)
    {
        SwitchFilter(sender is Button { Tag: string filter } ? filter : "All");
    }
    internal bool SwitchFilter(string filter)
    {
        if (filter is not ("All" or "Pinned" or "History" or "Trash")) return false;
        _filter = filter;
        EditPanel.Visibility = Visibility.Collapsed;
        _editing = null;
        Refresh(false);
        return true;
    }
    private void OnGroupFilter(object sender, SelectionChangedEventArgs e) { if (!_updatingGroups && IsLoaded) Refresh(false); }
    private void OnRestore(object sender, RoutedEventArgs e) => Session.RestoreTrash(Selected());
    private void OnEdit(object sender, RoutedEventArgs e)
    {
        if (_filter is "Trash" or "History" || Selected().Count != 1) return;
        _editing = Selected()[0]; NameEditor.Text = _editing.Title; GroupEditor.Text = _editing.Group;
        EditPanel.Visibility = Visibility.Visible; NameEditor.Focus(); NameEditor.SelectAll();
    }
    private void OnSaveEdit(object sender, RoutedEventArgs e)
    {
        if (_editing is null || string.IsNullOrWhiteSpace(NameEditor.Text)) return;
        Session.Rename(_editing, NameEditor.Text, GroupEditor.Text);
        FinishEdit();
    }
    private void OnCancelEdit(object sender, RoutedEventArgs e) => FinishEdit();
    private void FinishEdit()
    {
        var edited = _editing;
        EditPanel.Visibility = Visibility.Collapsed;
        _editing = null;
        if (edited is null || !IsVisible) return;
        if (ItemList.SelectedItem is ItemRow row && row.Item == edited)
        {
            if (ItemList.ItemContainerGenerator.ContainerFromItem(row) is not ListBoxItem container || !container.Focus())
                ItemList.Focus();
        }
        else SearchBox.Focus();
    }
    private void OnCopy(object sender, RoutedEventArgs e) => Session.Copy(Selected());
    private void OnCopyText(object sender, RoutedEventArgs e) => Session.Copy(Selected(), true);
    private void OnPin(object sender, RoutedEventArgs e) => ToggleSelectedPin();
    private void OnSendFigma(object sender, RoutedEventArgs e) => SendSelectedToFigma();
    internal bool ToggleSelectedKeep()
    {
        var selected = Selected();
        if (_filter is "Trash" or "History" || selected.Count == 0) return false;
        Session.ToggleKeep(selected);
        return true;
    }
    internal bool ToggleSelectedPin()
    {
        var selected = Selected();
        if (_filter is "Trash" or "History" || selected.Count == 0) return false;
        Session.TogglePin(selected, PanelContext);
        return true;
    }
    internal bool SendSelectedToFigma()
    {
        var selected = Selected();
        var figmaCount = selected.Count(ShelfSession.CanSendToFigma);
        if (_filter == "Trash" || figmaCount is 0 or > FigmaDelivery.MaximumImages) return false;
        Session.SendToFigma(selected);
        return true;
    }
    private void OnRemove(object sender, RoutedEventArgs e)
    {
        if (_filter == "History") Session.ForgetHistory(Selected().Select(i => i.Id));
        else if (_filter != "Trash") Session.Remove(Selected());
    }
    private void OnClear(object sender, RoutedEventArgs e)
    {
        var saved = Session.State.Panels.SelectMany(p => p.ClipIds).ToHashSet();
        Session.Remove(Session.State.Items.Where(i => !i.HistoryOnly && !i.IsPinned && !saved.Contains(i.Id)).ToList());
    }
    private void OnOpen(object sender, MouseButtonEventArgs e)
    {
        if (IsSelector(e.OriginalSource as DependencyObject)) return;
        if (Container(e.OriginalSource as DependencyObject) is not { DataContext: ItemRow row }) return;
        var item = row.Item;
        try
        {
            if (item.Kind is ItemKind.Text or ItemKind.Clipboard || MediaFiles.IsVideo(item.FilePath)) { new PreviewWindow(item, this).Show(); return; }
            FileNavigation.OpenSafe(item, this);
        }
        catch (Exception ex) { Session.Error("Open", ex); }
    }
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<Image, string> _thumbnailPaths = new();
    private void OnThumbnailContext(object sender, DependencyPropertyChangedEventArgs e) { if (sender is Image { IsLoaded: true }) OnThumbnailLoaded(sender, new RoutedEventArgs()); }
    private async void OnThumbnailLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is not Image image) return;
            if (image.DataContext is ItemRow availability) _ = availability.CheckAvailability();
            if (image.DataContext is ItemRow { Item.FilePath: string path } row && (row.IsImage || row.IsVideo))
            {
                if (!_thumbnailPaths.TryGetValue(image, out var loaded) || !string.Equals(loaded, path, StringComparison.OrdinalIgnoreCase))
                { image.Source = null; _thumbnailPaths.AddOrUpdate(image, path); }
                var thumbnail = await _thumbnails.Get(path);
                if (image.DataContext is ItemRow current && current.Item.FilePath == path) image.Source = thumbnail;
            }
            else { image.Source = null; _thumbnailPaths.Remove(image); }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { Session.Diagnostics.Record("Library thumbnail", ex); }
    }
    internal bool QuickPasteSlot(int slot)
    {
        FlushSearch();
        if (_editing is not null || _filter == "Trash" || slot < 0 || slot >= _rows.Count) return false;
        var row = _rows[slot];
        ItemList.SelectedItems.Clear();
        ItemList.SelectedItem = row;
        ItemList.ScrollIntoView(row);
        Session.Paste(new[] { row.Item });
        return true;
    }
    internal bool CopySelectedText() => Session.Copy(Selected(), true);
    internal bool TrySwitchFilterKey(Key key, ModifierKeys modifiers)
    {
        if (modifiers != ModifierKeys.Alt) return false;
        var inSearch = _editing is null && ReferenceEquals(Keyboard.FocusedElement, SearchBox);
        if (Keyboard.FocusedElement is TextBox && !(inSearch && key is >= Key.D1 and <= Key.D4)) return false;
        var tab = key switch
        {
            Key.D1 or Key.NumPad1 => "All",
            Key.D2 or Key.NumPad2 => "Pinned",
            Key.D3 or Key.NumPad3 => "History",
            Key.D4 or Key.NumPad4 => "Trash",
            _ => null
        };
        return tab is not null && SwitchFilter(tab);
    }
    private void OnKey(object sender, KeyEventArgs e)
    {
        var key = Shortcuts.Read(e);
        if (key == Key.None) return;
        if (e.IsRepeat && (key == Key.Escape || _editing is not null && key == Key.Enter))
        { e.Handled = true; return; }
        if (_editing is not null && key is Key.Enter or Key.Escape)
        { if (key == Key.Enter) OnSaveEdit(this, e); else OnCancelEdit(this, e); e.Handled = true; return; }
        var modifiers = Keyboard.Modifiers;
        var quickSlot = Shortcuts.Control(modifiers) && _editing is null &&
            key is >= Key.D1 and <= Key.D9 or >= Key.NumPad1 and <= Key.NumPad9;
        // Search intentionally allows quick paste. A held key must still dispatch once.
        if (e.IsRepeat && (quickSlot || (Shortcuts.Control(modifiers) && key is Key.O or Key.F) ||
            (Keyboard.FocusedElement is not TextBox &&
            ((modifiers == ModifierKeys.None && key is Key.Enter or Key.Delete or Key.Space) ||
             (Shortcuts.Control(modifiers) && key is Key.A or Key.C or Key.V or Key.P or Key.K or Key.Z) ||
             (Shortcuts.Control(modifiers, true) && key is Key.N or Key.F or Key.P or Key.C)))))
        { e.Handled = true; return; }
        if (HandleQuickActionKey(key, modifiers)) { e.Handled = true; return; }
        if (_editing is null && Shortcuts.Control(modifiers) && key == Key.OemComma)
        {
            e.Handled = true;
            if (!e.IsRepeat) OpenSettings();
            return;
        }
        if (TrySwitchFilterKey(key, modifiers)) { e.Handled = true; return; }
        if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && Keyboard.FocusedElement is not TextBox)
        {
            if (key == Key.P && Selected() is { Count: 1 } preview)
            { e.Handled = true; new PreviewWindow(preview[0], this).Show(); return; }
            if (key == Key.C) { CopySelectedText(); e.Handled = true; return; }
            if (key == Key.N && _filter != "Trash" && Selected().Count > 0) { OpenPanels(Selected()); e.Handled = true; return; }
            if (key == Key.F && SendSelectedToFigma()) { e.Handled = true; return; }
        }
        if (Keyboard.Modifiers == ModifierKeys.Control)
        {
            var slot = key is >= Key.D1 and <= Key.D9 ? key - Key.D1 : key is >= Key.NumPad1 and <= Key.NumPad9 ? key - Key.NumPad1 : -1;
            if (slot >= 0 && _editing is null)
            {
                QuickPasteSlot(slot);
                e.Handled = true;
                return;
            }
            if (key == Key.V && Keyboard.FocusedElement is not TextBox) { Collect(() => Session.SaveClipboard(false)); e.Handled = true; }
            else if (key == Key.F) { SearchBox.Focus(); SearchBox.SelectAll(); e.Handled = true; }
            else if (key == Key.O) { OnAddFiles(this, e); e.Handled = true; }
            else if (Keyboard.FocusedElement is not TextBox)
            {
                if (key == Key.C) OnCopy(this, e);
                else if (key == Key.A) ItemList.SelectAll();
                else if (key == Key.Z) Session.UndoRemove();
                else if (key == Key.K && ToggleSelectedKeep()) { }
                else if (key == Key.P && ToggleSelectedPin()) { }
                else return;
                e.Handled = true;
            }
        }
        else if (Keyboard.Modifiers != ModifierKeys.None) return;
        else if (key == Key.Down && SearchBox.IsKeyboardFocusWithin)
        {
            FlushSearch();
            if (_rows.Count == 0) return;
            if (ItemList.SelectedIndex < 0) ItemList.SelectedIndex = 0;
            ItemList.ScrollIntoView(ItemList.SelectedItem);
            ItemList.UpdateLayout();
            var container = ItemList.ItemContainerGenerator.ContainerFromIndex(Math.Max(0, ItemList.SelectedIndex)) as UIElement;
            if (container is null || !container.Focus()) ItemList.Focus();
            e.Handled = true;
        }
        else if (key == Key.Up && ItemList.IsKeyboardFocusWithin && ItemList.SelectedIndex <= 0 && SearchBox.IsVisible)
        { SearchBox.Focus(); SearchBox.CaretIndex = SearchBox.Text.Length; e.Handled = true; }
        else if (key == Key.F2 && Keyboard.FocusedElement is not TextBox) { OnEdit(this, e); e.Handled = true; }
        else if (key == Key.Enter && Keyboard.FocusedElement is not TextBox and not ButtonBase and not ComboBox and not ComboBoxItem) { if (_filter == "Trash") Session.RestoreTrash(Selected()); else Session.Paste(Selected()); e.Handled = true; }
        else if (key == Key.Delete && Keyboard.FocusedElement is not TextBox) { OnRemove(this, e); e.Handled = true; }
        else if (key == Key.Escape) { if (SearchBox.Text.Length > 0) { SearchBox.Clear(); } else Hide(); e.Handled = true; }
        else if (key == Key.Space && Keyboard.FocusedElement is not TextBox and not ButtonBase and not ComboBox and not ComboBoxItem && Selected().Count == 1)
        { new PreviewWindow(Selected()[0], this).Show(); e.Handled = true; }
    }
    private void OnSettings(object sender, RoutedEventArgs e) => OpenSettings();
    private void OnToggleTop(object sender, RoutedEventArgs e) { Session.State.Settings.AlwaysOnTop = !Session.State.Settings.AlwaysOnTop; Session.Change(); }
    private void OnHide(object sender, RoutedEventArgs e) => Hide();
    private void OnQuit(object sender, RoutedEventArgs e) => Session.RequestQuit();
    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (Application.Current.Dispatcher.HasShutdownStarted || (Application.Current as App)?.IsQuitting == true) return;
        e.Cancel = true; Hide();
        if (!Session.State.Settings.CloseToTray) Session.RequestQuit();
    }
}
