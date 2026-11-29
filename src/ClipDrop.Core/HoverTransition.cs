using System;

namespace ClipDrop.Core;

public readonly record struct MotionSample(double Position, double Velocity);

// Analytic critically damped response. Retarget from the sampled position AND
// velocity, not from rest: rapid pointer reversals retain continuous motion.
public readonly record struct HoverTransition(double Position, double Velocity, double Target)
{
    public const double DurationSeconds = .24;
    public double Duration { get; init; } = DurationSeconds;
    private const double Frequency = 44;
    public MotionSample Sample(double seconds)
    {
        var duration = double.IsFinite(Duration) ? Math.Clamp(Duration, InteractionSettings.MinimumHoverResponse / 1000, InteractionSettings.MaximumHoverResponse / 1000) : DurationSeconds;
        var target = double.IsFinite(Target) ? Target : 0;
        var position = double.IsFinite(Position) ? Position : target;
        var velocity = double.IsFinite(Velocity) ? Velocity : 0;
        if (!double.IsFinite(seconds) || seconds >= duration) return new(target, 0);
        if (seconds <= 0) return new(position, velocity);
        var offset = position - target;
        var frequency = Frequency * DurationSeconds / duration;
        var momentum = velocity + frequency * offset;
        var decay = Math.Exp(-frequency * seconds);
        return new(target + (offset + momentum * seconds) * decay,
            (velocity - frequency * momentum * seconds) * decay);
    }
    public HoverTransition Retarget(double seconds, double target)
    { var sample = Sample(seconds); return new(sample.Position, sample.Velocity, target) { Duration = Duration }; }
}
