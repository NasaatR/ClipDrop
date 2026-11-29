using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using ClipDrop.Core;

namespace ClipDrop.Windows.Views;

public sealed class ScrubSlider : Slider
{
    public static readonly DependencyProperty PositionProperty = DependencyProperty.Register(nameof(Position), typeof(double), typeof(ScrubSlider), new PropertyMetadata(0d));
    public static readonly DependencyProperty ScaleExponentProperty = DependencyProperty.Register(nameof(ScaleExponent), typeof(double), typeof(ScrubSlider), new PropertyMetadata(1d, ScaleChanged));
    public double Position { get => (double)GetValue(PositionProperty); private set => SetValue(PositionProperty, value); }
    public double ScaleExponent { get => (double)GetValue(ScaleExponentProperty); set => SetValue(ScaleExponentProperty, value); }
    private double _startValue, _grabOffset, _fineOriginX, _fineOriginPosition;
    private bool _fine;
    public bool IsScrubbing { get; private set; }
    public event Action? ScrubCompleted;
    public event Action? ResetRequested;
    public event Action? BoundaryInteracted;
    public ScrubSlider()
    {
        Style = (Style)Application.Current.FindResource("ScrubSliderStyle");
        IsMoveToPointEnabled = true; IsSnapToTickEnabled = false;
    }
    protected override void OnValueChanged(double oldValue, double newValue)
    { base.OnValueChanged(oldValue, newValue); UpdatePosition(); }
    protected override void OnMinimumChanged(double oldMinimum, double newMinimum)
    { base.OnMinimumChanged(oldMinimum, newMinimum); UpdatePosition(); }
    protected override void OnMaximumChanged(double oldMaximum, double newMaximum)
    { base.OnMaximumChanged(oldMaximum, newMaximum); UpdatePosition(); }
    private void UpdatePosition() => Position = SliderScale.Position(Value, Minimum, Maximum, ScaleExponent);
    private static void ScaleChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    { var rail = (ScrubSlider)d; rail.CancelScrub(); rail.UpdatePosition(); }
    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (!IsEnabled) return;
        if (e.ClickCount >= 2 && e.ClickCount % 2 == 0 && ResetRequested is not null)
        {
            if (!IsKeyboardFocused) Focus();
            CancelScrub();
            ResetRequested();
            e.Handled = true;
            return;
        }
        Focus(); ApplyTemplate();
        if (GetTemplateChild("PART_Track") is not Track track) { base.OnPreviewMouseLeftButtonDown(e); return; }
        _startValue = Value; _grabOffset = 0; var point = e.GetPosition(track);
        if (track.Thumb is { } thumb)
        { var left = thumb.TranslatePoint(new Point(), track).X; if (point.X >= left && point.X <= left + thumb.ActualWidth) _grabOffset = point.X - left - thumb.ActualWidth / 2; }
        _fine = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift); _fineOriginX = point.X; _fineOriginPosition = Position;
        if (!CaptureMouse()) return;
        IsScrubbing = true; FromPoint(point, track); e.Handled = true;
    }
    protected override void OnPreviewMouseMove(MouseEventArgs e)
    {
        if (!IsScrubbing) { base.OnPreviewMouseMove(e); return; }
        if (e.LeftButton != MouseButtonState.Pressed) { Finish(); return; }
        if (GetTemplateChild("PART_Track") is Track track) FromPoint(e.GetPosition(track), track);
        e.Handled = true;
    }
    protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (!IsScrubbing) { base.OnPreviewMouseLeftButtonUp(e); return; }
        if (GetTemplateChild("PART_Track") is Track track) FromPoint(e.GetPosition(track), track);
        Finish(); e.Handled = true;
    }
    protected override void OnLostMouseCapture(MouseEventArgs e) { base.OnLostMouseCapture(e); if (!IsMouseCaptured) Finish(); }
    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (IsScrubbing && e.Key == Key.Escape) { Value = _startValue; Finish(); e.Handled = true; return; }
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) && e.Key is Key.Left or Key.Right or Key.Up or Key.Down)
        {
            Value = Math.Clamp(Value + (e.Key is Key.Right or Key.Up ? 1 : -1) * SmallChange / 10, Minimum, Maximum);
            BoundaryInteracted?.Invoke();
            e.Handled = true;
            return;
        }
        if (e.Key is Key.Left or Key.Right or Key.Up or Key.Down or Key.Home or Key.End or Key.PageUp or Key.PageDown)
        {
            base.OnPreviewKeyDown(e);
            BoundaryInteracted?.Invoke();
            return;
        }
        base.OnPreviewKeyDown(e);
    }
    private void FromPoint(Point point, Track track)
    {
        var thumb = track.Thumb?.ActualWidth ?? 28; var length = track.ActualWidth - thumb;
        if (length <= 0 || Maximum <= Minimum) return;
        var fine = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        if (fine != _fine)
        {
            _fine = fine; _fineOriginX = point.X; _fineOriginPosition = Position;
            _grabOffset = point.X - thumb / 2 - (IsDirectionReversed ? 1 - Position : Position) * length;
        }
        var fraction = _fine ? _fineOriginPosition + (point.X - _fineOriginX) / length * .1 * (IsDirectionReversed ? -1 : 1)
            : (point.X - thumb / 2 - _grabOffset) / length;
        if (!_fine && IsDirectionReversed) fraction = 1 - fraction;
        SetCurrentValue(ValueProperty, SliderScale.Value(fraction, Minimum, Maximum, ScaleExponent));
    }
    private void Finish()
    { if (!IsScrubbing) return; IsScrubbing = false; if (IsMouseCaptured) ReleaseMouseCapture(); ScrubCompleted?.Invoke(); }
    public void CancelScrub() { IsScrubbing = false; if (IsMouseCaptured) ReleaseMouseCapture(); }
}
