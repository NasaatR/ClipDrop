using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ClipDrop.Core;

namespace ClipDrop.Windows.Views;

// Shared one-click visual picker. Live gestures coalesce into one frame update;
// dismissal/keyboard commits flush the last value and cancel older queued edits.
public sealed class ColorFieldControl : Grid
{
    private static WeakReference<ColorFieldControl>? _active;
    // Recent colors are shared by this app session. Only keep the final edited color.
    private static readonly List<string> Recent = new();
    private readonly Func<string> _read;
    private readonly Action<string> _write;
    private readonly Func<Color> _fallback;
    private readonly Func<RgbColor>? _defaultColor;
    private readonly Action<string>? _copy;
    private readonly Func<bool>? _forceWrite;
    private readonly string _name;
    private readonly Border _sample = new() { Width = 22, Height = 20, CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1) };
    private readonly Button _picker;
    private readonly TextBox _hexInput = new() { Width = 88, MaxLength = 32, MinHeight = 32, Padding = new Thickness(7, 4, 7, 4), Margin = new Thickness(6, 0, 0, 0), VerticalContentAlignment = VerticalAlignment.Center, FontFamily = new FontFamily("Consolas"), FontSize = 12 };
    private readonly TextBlock _source = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0), FontSize = 11 };
    private readonly Button _automatic;
    private readonly TextBlock _status = new() { FontSize = 10.5, TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 3, 0, 0) };
    private readonly DispatcherTimer _preview = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private Popup? _popup;
    private ColorPickerView? _view;
    private Window? _owner;
    private string? _pending;
    private string _openingValue = "";
    private readonly Func<Action>? _captureRestore;
    private Action? _restoreOpening;
    private bool _writing, _returnFocus, _hexDirty, _syncingHex;
    private long _ignoreClickUntil;
    private ColorPickerView.Draft? _draft;
    private string _draftValue = "";
    private RgbColor? _lastResolved;
    private string? _lastValue;
    public Popup? ColorPopup => _popup;
    public ColorFieldControl(string name, Func<string> read, Action<string> write, Func<Color> fallback, Action<string>? copy = null, Func<bool>? forceWrite = null, Func<RgbColor>? defaultColor = null, Func<Action>? captureRestore = null)
    {
        _captureRestore = captureRestore; _defaultColor = defaultColor; _name = name; _read = read; _write = write; _fallback = fallback; _copy = copy; _forceWrite = forceWrite;
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var actions = new DockPanel();
        _sample.SetResourceReference(Border.BorderBrushProperty, "ControlStroke");
        _source.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        var customFace = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        customFace.Children.Add(_sample);
        var chevron = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M0,0 L4,4 L8,0"), StrokeThickness = 1.4, Width = 8, Height = 5,
            Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false
        };
        chevron.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "Muted");
        customFace.Children.Add(chevron);
        _picker = new Button { Content = customFace, Height = 32, MinHeight = 0, Padding = new Thickness(6, 0, 7, 0), Margin = new Thickness(0), ToolTip = "Choose color" };
        System.Windows.Automation.AutomationProperties.SetName(_picker, name + " color picker");
        _picker.Click += (_, _) =>
        {
            if (Environment.TickCount64 < _ignoreClickUntil) { _ignoreClickUntil = 0; return; }
            if (_popup?.IsOpen == true) Close(true);
            else Open();
        };
        System.Windows.Automation.AutomationProperties.SetName(_hexInput, name + " HEX value");
        _hexInput.ToolTip = "Type HEX (#123ABC, #ABC), rgb(r,g,b), or hsl(h,s%,l%) · Enter to apply";
        _hexInput.TextChanged += (_, _) => { if (!_syncingHex) _hexDirty = true; };
        _hexInput.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { CommitInlineHex(); e.Handled = true; }
            else if (e.Key == Key.Escape) { SyncInlineHex(Resolved()); _status.Visibility = Visibility.Collapsed; e.Handled = true; }
        };
        _hexInput.LostKeyboardFocus += (_, _) => { if (_hexDirty) CommitInlineHex(); };
        var paste = new Button { Content = new AppIcon { Kind = "Paste", Width = 15, Height = 15 }, Width = 32, Height = 32, MinHeight = 0, Padding = new Thickness(4), Margin = new Thickness(6, 0, 0, 0), ToolTip = "Paste color · HEX, rgb(r,g,b), or hsl(h,s%,l%)" };
        System.Windows.Automation.AutomationProperties.SetName(paste, "Paste " + name + " color"); paste.Click += (_, _) => Paste();
        _automatic = ResetButton.Create(name + " to theme color", "Use the theme color · remove this override");
        System.Windows.Automation.AutomationProperties.SetName(_automatic, "Reset " + name + " to theme color"); _automatic.Click += (_, _) => Set("");
        DockPanel.SetDock(_automatic, Dock.Right); actions.Children.Add(_automatic);
        DockPanel.SetDock(paste, Dock.Right); actions.Children.Add(paste);
        var editorRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        editorRow.Children.Add(_picker); editorRow.Children.Add(_hexInput); editorRow.Children.Add(_source);
        actions.Children.Add(editorRow); Children.Add(actions);
        SetRow(_status, 1); _status.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        System.Windows.Automation.AutomationProperties.SetLiveSetting(_status, System.Windows.Automation.AutomationLiveSetting.Polite); Children.Add(_status);
        _preview.Tick += (_, _) => Flush();
        Loaded += (_, _) => {
            _ignoreClickUntil = 0;
            AttachOwner(Window.GetWindow(this));
            Sync();
        };
        IsVisibleChanged += (_, _) => { if (!IsVisible) Close(false); };
        Unloaded += (_, _) => DisposeBindings();
        Sync();
    }
    private void AttachOwner(Window? owner)
    {
        if (ReferenceEquals(_owner, owner)) return;
        DetachOwner();
        _owner = owner;
        if (_owner is null) return;
        _owner.Closing += OwnerClosing;
        _owner.LocationChanged += OwnerMoved;
        _owner.SizeChanged += OwnerResized;
        _owner.Deactivated += OwnerDeactivated;
    }
    private void DetachOwner()
    {
        if (_owner is null) return;
        _owner.Closing -= OwnerClosing;
        _owner.LocationChanged -= OwnerMoved;
        _owner.SizeChanged -= OwnerResized;
        _owner.Deactivated -= OwnerDeactivated;
        _owner = null;
    }
    internal void DisposeBindings()
    {
        Close(false);
        _preview.Stop();
        _pending = null;
        DetachOwner();
    }
    private static Brush MakeBrush(RgbColor color) { var brush = new SolidColorBrush(Color.FromRgb(color.R, color.G, color.B)); brush.Freeze(); return brush; }
    private RgbColor Resolved()
    {
        if (ColorValues.TryParse(_read(), out var color)) return color;
        var fallback = _fallback(); return new(fallback.R, fallback.G, fallback.B);
    }
    public void Sync(bool force = false)
    {
        var color = Resolved();
        var changed = _lastResolved != color || _lastValue != _read();
        _lastResolved = color; _lastValue = _read();
        if (_sample.Background is not SolidColorBrush brush || brush.Color != Color.FromRgb(color.R, color.G, color.B)) _sample.Background = MakeBrush(color);
        if (changed)
        {
            if (!_hexInput.IsKeyboardFocusWithin || force) SyncInlineHex(color);
            var isCustom = _read().Length > 0;
            _source.Text = isCustom ? "Custom" : "Theme";
            _automatic.IsEnabled = isCustom;
            _picker.ToolTip = "Edit " + _name.ToLowerInvariant() + " · " + color.Hex;
            System.Windows.Automation.AutomationProperties.SetItemStatus(_picker, _source.Text + " · " + color.Hex);
        }
        else
        {
            if ((!_hexInput.IsKeyboardFocusWithin || force) && _hexInput.Text != color.Hex) SyncInlineHex(color);
            _automatic.IsEnabled = _read().Length > 0;
        }
        if (!(force || changed) || _writing) return;
        _preview.Stop();
        _pending = null;
        if (changed)
        {
            _draft = null;
            if (_view is not null)
            {
                _openingValue = _read();
                _restoreOpening = _captureRestore?.Invoke();
                _view.SetOpening(color);
            }
        }
        if (_defaultColor is not null && _view is not null) _view.SetDefaults(_defaultColor());
        _view?.SetColor(color);
    }
    private void Set(string value)
    {
        _preview.Stop(); _pending = null;
        _draft = null;
        _hexDirty = false;
        if (!AppearanceStyle.TryColor(value, out var normalized)) return;
        _writing = true;
        try
        {
            if (_read() != normalized || _forceWrite?.Invoke() == true) _write(normalized);
            Sync(true);
            SyncInlineHex(Resolved());
        }
        finally { _writing = false; }
        _status.Visibility = Visibility.Collapsed;
    }
    private void SyncInlineHex(RgbColor color)
    {
        _syncingHex = true;
        try
        {
            _hexDirty = false;
            _hexInput.Text = color.Hex;
            _hexInput.SetResourceReference(Control.BorderBrushProperty, "ControlStroke");
            _status.Visibility = Visibility.Collapsed;
        }
        finally { _syncingHex = false; }
    }
    private void CommitInlineHex()
    {
        if (_writing) return;
        _hexDirty = false;
        var text = _hexInput.Text.Trim();
        if (text.Length == 0) { Set(""); SyncInlineHex(Resolved()); return; }
        if (!ColorValues.TryParse(text, out var color))
        {
            _hexInput.BorderBrush = Brushes.IndianRed;
            ShowStatus("Enter #RRGGBB, #RGB, rgb(r,g,b), or hsl(h,s%,l%)");
            return;
        }
        _status.Visibility = Visibility.Collapsed;
        if (color != Resolved() || _read().Length == 0) Set(color.Hex);
        else SyncInlineHex(color);
    }
    private void Preview(string value)
    { _pending = value; if (!_preview.IsEnabled) _preview.Start(); }
    public void CommitIfFocused()
    {
        if (_hexInput.IsKeyboardFocusWithin && _hexDirty && ColorValues.TryParse(_hexInput.Text, out _)) CommitInlineHex();
        if (_view is not null) _view.CommitPendingInput();
        Flush();
    }
    public void Flush()
    { _view?.FlushChannels(); _preview.Stop(); if (_pending is not { } color) return; _pending = null; Set(color); }
    private void Paste()
    {
        try
        {
            if (!Clipboard.ContainsText() || !ColorValues.TryParse(Clipboard.GetText(), out var color))
            { ShowStatus("Copy a color such as #123ABC, #ABC, rgb(18,52,86), or hsl(210,50%,40%)"); return; }
            Set(color.Hex); _view?.SetColor(color); ShowStatus("Color pasted");
        }
        catch (System.Runtime.InteropServices.ExternalException) { ShowStatus("Clipboard busy · retry Paste"); }
    }
    private void ShowStatus(string message) { _status.Text = message; _status.Visibility = Visibility.Visible; }
    private void Open()
    {
        if (!IsLoaded) return;
        if (_active?.TryGetTarget(out var other) == true && !ReferenceEquals(other, this)) other.Close(false);
        _active = new(this); _openingValue = _read(); _restoreOpening = _captureRestore?.Invoke();
        var fallback = _fallback();
        var view = _view = new ColorPickerView(_name, Resolved(), _copy, _defaultColor?.Invoke() ?? new RgbColor(fallback.R, fallback.G, fallback.B), Recent);
        if (_draft is not null && _draftValue == _read()) view.RestoreDraft(_draft);
        view.Changed += Preview; view.CommitRequested += Flush; view.CloseRequested += () => Close(true);
        view.RestoreRequested += () =>
        {
            _preview.Stop(); _pending = null; _draft = null;
            if (_restoreOpening is null) Set(_openingValue);
            else
            {
                _writing = true;
                try { _restoreOpening(); }
                finally { _writing = false; }
                Sync();
            }
            view.SetColor(Resolved());
        };
        view.AutomaticRequested += () => { Set(""); view.SetColor(Resolved()); };
        var area = _owner is null ? SystemParameters.WorkArea : Services.WindowPlacement.WorkArea(_owner);
        var scroll = new ScrollViewer { Content = view, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, MaxHeight = Math.Max(120, area.Height - 40) };
        var frame = new Border { Child = scroll, Width = Math.Min(372, Math.Max(280, area.Width - 24)), Padding = new Thickness(8), CornerRadius = new CornerRadius(9), BorderThickness = new Thickness(1) };
        frame.SetResourceReference(Border.BackgroundProperty, "Raised"); frame.SetResourceReference(Border.BorderBrushProperty, "ControlStroke");
        if (_popup is null)
        {
            _popup = new Popup { PlacementTarget = _picker, Placement = PlacementMode.Custom, CustomPopupPlacementCallback = PlacePicker, AllowsTransparency = true, StaysOpen = false, PopupAnimation = PopupAnimation.None };
            Children.Add(_popup);
            _popup.Closed += (_, _) => {
                _ignoreClickUntil = Mouse.LeftButton == MouseButtonState.Pressed && _picker.IsMouseOver ? Environment.TickCount64 + 250 : 0;
                _view?.CommitPendingInput(); Flush();
                _draft = _view?.CaptureDraft(); _draftValue = _read();
                if (_view is not null) { _view.Changed -= Preview; _view.CommitRequested -= Flush; }
                if (_read() != _openingValue && ColorValues.TryParse(_read(), out var chosen))
                {
                    Recent.Remove(chosen.Hex);
                    Recent.Insert(0, chosen.Hex);
                    if (Recent.Count > 6) Recent.RemoveAt(6);
                }
                _view = null; _restoreOpening = null;
                _popup.Child = null;
                if (_returnFocus && _owner?.IsActive == true && _picker.IsVisible) _picker.Focus();
                _returnFocus = false;
            };
        }
        _popup.Child = frame; _popup.IsOpen = true;
        Dispatcher.BeginInvoke(() => { if (_popup.IsOpen) view.ColorArea.Focus(); }, DispatcherPriority.Input);
    }
    private static CustomPopupPlacement[] PlacePicker(Size popup, Size target, Point offset)
    {
        // WPF picks the first fully visible candidate on the target monitor.
        const double gap = 6;
        var middle = (target.Height - popup.Height) / 2;
        return new[]
        {
            new CustomPopupPlacement(new Point(target.Width + gap, middle), PopupPrimaryAxis.Vertical),
            new CustomPopupPlacement(new Point(-popup.Width - gap, middle), PopupPrimaryAxis.Vertical),
            new CustomPopupPlacement(new Point(0, target.Height + gap), PopupPrimaryAxis.Horizontal),
            new CustomPopupPlacement(new Point(0, -popup.Height - gap), PopupPrimaryAxis.Horizontal)
        };
    }
    private void Close(bool returnFocus)
    { _returnFocus = returnFocus; _view?.CommitPendingInput(); Flush(); if (_popup is not null) _popup.IsOpen = false; }
    private void OwnerClosing(object? sender, CancelEventArgs e) => Close(false);
    private void OwnerMoved(object? sender, EventArgs e) => Close(false);
    private void OwnerResized(object sender, SizeChangedEventArgs e) => Close(false);
    private void OwnerDeactivated(object? sender, EventArgs e) => Close(false);
}
