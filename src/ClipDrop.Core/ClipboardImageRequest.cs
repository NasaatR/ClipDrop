using System;

namespace ClipDrop.Core;

// Delayed rendering can advance the sequence during GetClipboardData.
public readonly record struct ClipboardImageStamp(uint Sequence, IntPtr Owner, long Updates)
{
    public bool MayRead(ClipboardImageStamp before, bool fromTarget) =>
        fromTarget && (Sequence != before.Sequence || Owner != before.Owner || Updates != before.Updates);

    public bool Accepts(ClipboardImageStamp before, ClipboardImageStamp readStarted, bool fromTarget) =>
        fromTarget && Owner == readStarted.Owner && Sequence != 0 && Sequence != before.Sequence;
}
