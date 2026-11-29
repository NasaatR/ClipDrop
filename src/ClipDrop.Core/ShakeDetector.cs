using System;

namespace ClipDrop.Core;

// A shake is four alternating strokes along the same line in one short burst.
// Positions and the threshold must use the same units; timestamps are monotonic ms.
public sealed class ShakeDetector
{
    private const int MaximumLegMs = 280;
    private const int MaximumBurstMs = 880;
    private const int PauseMs = 175;
    private bool _started, _awaitingRest;
    private int _legs, _direction;
    private double _originX, _originY, _lastX, _lastY, _axisX, _axisY, _extreme;
    private long _start, _legStart, _last, _lastMotion, _cooldown;

    public static double StrokeDistance(double sensitivity)
    {
        var fraction = Math.Clamp(double.IsFinite(sensitivity) ? sensitivity : 50, 0, 100) / 100;
        return 152 - 112 * fraction;
    }

    public void ResetMovement() => _started = false;

    private void Begin(double x, double y, long time)
    {
        _originX = _lastX = x;
        _originY = _lastY = y;
        _start = _legStart = _last = _lastMotion = time;
        _legs = 0;
        _started = true;
    }

    public bool Push(double x, double y, long time, double distance, bool eligible = true)
    {
        if (!eligible || !double.IsFinite(x) || !double.IsFinite(y) || !double.IsFinite(distance) || distance <= 0)
        { ResetMovement(); return false; }
        if (!_started || time < _last || time - _last > MaximumLegMs)
        {
            // A sampling gap starts a new gesture. Keep the cooldown on re-entry.
            _awaitingRest = false;
            Begin(x, y, time);
            return false;
        }
        _last = time;
        var quiet = time - _lastMotion;
        if (Math.Abs(x - _lastX) + Math.Abs(y - _lastY) >= 1)
        {
            _lastX = x; _lastY = y; _lastMotion = time;
        }
        if (_awaitingRest && quiet >= 320) _awaitingRest = false;
        if (_awaitingRest || time < _cooldown) return false;
        if (_legs == 0 && Math.Abs(x - _originX) + Math.Abs(y - _originY) < 1)
        { _start = _legStart = time; return false; }
        if (quiet >= PauseMs || time - _legStart > MaximumLegMs || time - _start > MaximumBurstMs)
        { Begin(x, y, time); return false; }

        var dx = x - _originX;
        var dy = y - _originY;
        if (_legs == 0)
        {
            var length = Math.Sqrt(dx * dx + dy * dy);
            if (length < distance || time - _start < 30) return false;
            _axisX = dx / length; _axisY = dy / length;
            _direction = 1; _extreme = length; _legs = 1; _legStart = time;
            return false;
        }

        var along = dx * _axisX + dy * _axisY;
        var across = Math.Abs(dy * _axisX - dx * _axisY);
        if (across > Math.Max(distance * .65, Math.Abs(_extreme) * .40))
        { Begin(x, y, time); return false; }
        if ((along - _extreme) * _direction > 0) { _extreme = along; return false; }
        if ((_extreme - along) * _direction < distance) return false;
        if (time - _legStart < 30) { Begin(x, y, time); return false; }
        _direction = -_direction; _extreme = along; _legStart = time;
        if (++_legs < 4) return false;
        _awaitingRest = true;
        _cooldown = time + 2000;
        return true;
    }
}
