using System;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Input;
using System.Windows.Media;
using ClipDrop.Core;

namespace ClipDrop.Windows.Views;

// Native vector color plane: frozen gradients, no per-pixel bitmap generation.
public sealed class ColorPlane : FrameworkElement
{
    private HsvColor _value;
    private Brush _color = Freeze(new SolidColorBrush(Color.FromRgb(54, 54, 54)));
    private static readonly Brush WhiteFade = Freeze(new LinearGradientBrush(Colors.White, Colors.Transparent, 0));
    private static readonly Brush BlackFade = Freeze(new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Colors.Black, 90));
    private static readonly Pen OuterRing = Freeze(new Pen(Brushes.Black, 3));
    private static readonly Pen InnerRing = Freeze(new Pen(Brushes.White, 1.5));
    public event Action<HsvColor>? Changed;
    public event Action? CommitRequested;
    public HsvColor Value => _value;
    private static T Freeze<T>(T value) where T : Freezable { value.Freeze(); return value; }
    public ColorPlane()
    {
        Focusable = true; Cursor = Cursors.Cross; SnapsToDevicePixels = true;
        ToolTip = "Arrows: saturation / brightness · Shift: fine steps";
        AutomationProperties.SetName(this, "Color saturation and brightness");
        LostMouseCapture += (_, _) => CommitRequested?.Invoke();
        IsKeyboardFocusWithinChanged += (_, _) => InvalidateVisual();
    }
    public void Set(HsvColor value)
    {
        var next = new HsvColor((value.Hue % 360 + 360) % 360, Math.Clamp(value.Saturation, 0, 1), Math.Clamp(value.Value, 0, 1));
        if (_value == next) return;
        if (_value.Hue != next.Hue)
        {
            var rgb = ColorValues.FromHsv(new(next.Hue, 1, 1));
            var y = ThemeColors.Gray(rgb.R, rgb.G, rgb.B);
            _color = Freeze(new SolidColorBrush(Color.FromRgb(y, y, y)));
        }
        _value = next; InvalidateVisual();
    }
    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc); var rectangle = new Rect(0, 0, ActualWidth, ActualHeight);
        if (rectangle.IsEmpty || ActualWidth <= 0 || ActualHeight <= 0) return;
        dc.PushClip(new RectangleGeometry(rectangle, 6, 6));
        dc.DrawRectangle(_color, null, rectangle); dc.DrawRectangle(WhiteFade, null, rectangle); dc.DrawRectangle(BlackFade, null, rectangle);
        var point = new Point(Math.Clamp(_value.Saturation * ActualWidth, 5, Math.Max(5, ActualWidth - 5)), Math.Clamp((1 - _value.Value) * ActualHeight, 5, Math.Max(5, ActualHeight - 5)));
        dc.DrawEllipse(null, OuterRing, point, 4, 4); dc.DrawEllipse(null, InnerRing, point, 4, 4); dc.Pop();
        if (IsKeyboardFocusWithin) dc.DrawRoundedRectangle(null, InnerRing, new Rect(1, 1, Math.Max(0, ActualWidth - 2), Math.Max(0, ActualHeight - 2)), 6, 6);
    }
    private void Choose(Point point) => Choose(new HsvColor(_value.Hue, Math.Clamp(point.X / Math.Max(1, ActualWidth), 0, 1), 1 - Math.Clamp(point.Y / Math.Max(1, ActualHeight), 0, 1)));
    private void Choose(HsvColor value)
    {
        var old = _value;
        Set(value);
        if (old == _value) return;
        Changed?.Invoke(_value);
        if (UIElementAutomationPeer.FromElement(this) is ColorPlanePeer peer)
            peer.RaisePropertyChangedEvent(ValuePatternIdentifiers.ValueProperty, Display(old), Display(_value));
    }
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    { base.OnMouseLeftButtonDown(e); Focus(); CaptureMouse(); Choose(e.GetPosition(this)); e.Handled = true; }
    protected override void OnMouseMove(MouseEventArgs e)
    { base.OnMouseMove(e); if (IsMouseCaptured && e.LeftButton == MouseButtonState.Pressed) { Choose(e.GetPosition(this)); e.Handled = true; } }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    { base.OnMouseLeftButtonUp(e); if (IsMouseCaptured) { Choose(e.GetPosition(this)); ReleaseMouseCapture(); e.Handled = true; } }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e); var step = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? .001 : .01;
        var s = _value.Saturation; var v = _value.Value;
        switch (e.Key)
        {
            case Key.Left: s -= step; break; case Key.Right: s += step; break;
            case Key.Up: v += step; break; case Key.Down: v -= step; break;
            case Key.Home: s = 0; break; case Key.End: s = 1; break;
            case Key.PageUp: v += .1; break; case Key.PageDown: v -= .1; break;
            default: return;
        }
        Choose(new HsvColor(_value.Hue, s, v)); CommitRequested?.Invoke(); e.Handled = true;
    }
    private static string Display(HsvColor value) => FormattableString.Invariant($"{value.Saturation * 100:0.##}, {value.Value * 100:0.##}");
    protected override AutomationPeer OnCreateAutomationPeer() => new ColorPlanePeer(this);
    private sealed class ColorPlanePeer(ColorPlane plane) : FrameworkElementAutomationPeer(plane), IValueProvider
    {
        protected override string GetClassNameCore() => nameof(ColorPlane);
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Custom;
        protected override string GetHelpTextCore() => "Saturation and brightness in percent. Arrow keys adjust; Shift adjusts by one tenth of a percent. RGB fields are also available.";
        public override object? GetPattern(PatternInterface patternInterface) => patternInterface == PatternInterface.Value ? this : base.GetPattern(patternInterface);
        public bool IsReadOnly => !plane.IsEnabled;
        public string Value => Display(plane._value);
        public void SetValue(string value)
        {
            var parts = value.Split(',');
            if (parts.Length != 2 || !double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var s) || !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var v) || !double.IsFinite(s) || !double.IsFinite(v) || s is < 0 or > 100 || v is < 0 or > 100)
                throw new ArgumentException("Enter saturation, brightness as percentages.");
            if (!plane.IsEnabled) throw new ElementNotEnabledException();
            plane.Choose(new HsvColor(plane._value.Hue, s / 100, v / 100)); plane.CommitRequested?.Invoke();
        }
    }
}
