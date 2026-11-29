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
    private readonly TextBlock _value = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
    private readonly TextBlock _source = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0), FontSize = 11 };
    private readonly TextBlock _status = new() { FontSize = 10.5, TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 3, 0, 0) };
    private readonly DispatcherTimer _preview = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private Popup? _popup;
    private ColorPickerView? _view;
    private Window? _owner;
    private string? _pending;
    private string _openingValue = "";
    private readonly Func<Action>? _captureRestore;
    private Action? _restoreOpening;
    private bool _writing, _returnFocus;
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
        _sample.SetResourceReference(Border.BorderBrushProperty, "Stroke");
        _source.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        var customFace = new StackPanel { Orientation = Orientation.Horizontal };
        customFace.Children.Add(_sample); customFace.Children.Add(_value); customFace.Children.Add(_source);
        _picker = new Button { Content = customFace, Height = 34, MinHeight = 0, Padding = new Thickness(8, 0, 8, 0), Margin = new Thickness(0), ToolTip = "Choose color" };
        System.Windows.Automation.AutomationProperties.SetName(_picker, name + " color picker");
        _picker.Click += (_, _) =>
        {
            if (Environment.TickCount64 < _ignoreClickUntil) { _ignoreClickUntil = 0; return; }
            if (_popup?.IsOpen == true) Close(true);
            else Open();
        };
        var paste = new Button { Content = new AppIcon { Kind = "Paste", Width = 15, Height = 15 }, Width = 32, Height = 32, MinHeight = 0, Padding = new Thickness(4), Margin = new Thickness(6, 0, 0, 0), ToolTip = "Paste color · HEX or rgb(r,g,b)" };
        System.Windows.Automation.AutomationProperties.SetName(paste, "Paste " + name + " color"); paste.Click += (_, _) => Paste();
        var automatic = ResetButton.Create(name + " to theme color", "Use the theme color · remove this override");
        System.Windows.Automation.AutomationProperties.SetName(automatic, "Reset " + name + " to theme color"); automatic.Click += (_, _) => Set("");
        DockPanel.SetDock(automatic, Dock.Right); actions.Children.Add(automatic);
        DockPanel.SetDock(paste, Dock.Right); actions.Children.Add(paste);
        actions.Children.Add(_picker); Children.Add(actions);
        SetRow(_status, 1); _status.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        System.Windows.Automation.AutomationProperties.SetLiveSetting(_status, System.Windows.Automation.AutomationLiveSetting.Polite); Children.Add(_status);
        _preview.Tick += (_, _) => Flush();
        Loaded += (_, _) => {
            _ignoreClickUntil = 0; _owner = Window.GetWindow(this);
            if (_owner is not null) { _owner.Closing += OwnerClosing; _owner.LocationChanged += OwnerMoved; _owner.SizeChanged += OwnerResized; _owner.Deactivated += OwnerDeactivated; }
            Sync();
        };
        IsVisibleChanged += (_, _) => { if (!IsVisible) Close(false); };
        Unloaded += (_, _) => {
            Close(false); _preview.Stop();
            if (_owner is not null) { _owner.Closing -= OwnerClosing; _owner.LocationChanged -= OwnerMoved; _owner.SizeChanged -= OwnerResized; _owner.Deactivated -= OwnerDeactivated; _owner = null; }
        };
        Sync();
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
            _value.Text = color.Hex;
            _source.Text = _read().Length == 0 ? "Theme" : "Custom";
            _picker.ToolTip = "Edit " + _name.ToLowerInvariant() + " · " + color.Hex;
            System.Windows.Automation.AutomationProperties.SetItemStatus(_picker, _source.Text + " · " + color.Hex);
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
        if (!AppearanceStyle.TryColor(value, out var normalized)) return;
        _writing = true;
        try
        {
            if (_read() != normalized || _forceWrite?.Invoke() == true) _write(normalized);
            Sync();
        }
        finally { _writing = false; }
        _status.Visibility = Visibility.Collapsed;
    }
    private void Preview(string value)
    { _pending = value; if (!_preview.IsEnabled) _preview.Start(); }
    public void Flush()
    { _view?.FlushChannels(); _preview.Stop(); if (_pending is not { } color) return; _pending = null; Set(color); }
    private void Paste()
    {
        try
        {
            if (!Clipboard.ContainsText() || !ColorValues.TryParse(Clipboard.GetText(), out var color))
            { ShowStatus("Copy a color such as #123ABC, #ABC or rgb(18,52,86)"); return; }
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
        frame.SetResourceReference(Border.BackgroundProperty, "Raised"); frame.SetResourceReference(Border.BorderBrushProperty, "Stroke");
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
