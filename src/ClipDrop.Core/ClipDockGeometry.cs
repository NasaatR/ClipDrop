using System;

namespace ClipDrop.Core;

public static class ClipDockGeometry
{
    public static bool OpensLeft(string direction, double anchor, double workWidth) => direction switch {
        "Left" => true, "Right" => false, _ => anchor > workWidth / 2
    };
    public static double Left(double workLeft, double workWidth, double width, double anchor, double localSaveCenter, double scale)
    {
        if (!double.IsFinite(scale) || scale <= 0) scale = 1;
        return Math.Clamp(workLeft + (anchor - localSaveCenter) * scale, workLeft, workLeft + Math.Max(0, workWidth - width));
    }
}
