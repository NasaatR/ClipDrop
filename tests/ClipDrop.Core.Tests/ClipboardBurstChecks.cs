using System;
using ClipDrop.Core;

internal static class ClipboardBurstChecks
{
    internal static void Run(Action<bool, string> check)
    {
        var q = new ClipboardCaptureSchedule();
        bool correct = true;
        for (uint n = 1; n <= 256; n++)
        {
            correct &= q.Observe(n) && !q.Observe(n) && q.Begin() == n && q.Begin() == null;
            correct &= q.Finish(true) == null && !q.Observe(n);
        }
        check(correct && q.Missed == 0 && !q.Pending, "256 sequential clipboard updates get independent reads with no trailing debounce");
        q.Observe(257); q.Begin();
        check(q.Finish(false) == 20 && q.Begin() == 257 && q.Finish(false) == 40, "Busy retries stay attached to the original sequence");
        q.Observe(258);
        check(q.Missed == 1 && q.Begin() == 258, "Replacement while busy is reported and new data takes priority");
        q.Observe(259);
        check(q.Begin() == null && q.Finish(true) == 0 && q.Begin() == 259 && !q.Pending, "Reentrant updates during a read run after the current read");
        q.Observe(260);
        check(q.Finish(false) == 0 && q.Missed == 2, "Interrupted read counted once and queued successor survives");
        foreach (var delay in new[] {20,40,80,160,320})
            if (q.Begin() != 260 || q.Finish(false) != delay) throw new Exception("Incorrect busy delay");
        check(q.Begin() == 260 && q.Finish(false) == null && q.Missed == 3 && !q.Pending, "Exhaustion surfaces a failed capture instead of infinite polling");
        check(q.Observe(uint.MaxValue) && q.Begin() == uint.MaxValue && q.Finish(true) == null &&
            q.Observe(1) && q.Begin() == 1 && q.Finish(true) == null, "Sequence comparison tolerates Windows counter wraparound");
    }
}
