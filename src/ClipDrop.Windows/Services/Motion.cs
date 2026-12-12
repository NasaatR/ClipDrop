using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Animation;
using ClipDrop.Core;

namespace ClipDrop.Windows.Services;

public static partial class Motion
{
    private static bool _enabled = true;
    private static readonly List<WeakReference<Button>> Buttons = new();
    private static readonly List<WeakReference<TranslateTransform>> Switches = new();
    private static readonly List<WeakReference<FrameworkElement>> Reveals = new();
    private static readonly List<WeakReference<FrameworkElement>> DownloadRows = new();
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<FrameworkElement, object> KnownDownloadRows = new();
    public static bool Enabled
    {
        get => _enabled;
        set
        {
            if (_enabled == value) return;
            _enabled = value;
            if (!value) StopAnimations();
        }
    }

    internal static event Action? Settling;
    internal static void StopAnimations()
    {
        StopDisclosures(); StopRowHovers();
        DownloadRows.RemoveAll(reference => { if (!reference.TryGetTarget(out var content)) return true; content.BeginAnimation(UIElement.OpacityProperty, null); return false; });
        Switches.RemoveAll(reference => {
            if (!reference.TryGetTarget(out var offset)) return true;
            offset.BeginAnimation(TranslateTransform.XProperty, null);
            return false;
        });
        Buttons.RemoveAll(reference => {
            if (!reference.TryGetTarget(out var button)) return true;
            ResetPress(button); return false;
        });
        Reveals.RemoveAll(reference => { if (!reference.TryGetTarget(out var surface)) return true; surface.BeginAnimation(UIElement.OpacityProperty, null); return false; });
        Settling?.Invoke();
    }

    public static bool Allowed => Enabled && SystemParameters.ClientAreaAnimation;
    public static readonly DependencyProperty FeedbackProperty = DependencyProperty.RegisterAttached("Feedback", typeof(bool), typeof(Motion), new PropertyMetadata(false, Changed));
    public static void SetFeedback(DependencyObject target, bool value) => target.SetValue(FeedbackProperty, value);
    public static bool GetFeedback(DependencyObject target) => (bool)target.GetValue(FeedbackProperty);
    private static readonly DependencyProperty PressedProperty = DependencyProperty.RegisterAttached(
        "Pressed", typeof(bool), typeof(Motion), new PropertyMetadata(false, PressChanged));

    private static void Changed(DependencyObject target, DependencyPropertyChangedEventArgs args)
    {
        if (target is not Button button) return;
        if (args.NewValue is not true)
        {
            BindingOperations.ClearBinding(button, PressedProperty);
            button.Unloaded -= ButtonUnloaded;
            ResetPress(button);
            Buttons.RemoveAll(r => !r.TryGetTarget(out var b) || ReferenceEquals(b, button));
            return;
        }
        Buttons.Add(new(button));
        if (Buttons.Count > 512) Buttons.RemoveAll(reference => !reference.TryGetTarget(out _));
        button.RenderTransformOrigin = new Point(.5, .5);
        button.RenderTransform = new ScaleTransform(1, 1);
        // Follow the control's actual state, including capture loss and Space.
        // No queued mouse/key callbacks can land on a recycled button.
        button.SetBinding(PressedProperty, new Binding(nameof(Button.IsPressed)) { Source = button, Mode = BindingMode.OneWay });
        button.Unloaded += ButtonUnloaded;
    }
    private static void ButtonUnloaded(object sender, RoutedEventArgs e) => ResetPress((Button)sender);
    private static void ResetPress(Button button)
    {
        if (button.RenderTransform is not ScaleTransform { IsFrozen: false } scale) return;
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        scale.ScaleX = scale.ScaleY = 1;
    }
    private static void PressChanged(DependencyObject target, DependencyPropertyChangedEventArgs args)
    {
        if (target is not Button button || !button.IsLoaded || !GetFeedback(button) ||
            button.RenderTransform is not ScaleTransform { IsFrozen: false } scale) return;
        var pressed = args.NewValue is true && button.IsEnabled && Allowed;
        // Limit edge travel on long labels. Never expand outside a zero-gap tile.
        var value = pressed ? 1 - Math.Min(.045, 2.4 / Math.Max(1, button.ActualWidth)) : 1;
        var ms = pressed ? Math.Clamp(DurationMs / 3, 45, 90) : Math.Clamp(DurationMs / 2, 65, 145);
        Animate(scale, ScaleTransform.ScaleXProperty, value, ms);
        Animate(scale, ScaleTransform.ScaleYProperty, value, ms);
    }

