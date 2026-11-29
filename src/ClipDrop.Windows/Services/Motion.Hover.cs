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
    private sealed class HoverState
    {
        public readonly MatrixTransform Transform = new();
        public HoverTransition Transition;
        public AnimationClock? Clock;
        public bool Active;
        public bool? Animated;
        public int Revision;
        public double ScaleAmount, Lift;
        public HoverState(FrameworkElement icon, double amount, double lift, Point origin)
        { ScaleAmount = amount; Lift = lift; icon.RenderTransform = Transform; icon.RenderTransformOrigin = origin; }
        public void Settle(double target)
        {
            Transition = new(target, 0, target) { Duration = HoverDuration };
            Transform.Matrix = HoverMatrixAnimation.MatrixAt(target, ScaleAmount, Lift);
            Transform.ApplyAnimationClock(MatrixTransform.MatrixProperty, null);
            Clock?.Controller?.Remove(); Clock = null;
        }
        public void Reset() { Revision++; Active = false; Animated = null; Settle(0); }
    }
    private static readonly ConditionalWeakTable<FrameworkElement, HoverState> HoverStates = new();
    private static readonly List<WeakReference<HoverState>> Hovers = new();
    private static void StopRowHovers()
    { Hovers.RemoveAll(reference => { if (!reference.TryGetTarget(out var state)) return true; state.Reset(); return false; }); }
    public static void ResetHover(FrameworkElement icon)
    { if (HoverStates.TryGetValue(icon, out var state)) state.Reset(); }
    public static void RowHover(FrameworkElement icon, bool active, double? amount = null, double lift = 1, Point? origin = null)
    {
        var scaleAmount = amount ?? IconScale;
        if (!HoverStates.TryGetValue(icon, out var state))
        { if (!active) return; state = new(icon, scaleAmount, lift, origin ?? new Point(.5, .5)); HoverStates.Add(icon, state); Hovers.Add(new(state)); if (Hovers.Count > 512) Hovers.RemoveAll(r => !r.TryGetTarget(out _)); }
        var allowed = Allowed;
        if (state.Active == active && state.Animated == allowed && state.ScaleAmount == scaleAmount && state.Lift == lift && state.Transition.Duration == HoverDuration) return;
        state.ScaleAmount = scaleAmount; state.Lift = lift;
        state.Active = active; state.Animated = allowed; var revision = ++state.Revision;
        var target = active && allowed ? 1d : 0;
        if (!allowed) { state.Settle(0); return; }
        // Sample WPF's clock, not wall time: this is the exact currently painted
        // position/velocity, so retargeting does not jump ahead of the last frame.
        var next = state.Transition.Retarget(state.Clock?.CurrentTime?.TotalSeconds ?? 0, target) with { Duration = HoverDuration };
        if (Math.Abs(next.Position - target) < .00001 && Math.Abs(next.Velocity) < .0001) { state.Settle(target); return; }
        var animation = new HoverMatrixAnimation { Transition = next, ScaleAmount = state.ScaleAmount, Lift = state.Lift, Duration = TimeSpan.FromSeconds(HoverDuration), FillBehavior = FillBehavior.HoldEnd };
        var clock = (AnimationClock)animation.CreateClock(true);
        clock.Completed += (_, _) => { if (state.Revision == revision && ReferenceEquals(state.Clock, clock)) state.Settle(target); };
        var previous = state.Clock;
        state.Transition = next; state.Clock = clock;
        state.Transform.ApplyAnimationClock(MatrixTransform.MatrixProperty, clock, HandoffBehavior.SnapshotAndReplace);
        previous?.Controller?.Remove();
    }
}
