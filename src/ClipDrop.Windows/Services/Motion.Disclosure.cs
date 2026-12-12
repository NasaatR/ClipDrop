using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using ClipDrop.Core;

namespace ClipDrop.Windows.Services;

public static partial class Motion
{
    private sealed class Disclosure
    {
        public readonly ScaleTransform Scale = new(1, 1);
        public readonly TranslateTransform Move = new();
        public readonly TransformGroup Group;
        public bool Active;
        public int Revision;
        public Action? Hide;
        public Disclosure() { Group = new(); Group.Children.Add(Scale); Group.Children.Add(Move); }
        public void Stop()
        {
            Active = false; Revision++; Hide = null;
            Scale.BeginAnimation(ScaleTransform.ScaleXProperty, null); Scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            Move.BeginAnimation(TranslateTransform.XProperty, null);
            Move.BeginAnimation(TranslateTransform.YProperty, null);
            Scale.ScaleX = Scale.ScaleY = 1; Move.X = Move.Y = 0;
        }
    }
    private static readonly ConditionalWeakTable<FrameworkElement, Disclosure> DisclosureStates = new();
    private static readonly List<WeakReference<FrameworkElement>> Disclosures = new();
    public static int DurationMs { get; private set; } = 240;
    private static bool _spring = true;
    public static double IconScale { get; private set; } = InteractionSettings.DefaultIconZoom / 100;
    public static double TextScale { get; private set; } = InteractionSettings.DefaultTextZoom / 100;
    public static double HoverDuration { get; private set; } = InteractionSettings.DefaultHoverResponse / 1000;
    public static double DimmingMs { get; private set; } = InteractionSettings.DefaultDimmingDuration;
    public static void Configure(ShelfSettings settings)
    {
        IconScale = Appearance.Bound(settings.HoverIconScale, 0, InteractionSettings.MaximumIconZoom, InteractionSettings.DefaultIconZoom) / 100;
        TextScale = Appearance.Bound(settings.HoverTextScale, 0, 15, InteractionSettings.DefaultTextZoom) / 100;
        HoverDuration = Appearance.Bound(settings.HoverResponse, InteractionSettings.MinimumHoverResponse, InteractionSettings.MaximumHoverResponse, InteractionSettings.DefaultHoverResponse) / 1000;
        DimmingMs = Appearance.Bound(settings.DimmingDuration, 0, 400, InteractionSettings.DefaultDimmingDuration);
        var duration = (int)Appearance.Bound(settings.MotionDuration, 40, 2000, 240);
        var spring = settings.MotionStyle != "Soft";
        if (DurationMs != duration || _spring != spring) { StopDisclosures(); }
        DurationMs = duration; _spring = spring;
    }
    private static void StopDisclosures()
    {
        // A hide callback may start another disclosure. Finish the old clocks
        // first, then invoke callbacks outside the collection traversal.
        var previous = Disclosures.ToArray();
        Disclosures.Clear();
        foreach (var reference in previous)
        {
            if (!reference.TryGetTarget(out var element) || !DisclosureStates.TryGetValue(element, out var state) || !state.Active) continue;
            var hide = state.Hide;
            state.Stop();
            element.BeginAnimation(UIElement.OpacityProperty, null); element.Opacity = 1;
            hide?.Invoke();
        }
    }
    public static void Conceal(FrameworkElement surface, Action hide, bool immediate = false)
    {
        var state = DisclosureStates.GetOrCreateValue(surface);
        var opacity = surface.Opacity; var scaleX = state.Scale.ScaleX; var scaleY = state.Scale.ScaleY; var x = state.Move.X; var y = state.Move.Y;
        state.Stop();
        if (immediate || !Allowed || !surface.IsVisible)
        { surface.BeginAnimation(UIElement.OpacityProperty, null); surface.Opacity = 1; hide(); return; }
        state.Scale.ScaleX = scaleX; state.Scale.ScaleY = scaleY; state.Move.X = x; state.Move.Y = y;
        state.Active = true; state.Hide = hide; var revision = state.Revision;
        Disclosures.RemoveAll(reference => !reference.TryGetTarget(out var target) || ReferenceEquals(target, surface));
        Disclosures.Add(new(surface));
        var fade = new DoubleAnimation(opacity, 0, TimeSpan.FromMilliseconds(Math.Clamp(DurationMs * .55, 90, 220))) {
            FillBehavior = FillBehavior.HoldEnd, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
        };
        fade.Completed += (_, _) => {
            if (state.Revision != revision) return;
            var finish = state.Hide; state.Stop();
            surface.BeginAnimation(UIElement.OpacityProperty, null); surface.Opacity = 1;
            finish?.Invoke();
        };
        surface.BeginAnimation(UIElement.OpacityProperty, fade, HandoffBehavior.SnapshotAndReplace);
    }
    public static void Disclose(FrameworkElement surface, Point origin, bool horizontal = false)
    {
        var state = DisclosureStates.GetOrCreateValue(surface);
        var previous = surface.Opacity;
        var interrupted = state.Active;
        var scale = interrupted ? state.Scale.ScaleX : horizontal ? 1 : .965;
        var moveProperty = horizontal ? TranslateTransform.XProperty : TranslateTransform.YProperty;
        var travel = interrupted ? (double)state.Move.GetValue(moveProperty)
            : horizontal ? (origin.X > .5 ? 8 : -8) : (origin.Y < .5 ? -7 : 7);
        state.Stop();
        surface.RenderTransform = state.Group; surface.RenderTransformOrigin = origin;
        if (!Allowed) { surface.Opacity = 1; surface.BeginAnimation(UIElement.OpacityProperty, null); return; }
        surface.Opacity = interrupted ? previous : .35;
        state.Active = true; var revision = state.Revision;
        Disclosures.RemoveAll(reference => !reference.TryGetTarget(out var target) || ReferenceEquals(target, surface));
        Disclosures.Add(new(surface));
        var duration = TimeSpan.FromMilliseconds(DurationMs);
        var fade = new DoubleAnimation(interrupted ? previous : .35, 1, duration) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.HoldEnd };
        fade.Completed += (_, _) => {
            if (state.Revision != revision) return;
            surface.Opacity = 1; state.Stop(); surface.BeginAnimation(UIElement.OpacityProperty, null);
        };
        surface.BeginAnimation(UIElement.OpacityProperty, fade);
        state.Move.BeginAnimation(moveProperty, new DoubleAnimation(travel, 0, duration) { EasingFunction = new QuinticEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop });
        foreach (var property in new[] { ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty })
        {
            var animation = new DoubleAnimationUsingKeyFrames { Duration = duration, FillBehavior = FillBehavior.Stop };
            animation.KeyFrames.Add(new DiscreteDoubleKeyFrame(scale, KeyTime.FromPercent(0)));
            if (_spring && !horizontal) animation.KeyFrames.Add(new SplineDoubleKeyFrame(1.006, KeyTime.FromPercent(.72), new KeySpline(.16, 1, .3, 1)));
            animation.KeyFrames.Add(new SplineDoubleKeyFrame(1, KeyTime.FromPercent(1), new KeySpline(.22, .75, .3, 1)));
            state.Scale.BeginAnimation(property, animation);
        }
    }
}