    public static readonly DependencyProperty SwitchOnProperty = DependencyProperty.RegisterAttached(
        "SwitchOn", typeof(bool), typeof(Motion), new PropertyMetadata(false, SwitchChanged));
    public static void SetSwitchOn(DependencyObject element, bool value) => element.SetValue(SwitchOnProperty, value);
    public static bool GetSwitchOn(DependencyObject element) => (bool)element.GetValue(SwitchOnProperty);
    private static void SwitchChanged(DependencyObject target, DependencyPropertyChangedEventArgs args)
    {
        if (target is not FrameworkElement knob) return;
        if (knob.RenderTransform is not TranslateTransform { IsFrozen: false } offset)
        {
            offset = new TranslateTransform();
            knob.RenderTransform = offset;
            Switches.Add(new(offset));
            if (Switches.Count > 512) Switches.RemoveAll(r => !r.TryGetTarget(out _));
            knob.Unloaded += (_, _) => offset.BeginAnimation(TranslateTransform.XProperty, null);
        }
        // 34 DIP track minus two 1 DIP strokes, two 2 DIP margins and a 14 DIP knob.
        Animate(offset, TranslateTransform.XProperty, args.NewValue is true ? 14 : 0,
            knob.IsVisible ? Math.Clamp(DurationMs / 2, 65, 160) : 0);
    }

    private static void Animate(Animatable target, DependencyProperty property, double value, int ms)
    {
        var from = (double)target.GetValue(property);
        target.BeginAnimation(property, null);
        target.SetValue(property, value);
        if (!Allowed || ms == 0 || Math.Abs(from - value) < .001) return;
        var animation = new DoubleAnimation(from, value, TimeSpan.FromMilliseconds(ms)) {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop
        };
        var clock = animation.CreateClock();
        clock.Completed += (_, _) => clock.Controller?.Remove();
        target.ApplyAnimationClock(property, clock, HandoffBehavior.SnapshotAndReplace);
    }

    public static void Reveal(FrameworkElement surface) => FadeIn(surface, .55, Math.Clamp(DurationMs * 2 / 3, 75, 180));
    internal static void FilterChanged(FrameworkElement surface) => FadeIn(surface, .82, Math.Clamp(DurationMs / 2, 60, 120));
    private static void FadeIn(FrameworkElement surface, double factor, int ms)
    {
        var current = surface.Opacity;
        surface.BeginAnimation(UIElement.OpacityProperty, null);
        var target = surface.Opacity;
        if (!Allowed || target <= 0) return;
        Reveals.RemoveAll(reference => !reference.TryGetTarget(out var element) || ReferenceEquals(element, surface));
        Reveals.Add(new(surface));
        var from = current < target ? current : target * factor;
        var animation = new DoubleAnimation(from, target, TimeSpan.FromMilliseconds(ms)) {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop
        };
        var clock = animation.CreateClock();
        clock.Completed += (_, _) => clock.Controller?.Remove();
        surface.ApplyAnimationClock(UIElement.OpacityProperty, clock, HandoffBehavior.SnapshotAndReplace);
    }
    public static void DownloadText(FrameworkElement text, bool active)
        => RowHover(text, active, TextScale, 0, new Point(0, .5));
    public static void DownloadEmphasis(FrameworkElement content, bool dim)
    {
        if (!KnownDownloadRows.TryGetValue(content, out _))
        {
            KnownDownloadRows.Add(content, new object()); DownloadRows.Add(new(content));
            if (DownloadRows.Count > 512) DownloadRows.RemoveAll(reference => !reference.TryGetTarget(out _));
        }
        var target = dim ? content.Tag is double opacity ? opacity : InteractionSettings.DefaultInactiveVisibility / 100 : 1d;
        if (Math.Abs((double)content.GetAnimationBaseValue(UIElement.OpacityProperty) - target) > .001)
        {
            var from = content.Opacity; content.BeginAnimation(UIElement.OpacityProperty, null); content.Opacity = target;
            if (Allowed && DimmingMs > 0) content.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(from, target, TimeSpan.FromMilliseconds(DimmingMs)) {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop });
        }
    }
    public static void ResetDownloadText(FrameworkElement text)
        => ResetHover(text);
    public static void Arrive(Button button)
    {
        Reveal(button);
        if (!Allowed || button.RenderTransform is not ScaleTransform scale) return;
        scale.ScaleX = scale.ScaleY = 1;
        foreach (var property in new[] { ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty })
            scale.BeginAnimation(property, new DoubleAnimation(.92, 1, TimeSpan.FromMilliseconds(Math.Clamp(DurationMs * 2 / 3, 75, 180))) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop });
    }
}
