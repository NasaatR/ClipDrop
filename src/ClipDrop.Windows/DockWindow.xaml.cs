using System;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ClipDrop.Core;
using ClipDrop.Windows.Services;
using ClipDrop.Windows.Views;

namespace ClipDrop.Windows;

public partial class DockWindow : Window
{
    public ClipDrop.Core.DockAssignment? Assignment { get; set; }
    public string? PanelId { get; }
    public Action<DockWindow>? CloseWindowRequested { get; set; }
    public Action<IReadOnlyList<ShelfItem>>? OpenPanelsRequested { get; set; }
    public Action? OpenDownloadsRequested { get; set; }
    public event Action<DockWindow>? GeometryCommitted;
    public bool IsMoving => _moving;
    public bool OpensLeft => Strip.OpensLeft;
    public double SaveCenter => Strip.SaveCenter;
    public void PlaceDock(DisplayArea display, DockLayout layout)
    {
        if (_moving) return;
        WindowPlacement.PlaceOnDisplay(this, display, layout);
        if (QuickSave.ActualWidth <= 0) return; // defer the anchor until first real layout
        var scale = WindowPlacement.Scale(this); var bounds = WindowPlacement.PixelBounds(this);
        var anchor = layout.AnchorX ?? ((bounds.Left - display.Left) / scale + Strip.SaveCenter);
        Strip.SetOpensLeft(ClipDockGeometry.OpensLeft(Session.State.Settings.DockDirection, anchor, display.Width / scale));
        UpdateLayout(); bounds = WindowPlacement.PixelBounds(this);
        var left = ClipDockGeometry.Left(display.Left, display.Width, bounds.Width, anchor, Strip.SaveCenter, scale);
        WindowPlacement.MovePixels(this, left, bounds.Top);
        layout.AnchorX = (left - display.Left) / scale + Strip.SaveCenter;
    }
    public event Action? MoveCompleted;
    private readonly bool _managed;
    private readonly DockPresence _presence;
    private bool _transferring, _dropHover, _moving;
    private bool _disposing;
    public ShelfSession Session { get; }
    public Button QuickSave => Strip.SaveButton;
    public ItemsControl Pins => Strip.PinnedItems;
    private Border DockBody => Strip.Surface;
    private readonly Action _library;
    private readonly Action _settings;
    private readonly Action<ClipDrop.Core.ShelfItem>? _edit;
    private readonly ThumbnailCache _thumbnails = ThumbnailCache.Shared;
    private DockTile[]? _renderedTiles;
    private readonly HashSet<string> _knownPins = new();
    private readonly HashSet<string> _arrivingPins = new();
    private readonly ClipSelection _selection = new();
    private bool _selectMode;
    private string _panelId = "";
    private ModifierKeys _clickModifiers;
    private Point? _origin;
    private Button? _dragButton;
    private bool _suppressClick;
    private readonly ToolTip _feedback = new() { Placement = PlacementMode.Top, StaysOpen = true };
    private readonly DispatcherTimer _feedbackTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    private readonly DispatcherTimer _dragLeaveReset = new(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(35) };
    internal bool IsDropHoverActive => _dropHover;
    public DockWindow(ShelfSession session, Action library, Action settings, Action<ClipDrop.Core.ShelfItem>? edit = null, bool managed = false, string? panelId = null)
    {
        _managed = managed; PanelId = panelId; Session = session; _library = library; _settings = settings; _edit = edit;
        InitializeComponent();
        PopupDismiss.Attach(ContextMenu, this);
        ContextMenuOpening += (_, _) => UpdateMenu();
        _presence = new DockPresence(this, () => Session.State.Settings, compact => Strip.SetCompact(compact));
        Strip.KeepRequested += (sender, _) => { if (sender is Button { DataContext: ItemRow row }) Session.ToggleKeep(row.Members); };
        Strip.DoneRequested += (_, _) => { _selectMode = false; _selection.Clear(); Refresh(); };
        Strip.SelectionRequested += (sender, _) => {
            if (sender is FrameworkElement target && SelectedClips() is { Length: > 0 } clips)
            {
                target.ContextMenu = ClipMenu.Create(Session, clips, this, true, edit: _edit, panelId: PanelId);
                ClipMenu.Show(target.ContextMenu, target, true);
            }
        };
        Strip.SaveRequested += OnSave; Strip.LibraryRequested += OnLibrary;
        Strip.ClearRequested += (_, _) => ClearDock();
        Strip.AppendRequested += (_, _) => Session.AppendClipboard(PanelId);
        Strip.PinRequested += OnUseItem; Strip.PinLoaded += OnPinLoaded; Strip.ImageLoaded += OnThumbnailLoaded;
        Strip.PinAuxDown += OnPinAuxDown; Strip.PinDown += OnItemDown; Strip.PinUp += OnItemUp; Strip.PinMove += OnItemMove; Strip.PinMenu += OnPinMenu;
        _ = new WindowDrag(this, () => { _feedback.IsOpen = false; _moving = true; UpdatePresence(); }, () => {
            try
            {
                if (_managed) GeometryCommitted?.Invoke(this);
                else { Session.State.Settings.DockLeft = Left; Session.State.Settings.DockTop = Top; Session.Change(false); }
            }
            finally { _moving = false; UpdatePresence(); MoveCompleted?.Invoke(); }
        }, button => button.DataContext is not ItemRow);
        PreviewMouseLeftButtonDown += (_, e) => {
            if (e.ClickCount != 2 || !WindowDrag.CanStart(e.OriginalSource as DependencyObject)) return;
            e.Handled = true; _library();
        };
        SourceInitialized += (_, _) => NativePastePlatform.MakeNonActivating(this);
        Loaded += (_, _) => {
            if (_managed) return;
            var saved = Session.State.Settings;
            if (saved.DockLeft is double x && saved.DockTop is double y && double.IsFinite(x) && double.IsFinite(y)) { Left = x; Top = y; }
            else { var area = WindowPlacement.WorkArea(this); Left = area.Left + (area.Width - ActualWidth) / 2; Top = area.Bottom - ActualHeight - 24; }
            WindowPlacement.Clamp(this);
        };
        SizeChanged += (_, _) => { if (IsLoaded && !_managed && !_moving) WindowPlacement.Clamp(this); };
        Closing += (_, e) => {
            if (_disposing || Dispatcher.HasShutdownStarted || (Application.Current as App)?.IsQuitting == true) return;
            e.Cancel = true;
            if (PanelId is not null && CloseWindowRequested is not null)
                Dispatcher.BeginInvoke(() => { if (!_disposing) CloseWindowRequested?.Invoke(this); }, DispatcherPriority.Background);
            else HideDock();
        };
        _dragLeaveReset.Tick += (_, _) => ClearDropHover();
        PreviewDragEnter += (_, _) => _dragLeaveReset.Stop();
        PreviewDragOver += (_, _) => _dragLeaveReset.Stop();
        DragLeave += (_, e) => {
            var point = e.GetPosition(this);
            if (point.X < 0 || point.Y < 0 || point.X > ActualWidth || point.Y > ActualHeight) ClearDropHover();
            else { _dragLeaveReset.Stop(); _dragLeaveReset.Start(); }
        };
        IsVisibleChanged += (_, _) => { if (!IsVisible) { _feedback.IsOpen = false; _feedbackTimer.Stop(); ClearDropHover(); } };
        Session.Changed += Refresh; Session.Notification += ShowFeedback;
        _feedback.PlacementTarget = DockBody;
        _feedbackTimer.Tick += (_, _) => { _feedback.IsOpen = false; _feedbackTimer.Stop(); };
        Refresh(); UpdateMenu();
    }
    public bool IsShown => IsVisible && WindowState != WindowState.Minimized;
    private void UpdatePresence() => _presence.Busy(_transferring || _dropHover || _moving || _selectMode || _selection.Ids.Count > 0);
    public void ShowDock()
    {
        if (_disposing) return;
        Session.Paster?.CaptureTarget(); PopupDismiss.CloseFor(this);
        var opening = !IsShown; WindowState = WindowState.Normal; Show(); WindowPlacement.Clamp(this);
        UpdatePresence(); _presence.Reveal(); if (opening) Motion.Reveal(DockBody);
    }
    public void HideDock() { PopupDismiss.CloseFor(this); _feedback.IsOpen = false; Hide(); }
    public void Toggle() { if (IsShown) HideDock(); else ShowDock(); }
    public void RefreshDock() => Refresh();
    public void DisposeView()
    {
        _disposing = true; _dragLeaveReset.Stop(); PopupDismiss.CloseFor(this); _presence.Dispose(); Session.Changed -= Refresh; Session.Notification -= ShowFeedback;
        _feedbackTimer.Stop(); _feedback.IsOpen = false; Close();
    }
    private void ClearDropHover()
    {
        _dragLeaveReset.Stop();
        if (!_dropHover) { ApplySurface(false); Strip.ShowInsertion(null); return; }
        _dropHover = false; UpdatePresence(); ApplySurface(false); Strip.ShowInsertion(null);
    }
    private void Refresh()
    {
        // A view can be closed while Session.Changed is iterating its delegate snapshot.
        if (_disposing) return;
        Appearance.Apply(Session.State.Settings, this, true);
        var settings = Session.State.Settings; Strip.Apply(settings); _presence.Refresh();
        if (_panelId != (PanelId ?? Session.State.ActivePanelId)) { _panelId = PanelId ?? Session.State.ActivePanelId; _selection.Clear(); _selectMode = false; }
        var name = Session.PanelName(PanelId); Strip.SetPanelName(name, PanelId is not null);
        Title = PanelId is null ? "ClipDrop Dock" : "ClipDrop · " + name;
        Topmost = settings.AlwaysOnTop;
        FontSize = Appearance.Bound(settings.FontSize, 10, 24, 13);
        var pins = Session.DockTiles(PanelId);
        var available = Assignment is { } a ? a.Display.Width / WindowPlacement.Scale(this) : IsLoaded ? WindowPlacement.WorkArea(this).Width : SystemParameters.WorkArea.Width;
        available = Math.Min(available, Appearance.Bound(settings.DockMaxWidth, 240, 3840, 640));
        var size = SurfaceSizing.DockButton(settings) + Appearance.Bound(settings.DockSpacing, 0, 24, 4);
        var tilesChanged = !ReferenceEquals(_renderedTiles, pins);
        if (tilesChanged) _selection.Trim(pins.Select(i => i.Key));
        var fixedWidth = 64 + size + (PanelId is not null ? 100 : 0) + (_selection.Ids.Count > 0 ? 125 : _selectMode ? 50 : 0);
        var slots = Math.Max(1, (int)((available - fixedWidth) / size));
        if (pins.Length > slots) slots--;
        var capacity = Math.Max(1, Math.Min(12, slots));
        if (tilesChanged)
        {
            _arrivingPins.Clear();
            foreach (var pin in pins) if (!_knownPins.Contains(pin.Key)) _arrivingPins.Add(pin.Key);
            _knownPins.Clear(); foreach (var pin in pins) _knownPins.Add(pin.Key);
            Strip.SetTiles(pins, capacity);
            _renderedTiles = pins;
        }
        else Strip.SetCapacity(capacity);
        Strip.SetSelection(_selection.Ids, _selectMode);
        UpdatePresence(); ApplySurface(false);
    }
    private void ApplySurface(bool dropping)
    {
        var key = dropping ? "Selected" : "Surface";
        var color = ((SolidColorBrush)Strip.FindResource(key)).Color;
        color.A = dropping ? (byte)255 : (byte)Math.Round(255 * Appearance.Bound(Session.State.Settings.DockOpacity, 0, 100, 100) / 100);
        if (DockBody.Background is not SolidColorBrush current || current.Color != color)
        { var brush = new SolidColorBrush(color); brush.Freeze(); DockBody.Background = brush; }
        var outline = (Brush)Strip.FindResource(dropping ? "Ink" : "DockOutline");
        if (!ReferenceEquals(DockBody.BorderBrush, outline)) DockBody.BorderBrush = outline;
    }
    private void ShowFeedback(string message)
    {
        if (!IsVisible || !(IsMouseOver || _transferring || _dropHover || _moving || PopupDismiss.IsOpenFor(this))) return;
        _feedback.Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, MaxWidth = 320 };
        _feedback.IsOpen = false; _feedback.IsOpen = true; _feedbackTimer.Stop(); _feedbackTimer.Start();
    }
    private async void OnSave(object sender, RoutedEventArgs e) => await Session.SaveToDock(PanelId);
    private void ClearDock()
    {
        _selectMode = false;
        _selection.Clear();
        Session.ClearDock(PanelId);
        Refresh();
    }
    private void OnLibrary(object sender, RoutedEventArgs e) => _library();
    private void UpdateMenu()
    {
        var menu = ContextMenu; menu.Items.Clear(); menu.FontSize = 11.5; menu.MaxWidth = 280;
        Appearance.Apply(Session.State.Settings, menu, true);
        var selected = SelectedClips();
        void Add(string title, string id, Action action, bool enabled = true)
        {
            var item = new MenuItem { Header = title, Tag = id, IsEnabled = enabled, Padding = new Thickness(6, 3, 6, 3), FontSize = 11.5 };
            item.Click += (_, _) => { menu.IsOpen = false; Dispatcher.BeginInvoke(action, DispatcherPriority.Background); };
            menu.Items.Add(item);
        }
        Add("Library", "Library", _library);
        if (OpenDownloadsRequested is not null) Add("Downloads", "Downloads", OpenDownloadsRequested);
        Add("Saved panels", "Panels", () => { if (OpenPanelsRequested is not null) OpenPanelsRequested(selected); else Session.ShowPanels(selected); });
        Add(_selectMode ? "Finish selection" : "Select clips", "Select", () => {
            _selectMode = !_selectMode; if (!_selectMode) _selection.Clear(); Refresh();
        }, Pins.Items.Count > 0 || _selectMode);
        Add("Save clipboard to Library", "SaveLibrary", () => Session.SaveClipboard(false));
        Add("Clear this dock", "ClearDock", ClearDock, Pins.Items.Count > 0);
        if (Session.CanUndoClearDock(PanelId)) Add("Undo clear dock", "UndoClearDock", () => Session.UndoClearDock(PanelId));
        if (Session.State.Trash.Count > 0) Add("Undo removal", "Undo", Session.UndoRemove);
        menu.Items.Add(new Separator());
        Add("Settings", "Settings", _settings);
        Add("Hide dock", "Hide", HideDock);
        if (PanelId is not null && CloseWindowRequested is not null) Add("Close window", "CloseWindow", () => CloseWindowRequested(this));
    }
    private void OnUseItem(object sender, RoutedEventArgs e)
    {
        if (_suppressClick) { _suppressClick = false; return; }
        if (sender is not Button { DataContext: ItemRow row }) return;
        var modifiers = _clickModifiers; _clickModifiers = ModifierKeys.None;
        if (_selectMode || (modifiers & (ModifierKeys.Control | ModifierKeys.Shift)) != 0)
        {
            _selection.Click(PinIds(), row.Key, modifiers.HasFlag(ModifierKeys.Control), modifiers.HasFlag(ModifierKeys.Shift), _selectMode);
            Refresh(); return;
        }
        if (row.IsStack) OpenStack(row, (Button)sender); else Session.Paste(row.Members);
    }
    private void OnPinAuxDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Middle || !Session.State.Settings.MiddleClickDeletes ||
            sender is not FrameworkElement { DataContext: ItemRow row }) return;
        e.Handled = true; _origin = null; _dragButton = null; _clickModifiers = ModifierKeys.None;
        PopupDismiss.CloseAll();
        Session.Remove(row.Members.ToList());
    }
    private void OnPinMenu(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Button { DataContext: ItemRow row } button) return;
        e.Handled = true; _origin = null; _dragButton = null; _feedback.IsOpen = false;
        Session.Paster?.CaptureTarget();
        if (_selection.Ids.Count > 0 && !_selection.Ids.Contains(row.Key)) { _selection.Single(row.Key); Refresh(); }
        var targets = _selection.Ids.Contains(row.Key) ? SelectedClips() : row.Members;
        var scope = PanelId ?? Session.State.ActivePanelId;
        button.ContextMenu = ClipMenu.Create(Session, targets, this, true, edit: _edit, panelId: PanelId,
            splitStack: row.StackId is string id ? () => Session.SplitStack(id, scope) : null);
        ClipMenu.Show(button.ContextMenu, button);
    }
    private void OnPinLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: ItemRow row } button && _arrivingPins.Remove(row.Key)) Motion.Arrive(button);
    }
    private void OnItemDown(object sender, MouseButtonEventArgs e)
    { _origin = e.GetPosition(this); _dragButton = sender as Button; _suppressClick = false; _clickModifiers = Keyboard.Modifiers; }
    private void OnItemUp(object sender, MouseButtonEventArgs e) { _origin = null; _dragButton = null; }
    private void OnItemMove(object sender, MouseEventArgs e)
    {
        if (_origin is not Point start || _dragButton?.DataContext is not ItemRow row || e.LeftButton != MouseButtonState.Pressed) return;
        var point = e.GetPosition(this);
        if (Math.Abs(point.X - start.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(point.Y - start.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        var implicitSelection = _selection.Ids.Count == 0 && !_selectMode && _clickModifiers == ModifierKeys.None;
        var button = _dragButton; _origin = null; _dragButton = null; _suppressClick = true;
        // Release the button's capture so ending an OLE drag cannot also invoke click-paste.
        button.ReleaseMouseCapture();
        try
        {
            if (!_selection.Ids.Contains(row.Key))
            {
                if ((_clickModifiers & (ModifierKeys.Control | ModifierKeys.Shift)) != 0)
                    _selection.Click(PinIds(), row.Key, _clickModifiers.HasFlag(ModifierKeys.Control), _clickModifiers.HasFlag(ModifierKeys.Shift), false);
                else _selection.Single(row.Key);
                Strip.SetSelection(_selection.Ids, _selectMode);
            }
            _transferring = true; UpdatePresence();
            using var transfer = Session.BeginDrag(SelectedClips());
            var result = DragDrop.DoDragDrop(button, transfer.Data, DragDropEffects.Copy);
            Session.CompleteDrag(transfer, result);
        }
        catch (Exception ex) { Session.Error("Drag", ex); }
        finally { _suppressClick = false; _transferring = false; ClearDropHover(); if (implicitSelection) { _selection.Clear(); Refresh(); } }
    }
    private string[] PinIds() => Session.DockTiles(PanelId).Select(i => i.Key).ToArray();
    private ShelfItem[] SelectedClips() => Session.DockTiles(PanelId).Where(i => _selection.Ids.Contains(i.Key)).SelectMany(i => i.Items).ToArray();
    private void OnDragOver(object sender, DragEventArgs e)
    {
        _dragLeaveReset.Stop();
        try
        {
            if (Session.OwnDrag(e.Data) is not null)
            {
                _dropHover = true; UpdatePresence(); Strip.UpdateLayout();
                var index = DropIndex(e);
                _dropHover = index is not null; UpdatePresence();
                var center = Strip.CenterAt(e.GetPosition(Strip.PinnedItems));
                if (center is not null) Strip.ShowStackTarget(center); else Strip.ShowInsertion(index);
                ApplySurface(index is not null && Strip.PinnedItems.Items.Count == 0); e.Effects = index is not null ? DragDropEffects.Copy : DragDropEffects.None;
            }
            else
            {
                var supported = TransferService.Supports(e.Data); _dropHover = supported; UpdatePresence(); Strip.UpdateLayout();
                var center = supported ? Strip.CenterAt(e.GetPosition(Strip.PinnedItems)) : null;
                if (center is not null) Strip.ShowStackTarget(center); else Strip.ShowInsertion(supported ? DropIndex(e) : null);
                ApplySurface(supported && center is null); e.Effects = supported ? DragDropEffects.Copy : DragDropEffects.None;
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _dropHover = false; UpdatePresence(); ApplySurface(false); Strip.ShowInsertion(null); e.Effects = DragDropEffects.None;
        }
        e.Handled = true;
    }
    private int? DropIndex(DragEventArgs e)
    {
        var point = e.GetPosition(QuickSave);
        if (point.X >= 0 && point.Y >= 0 && point.X <= QuickSave.ActualWidth && point.Y <= QuickSave.ActualHeight)
            return Pins.Items.Count;
        return Strip.InsertionAt(e.GetPosition(Strip.PinnedItems));
    }
    private void OnDrop(object sender, DragEventArgs e)
    {
        ClearDropHover(); e.Handled = true; e.Effects = DragDropEffects.None;
        try
        {
            if (Session.OwnDrag(e.Data) is { } own)
            {
                own.InternalHandled = true;
                if (DropIndex(e) is int index)
                {
                    var center = Strip.CenterAt(e.GetPosition(Strip.PinnedItems)); var slot = Strip.PinIndex(index);
                    Session.RestoreHistoryForDrop(own.Items);
                    if (center is not null) Session.Stack(own.Items, center.Item.Id, PanelId);
                    else Session.Reorder(own.Items, slot, PanelId);
                    e.Effects = DragDropEffects.Copy;
                }
                return;
            }
            if (!TransferService.Supports(e.Data)) return;
            var dropCenter = Strip.CenterAt(e.GetPosition(Strip.PinnedItems)); var dropIndex = DropIndex(e);
            if (Session.Capture(e.Data, true, PanelId, dropIndex is int dropSlot ? Strip.PinIndex(dropSlot) : null, dropCenter?.Item.Id)) e.Effects = DragDropEffects.Copy;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { Session.Error("Drop", ex); }
    }
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<Image, string> _thumbnailPaths = new();
    private async void OnThumbnailLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is not Image image) return;
            if (image.DataContext is ItemRow { Item.FilePath: string path } row && (row.IsImage || row.IsVideo))
            {
                if (!_thumbnailPaths.TryGetValue(image, out var loaded) || !string.Equals(loaded, path, StringComparison.OrdinalIgnoreCase))
                { image.Source = null; _thumbnailPaths.AddOrUpdate(image, path); }
                var bitmap = await _thumbnails.Get(path);
                if (image.DataContext is ItemRow current && current.Item.FilePath == path) image.Source = bitmap;
            }
            else { image.Source = null; _thumbnailPaths.Remove(image); }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { Session.Diagnostics.Record("Dock thumbnail", ex); }
    }
}
