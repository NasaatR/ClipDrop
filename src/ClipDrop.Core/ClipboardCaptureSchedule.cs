using System;

namespace ClipDrop.Core;

// Windows exposes only the current clipboard. Each observable sequence gets an
// immediate attempt, then short, bounded retries while that same value is live.
// Reentrant OLE notifications must not invalidate an already detached result.
public sealed class ClipboardCaptureSchedule
{
    private uint? _pending, _reading, _completed;
    private int _failures;
    public int Missed { get; private set; }
    public bool Pending => _pending.HasValue;
    public bool Observe(uint sequence)
    {
        if (sequence != 0 && (sequence == _pending || sequence == _reading || sequence == _completed))
            return false;
        if (_pending.HasValue && _pending != sequence) Missed++;
        _pending = sequence;
        _failures = 0;
        return true;
    }

    public uint? Begin()
    {
        if (_reading.HasValue || !_pending.HasValue) return null;
        _reading = _pending;
        _pending = null;
        return _reading;
    }

    // null = idle, zero = next item ready, positive = retry interval.
    public int? Finish(bool savedOrExcluded)
    {
        var sequence = _reading ?? throw new InvalidOperationException("No clipboard read in progress.");
        _reading = null;
        if (savedOrExcluded) _completed = sequence;
        else if (_pending.HasValue || _failures >= 5) Missed++;
        else
        {
            _pending = sequence;
            return 20 << _failures++;
        }
        return _pending.HasValue ? 0 : null;
    }
}
