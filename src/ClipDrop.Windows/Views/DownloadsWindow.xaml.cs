using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Input;
using ClipDrop.Core;
using ClipDrop.Windows.Services;

namespace ClipDrop.Windows.Views;

public partial class DownloadsWindow : Window
{
    public sealed class Row
    {
        public DownloadFile File { get; }
        public bool IsPreview { get; }
        public ItemRow RowItem { get; }
        public string Time => File.AddedUtc.ToLocalTime().ToString(File.AddedUtc.ToLocalTime().Date == DateTime.Today ? "HH:mm" : "d MMM", CultureInfo.InvariantCulture);
        public string Details => File.Path + "\n" + (File.Length >= 1048576 ? (File.Length / 1048576d).ToString("0.#") + " MB" : File.Length >= 1024 ? (File.Length / 1024d).ToString("0.#") + " KB" : File.Length + " B") + " · " + File.AddedUtc.ToLocalTime().ToString("g");
        public string Metadata => (Path.GetExtension(File.Path).TrimStart('.').ToUpperInvariant() is { Length: > 0 } extension ? extension + " · " : "") +
            (File.Length >= 1048576 ? (File.Length / 1048576d).ToString("0.#") + " MB" : File.Length >= 1024 ? (File.Length / 1024d).ToString("0.#") + " KB" : File.Length + " B") + " · " + File.AddedUtc.ToLocalTime().ToString("g");
        public Row(DownloadFile file, bool preview = false)
        {
            File = file; IsPreview = preview;
            RowItem = new(new ShelfItem { Title = file.Name, FilePath = file.Path,
                Kind = MediaFiles.IsImage(file.Path) ? ItemKind.Image : ItemKind.File });
        }
    }
    private readonly ShelfSession _session;
    private readonly DownloadsFeed _feed;
    private readonly Action _settings, _close;
    private readonly Action<ProcessStartInfo> _reveal;
    private readonly ObservableCollection<Row> _rows = new();
    private readonly ClipSelection _selection = new();
    private readonly DockPresence _presence;
    private FlyoutDismiss? _outside;
    private bool _disposing, _busy, _moving, _refreshing, _immediateDismiss;
    private Point? _origin;
    private FrameworkElement? _source;
    private Row? _pressedRow;
    private int _pressClicks;
    private ModifierKeys _pressModifiers;
    private ShelfItem[]? _dragItems;
    public ListBox DownloadList => Files;
    public Button StackButton => Capsule;
    public string SummaryText => Summary.Text;
    public bool IsCompact { get; private set; }
    public bool IsMoving => _moving;
    public event Action? MoveCompleted;
    public bool HasDismissObserver => _outside?.IsObserving == true;
    public DockAssignment? Assignment { get; set; }
    public event Action? GeometryCommitted;
    public DownloadsWindow(ShelfSession session, DownloadsFeed feed, Action settings, Action close, Action<ProcessStartInfo>? reveal = null)
    {
        _session = session; _feed = feed; _settings = settings; _close = close;
        _reveal = reveal ?? (start => { using var _ = Process.Start(start); });
        InitializeComponent(); Files.ItemsSource = _rows;
        _presence = new DockPresence(this, () => session.State.Settings, compact => {
            IsCompact = compact; Details.IsHitTestVisible = !compact;
            HoverBridge.Visibility = compact ? Visibility.Hidden : Visibility.Visible;
            if (compact)
            {
                _selection.Clear(); SyncSelection();
                Motion.Conceal(Details, () => { if (IsCompact) Details.Visibility = Visibility.Hidden; }, _immediateDismiss);
            }
            else { Motion.Disclose(Details, RevealOrigin); Details.Visibility = Visibility.Visible; QueueRecentScroll(); }
            WatchDismiss();
        }, transient: true);
        PopupDismiss.Attach(ContextMenu, this); ContextMenuOpening += (_, _) => Menu();
        SourceInitialized += (_, _) => NativePastePlatform.MakeNonActivating(this);
        _ = new WindowDrag(this, () => { _moving = true; Presence(); }, () => {
            try { GeometryCommitted?.Invoke(); }
            finally { _moving = false; Presence(); MoveCompleted?.Invoke(); }
        }, button => ItemsControl.ContainerFromElement(Files, button) is null, clamp: () => { if (Assignment is null) WindowPlacement.Clamp(this); });
        MouseEnter += (_, _) => _feed.RequestRefresh();
        IsVisibleChanged += (_, _) => WatchDismiss();
        LostMouseCapture += (_, _) => { if (!_busy && _origin.HasValue && _source?.IsMouseCaptured != true) ClearGesture(); };
        SizeChanged += (_, _) => FitDetails();
        Files.PreviewMouseDown += (_, _) => _scrollRevision++;
        Files.GotMouseCapture += (_, _) => _scrollRevision++;
        Files.PreviewMouseWheel += (_, _) => _scrollRevision++;
        Files.PreviewKeyDown += (_, _) => _scrollRevision++;
        Closing += (_, e) => { if (!_disposing) { e.Cancel = true; Dispatcher.BeginInvoke(_close); } };
        _session.Changed += AppearanceChanged; _feed.Changed += Refresh;
        AppearanceChanged(); Refresh(); Menu();
    }
    private void WatchDismiss()
    {
        if (!_disposing && IsVisible && !IsCompact)
            _outside ??= new FlyoutDismiss(this, ContainsPointer, () => _busy || _moving || _origin.HasValue || PopupDismiss.IsOpenFor(this), Dismiss);
        else { _outside?.Dispose(); _outside = null; }
    }
    private bool ContainsPointer(Point screen)
    {
        bool Hit(FrameworkElement element) => element.IsVisible && element.ActualWidth > 0 && element.ActualHeight > 0 &&
            PresentationSource.FromVisual(element) is not null &&
            new Rect(element.PointToScreen(new Point()), element.PointToScreen(new Point(element.ActualWidth, element.ActualHeight))).Contains(screen);
        return Hit(Details) || Hit(CapsuleShell) || Hit(HoverBridge);
    }
    private void AppearanceChanged()
    {
        if (_disposing) return;
        Appearance.Apply(_session.State.Settings, this, true);
        DownloadsPresentation.Apply(this, _session.State.Settings);
        Topmost = _session.State.Settings.AlwaysOnTop; _presence.Refresh(); FitDetails();
    }
    private void Presence() => _presence.Busy(_busy || _moving || _origin.HasValue);
    public void ShowStack() { Show(); WindowState = WindowState.Normal; _presence.Reveal(); _feed.RequestRefresh(); }
    public void HideStack() { PopupDismiss.CloseFor(this); ClearGesture(); Hide(); }
    private void Dismiss()
    {
        if (_busy || _moving) return;
        PopupDismiss.CloseFor(this); ClearGesture(); _immediateDismiss = true;
        try { _presence.Dismiss(); Motion.Conceal(Details, () => Details.Visibility = Visibility.Hidden, true); }
        finally { _immediateDismiss = false; }
    }
    private void OnDismiss(object sender, RoutedEventArgs e) => Dismiss();
    private void Refresh()
    {
        if (_disposing || _busy || _origin.HasValue) return; // Never mutate an OLE source or a pressed row.
        var snapshot = _feed.Snapshot; var desired = DownloadsGeometry.Order(snapshot.Files, OpensDown);
        var stick = IsCompact || _rows.Count == 0 || AtRecentEnd();
        var anchor = stick ? null : ReadScrollAnchor();
        _refreshing = true;
        try
        {
            var paths = desired.Select(f => f.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
            for (var i = _rows.Count - 1; i >= 0; i--) if (!paths.Contains(_rows[i].File.Path)) _rows.RemoveAt(i);
            for (var i = 0; i < desired.Length; i++)
            {
                var row = _rows.FirstOrDefault(r => string.Equals(r.File.Path, desired[i].Path, StringComparison.OrdinalIgnoreCase));
                if (row is not null && row.File != desired[i]) { _rows.Remove(row); row = null; }
                if (row is null) _rows.Insert(i, new Row(desired[i]));
                else if (_rows.IndexOf(row) != i) _rows.Move(_rows.IndexOf(row), i);
            }
            _selection.Trim(_rows.Select(r => r.File.Path)); SyncSelection();
        }
        finally { _refreshing = false; }
        Summary.Text = snapshot.Notice ?? (_rows.Count == 0 ? (_feed.IsChrome ? "No ready Chrome downloads · open the companion to sync" : "No ready files yet") : "Drag any row · Ctrl/Shift for a group · right-click for actions");
        Notice.Visibility = snapshot.Notice is not null || _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        SourceButton.Content = _feed.IsChrome ? "Connect Chrome" : "Open folder";
        SourceButton.Visibility = Notice.Visibility == Visibility.Visible && (snapshot.Notice is not null || _feed.IsChrome) ? Visibility.Visible : Visibility.Collapsed;
        UpdateCount(); FitDetails(); RestoreScroll(stick, anchor);
    }
    private ShelfItem[] Selected() => _rows.Where(r => _selection.Ids.Contains(r.File.Path)).Select(r => r.RowItem.Item).ToArray();
    private void UpdateCount()
    {
        var extra = _feed.Snapshot.AdditionalEntries;
        Count.Text = _selection.Ids.Count > 1 ? $"{_selection.Ids.Count} selected" :
            extra > 0 ? $"{_rows.Count} (+{extra})" : $"{_rows.Count} {(_rows.Count == 1 ? "file" : "files")}";
        Count.ToolTip = extra > 0 ? $"Showing {_rows.Count} ready files. {extra} older Chrome entries are outside this list." : null;
    }
    private void SyncSelection()
    {
        var refreshing = _refreshing; _refreshing = true;
        try
        {
            foreach (var row in Files.SelectedItems.Cast<Row>().ToArray()) if (!_selection.Ids.Contains(row.File.Path)) Files.SelectedItems.Remove(row);
            foreach (var row in _rows) if (_selection.Ids.Contains(row.File.Path) && !Files.SelectedItems.Contains(row)) Files.SelectedItems.Add(row);
        }
        finally { _refreshing = refreshing; }
        UpdateCount();
    }
    private void FitDetails()
    {
        var size = SurfaceSizing.Downloads(_session.State.Settings);
        Files.MaxHeight = Math.Min(size.Rows, _rows.Count) * size.RowStride;
        Details.MaxHeight = Math.Max(0, Height - size.IconSize - 33);
    }
    private void OnSelection(object sender, SelectionChangedEventArgs e)
    {
        if (_refreshing) return;
        // Keyboard navigation remains a normal ListBox interaction.
        _selection.Clear();
        var paths = _rows.Select(r => r.File.Path).ToArray();
        foreach (var row in Files.SelectedItems.Cast<Row>()) _selection.Click(paths, row.File.Path, true, false, true);
        UpdateCount();
    }
    private void OnCapsule(object sender, RoutedEventArgs e) => _presence.Reveal();
    private void OnSource(object sender, RoutedEventArgs e) => Run(() => {
        Dismiss();
        if (_feed.IsChrome) { ChromeConnection.Connect(); return; }
        if (!LocalPathGuard.TryCheckSafeLocalEntry(_feed.Folder, allowDirectory: true, out var safeFolder, out var attrs) ||
            (attrs & FileAttributes.Directory) == 0)
            throw new DirectoryNotFoundException();
        using var _ = Process.Start(new ProcessStartInfo(safeFolder) { UseShellExecute = true });
    });
    private void Run(Action action)
    {
        try { action(); }
        catch (Exception ex) { _session.Error("Downloads", ex); _feed.RequestRefresh(); }
    }
    private void Copy(ShelfItem[] items) { if (items.Length > 0 && _session.Copy(items)) Dismiss(); }
    private void Save(ShelfItem[] items)
    {
        if (items.Length == 0) return;
        Run(() => {
            var fresh = new ShelfItem[items.Length];
            for (var i = 0; i < items.Length; i++)
            {
                var path = items[i].FilePath;
                if (string.IsNullOrEmpty(path)) throw new FileNotFoundException();
                var status = LocalPathGuard.CheckSafeLocalEntry(path, allowDirectory: false, out var safePath, out _);
                if (status == LocalPathStatus.Missing) throw new FileNotFoundException();
                if (status == LocalPathStatus.Unsafe) throw new InvalidOperationException("Network or redirected file paths cannot be saved.");
                fresh[i] = ShelfItem.FromPath(safePath);
            }
            var added = _session.Add(fresh, pin: false);
            var accepted = fresh.Count(source => _session.State.Items.Any(i => i.SameContent(source)));
            if (accepted == 0) return;
            if (_session.TrySave())
            {
                if (accepted < fresh.Length)
                    _session.Notify($"Library full · {accepted} of {fresh.Length} accepted. Free space and retry.");
                else
                    _session.Notify(added > 0 ? $"Saved {added} to Library" : "Already in Library");
                Dismiss();
            }
        });
    }
    private void Open(ShelfItem item) => Run(() => FileNavigation.OpenSafe(item, null, beforePromptOrLaunch: Dismiss));
    private void OnRowDown(object sender, MouseButtonEventArgs e)
    {
        if (IsRowAction(e.OriginalSource as DependencyObject)) return;
        if (e.OriginalSource is not DependencyObject original || ItemsControl.ContainerFromElement(Files, original) is not ListBoxItem { DataContext: Row row } container) return;
        e.Handled = true;
        _pressModifiers = Keyboard.Modifiers; _pressedRow = row; _pressClicks = e.ClickCount;
        if (_pressModifiers.HasFlag(ModifierKeys.Control) || _pressModifiers.HasFlag(ModifierKeys.Shift))
        {
            _selection.Click(_rows.Select(r => r.File.Path).ToArray(), row.File.Path, _pressModifiers.HasFlag(ModifierKeys.Control), _pressModifiers.HasFlag(ModifierKeys.Shift), false);
            SyncSelection();
        }
        _origin = e.GetPosition(this); _source = container;
        _dragItems = _selection.Ids.Contains(row.File.Path) ? Selected() : new[] { row.RowItem.Item };
        if (!_source.CaptureMouse()) { ClearGesture(); return; }
        Presence();
    }
    private void ClearGesture()
    {
        var source = _source; _origin = null; _source = null; _pressedRow = null; _dragItems = null; _pressClicks = 0;
        source?.ReleaseMouseCapture(); Presence();
    }
    private void OnRowUp(object sender, MouseButtonEventArgs e)
    {
        if (!_origin.HasValue) return;
        var open = _pressClicks == 2 && _pressModifiers == ModifierKeys.None ? _pressedRow?.RowItem.Item : null;
        if (_pressedRow is Row row && _pressModifiers == ModifierKeys.None) { _selection.Single(row.File.Path); SyncSelection(); }
        ClearGesture();
        if (open is not null) Open(open); else Refresh();
    }
    private void OnRowMove(object sender, MouseEventArgs e)
    {
        if (_origin is not Point start || e.LeftButton != MouseButtonState.Pressed) return;
        var current = e.GetPosition(this);
        if (Math.Abs(current.X - start.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(current.Y - start.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        var clips = _dragItems ?? Array.Empty<ShelfItem>();
        _busy = true; ClearGesture(); Presence();
        try
        {
            if (clips.Length > 0) DragDrop.DoDragDrop(Files, _session.Transfer.BuildDrag(clips, internalSource: false), DragDropEffects.Copy);
        }
        catch (Exception ex) { _session.Error("Downloads drag", ex); _feed.RequestRefresh(); }
        finally { _busy = false; Presence(); Refresh(); Dismiss(); }
        e.Handled = true;
    }
    private void Menu()
    {
        var menu = ContextMenu; menu.Items.Clear(); Appearance.Apply(_session.State.Settings, menu, true);
        void Add(string name, Action action, string shortcut = "")
        { var item = new MenuItem { Header = name, InputGestureText = shortcut, FontSize = 11.5, Padding = new Thickness(6, 3, 6, 3) }; item.Click += (_, _) => { menu.IsOpen = false; Dispatcher.BeginInvoke(action); }; menu.Items.Add(item); }
        Add(_feed.IsChrome ? "Connect Chrome" : "Open folder", () => OnSource(this, new()));
        Add("Refresh", _feed.RequestRefresh);
        Add("Select all", SelectAllRows, "Ctrl+A");
        Add("Settings", () => { Dismiss(); _settings(); }); Add("Close downloads stack", _close);
    }
    private void OnRowMenu(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject source || ItemsControl.ContainerFromElement(Files, source) is not ListBoxItem { DataContext: Row row } container) return;
        e.Handled = true; ShowRowMenu(row, container);
    }
    private void ShowRowMenu(Row row, FrameworkElement anchor, bool keyboard = false)
    {
        ClearGesture();
        if (!_selection.Ids.Contains(row.File.Path)) { _selection.Single(row.File.Path); SyncSelection(); }
        var clips = Selected(); var menu = new ContextMenu { MaxWidth = 300, MaxHeight = Math.Max(120, Math.Min(420, WindowPlacement.WorkArea(this).Height - 24)) };
        Appearance.Apply(_session.State.Settings, menu, true);
        System.Windows.Automation.AutomationProperties.SetName(menu, "Download actions");
        void Add(string label, string tag, Action action, string shortcut = "")
        {
            var item = new MenuItem { Header = label, Tag = tag, InputGestureText = shortcut, FontSize = 11.5, Padding = new Thickness(6, 3, 6, 3) };
            item.Click += (_, _) => { menu.IsOpen = false; Dispatcher.BeginInvoke(action); }; menu.Items.Add(item);
        }
        if (clips.Length == 1) Add("Open", "Open", () => Open(clips[0]), "Enter");
        Add(clips.Length > 1 ? $"Copy {clips.Length}" : "Copy", "Copy", () => Copy(clips), "Ctrl+C");
        if (clips.Any(ShelfSession.CanSendToFigma)) Add("Send to Figma", "SendToFigma", () => { Dismiss(); _session.SendToFigma(clips); });
        Add("Save to Library", "Save", () => Save(clips));
        if (clips.Length == 1) Add("Show in Explorer", "Folder", () => RevealFolder(clips[0].FilePath!), "Shift+Enter");
        menu.Items.Add(new Separator());
        Add(clips.Length > 1 ? "Copy file names" : "Copy file name", "CopyName", () => CopyFileNames(clips));
        Add(clips.Length > 1 ? "Copy paths" : "Copy path", "CopyPath", () => { if (_session.Copy(clips, true)) Dismiss(); }, "Ctrl+Shift+C");
        menu.Closed += (_, _) => { if (ReferenceEquals(Files.ContextMenu, menu)) Files.ContextMenu = null; };
        Files.ContextMenu = menu; PopupDismiss.Attach(menu, this); ClipMenu.Show(menu, anchor, keyboard);
    }
    private void CopyFileNames(ShelfItem[] clips)
    {
        var names = string.Join(Environment.NewLine, clips.Select(i => Path.GetFileName(i.FilePath ?? i.Title)));
        if (_session.Copy(new[] { ShelfItem.FromText(names) }, true)) Dismiss();
    }
    private static bool IsRowAction(DependencyObject? source)
    {
        while (source is not null && source is not ListBoxItem)
        {
            if (source is ButtonBase) return true;
            source = source is Visual ? VisualTreeHelper.GetParent(source) : LogicalTreeHelper.GetParent(source);
        }
        return false;
    }
    private void OnShowFolder(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (e.OriginalSource is DownloadRowView { DataContext: Row { IsPreview: false } row }) RevealFolder(row.File.Path);
    }
    private void RevealFolder(string path) => Run(() => {
        var start = FileNavigation.ContainingFolder(path, _session.State.Settings.DownloadsRevealMode == "WindowsExplorer");
        Dismiss(); _reveal(start);
    });
    internal void SelectAllRows()
    {
        var paths = _rows.Select(r => r.File.Path).ToArray();
        foreach (var row in _rows)
            if (!_selection.Ids.Contains(row.File.Path)) _selection.Click(paths, row.File.Path, true, false, true);
        SyncSelection();
    }
    internal bool CopySelectedPaths()
    {
        var items = Selected();
        if (items.Length == 0 || !_session.Copy(items, true)) return false;
        Dismiss();
        return true;
    }
    internal bool RevealSelectedFolder()
    {
        var items = Selected();
        if (items.Length != 1 || string.IsNullOrEmpty(items[0].FilePath)) return false;
        RevealFolder(items[0].FilePath!);
        return true;
    }
    private void OnKey(object sender, KeyEventArgs e)
    {
        var key = Shortcuts.Read(e);
        if (key == Key.Escape) { Dismiss(); e.Handled = true; }
        else if ((key == Key.Apps || key == Key.F10 && Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) && Files.SelectedItem is Row row)
        {
            var anchor = Files.ItemContainerGenerator.ContainerFromItem(row) as FrameworkElement ?? Files;
            ShowRowMenu(row, anchor, true); e.Handled = true;
        }
        else if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && key == Key.C)
        {
            CopySelectedPaths();
            e.Handled = true;
        }
        else if (key == Key.C && Keyboard.Modifiers == ModifierKeys.Control) { Copy(Selected()); e.Handled = true; }
        else if (key == Key.A && Keyboard.Modifiers == ModifierKeys.Control) { SelectAllRows(); e.Handled = true; }
        else if (key == Key.Enter && !e.IsRepeat && Keyboard.Modifiers is (ModifierKeys.None or ModifierKeys.Shift) && !IsRowAction(e.OriginalSource as DependencyObject) && Selected() is { Length: 1 } items)
        {
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) RevealSelectedFolder();
            else Open(items[0]);
            e.Handled = true;
        }
    }
    public void DisposeView()
    {
        if (_disposing) return; _disposing = true; PopupDismiss.CloseFor(this); ClearGesture(); _outside?.Dispose(); _outside = null;
        _session.Changed -= AppearanceChanged; _feed.Changed -= Refresh; _presence.Dispose(); Close();
    }
}
