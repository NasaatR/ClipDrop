using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using ClipDrop.Core;

namespace ClipDrop.Windows.Services;

public static partial class Motion
{
    private static bool _enabled = true;
    private static readonly List<WeakReference<Button>> Buttons = new();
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
        Buttons.RemoveAll(reference => {
            if (!reference.TryGetTarget(out var button)) return true;
            if (button.RenderTransform is ScaleTransform scale) { scale.BeginAnimation(ScaleTransform.ScaleXProperty, null); scale.BeginAnimation(ScaleTransform.ScaleYProperty, null); scale.ScaleX = scale.ScaleY = 1; }
            button.BeginAnimation(UIElement.OpacityProperty, null); return false;
        });
        Reveals.RemoveAll(reference => { if (!reference.TryGetTarget(out var surface)) return true; surface.BeginAnimation(UIElement.OpacityProperty, null); surface.Opacity = 1; return false; });
        Settling?.Invoke();
    }

    public static bool Allowed => Enabled && SystemParameters.ClientAreaAnimation;
    public static readonly DependencyProperty FeedbackProperty = DependencyProperty.RegisterAttached("Feedback", typeof(bool), typeof(Motion), new PropertyMetadata(false, Changed));
    public static void SetFeedback(DependencyObject target, bool value) => target.SetValue(FeedbackProperty, value);
    public static bool GetFeedback(DependencyObject target) => (bool)target.GetValue(FeedbackProperty);
    private static void Changed(DependencyObject target, DependencyPropertyChangedEventArgs args)
    {
        if (target is not Button button || args.NewValue is not true) return;
        Buttons.Add(new WeakReference<Button>(button));
        if (Buttons.Count > 512) Buttons.RemoveAll(reference => !reference.TryGetTarget(out _));
        button.RenderTransformOrigin = new Point(.5, .5);
        button.RenderTransform = new ScaleTransform(1, 1);
        void Update()
        {
            if (!button.IsLoaded || button.RenderTransform is not ScaleTransform scale) return;
            // Never grow beyond the cell: zero-spacing virtualized rows clip it.
            var next = button.IsPressed ? .94 : 1;
            Animate(scale, ScaleTransform.ScaleXProperty, Allowed ? next : 1, 110);
            Animate(scale, ScaleTransform.ScaleYProperty, Allowed ? next : 1, 110);
        }
        button.MouseEnter += (_, _) => Update(); button.MouseLeave += (_, _) => Update();
        button.PreviewKeyDown += (_, e) => { if (!e.IsRepeat && e.Key == Key.Space) button.Dispatcher.BeginInvoke(new Action(Update)); };
        button.PreviewKeyUp += (_, e) => { if (e.Key == Key.Space) button.Dispatcher.BeginInvoke(new Action(Update)); };
        button.LostKeyboardFocus += (_, _) => Update();
        button.PreviewMouseLeftButtonDown += (_, _) => button.Dispatcher.BeginInvoke(new Action(Update));
        button.PreviewMouseLeftButtonUp += (_, _) => button.Dispatcher.BeginInvoke(new Action(Update));
        button.LostMouseCapture += (_, _) => Update(); button.IsEnabledChanged += (_, _) => Update();
        button.Unloaded += (_, _) => { if (button.RenderTransform is ScaleTransform scale) { scale.BeginAnimation(ScaleTransform.ScaleXProperty, null); scale.BeginAnimation(ScaleTransform.ScaleYProperty, null); scale.ScaleX = scale.ScaleY = 1; } };
    }
    private static void Animate(Animatable target, DependencyProperty property, double value, int ms)
    {
        var from = (double)target.GetValue(property);
        if (Math.Abs(from - value) < .001 && Math.Abs((double)target.GetAnimationBaseValue(property) - value) < .001) return;
        target.BeginAnimation(property, null); target.SetValue(property, value);
        if (Allowed && Math.Abs(from - value) > .001) target.BeginAnimation(property, new DoubleAnimation(from, value, TimeSpan.FromMilliseconds(ms)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop });
    }
    public static void Reveal(FrameworkElement surface)
    {
        surface.BeginAnimation(UIElement.OpacityProperty, null);
        surface.Opacity = 1;
        if (!Allowed) return;
        Reveals.RemoveAll(reference => !reference.TryGetTarget(out var target) || ReferenceEquals(target, surface));
        Reveals.Add(new WeakReference<FrameworkElement>(surface));
        surface.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(.45, 1, TimeSpan.FromMilliseconds(160)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop });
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
            scale.BeginAnimation(property, new DoubleAnimation(.8, 1, TimeSpan.FromMilliseconds(180)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop });
    }
}
