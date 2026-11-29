using System;

namespace ClipDrop.Core;

// Canonical values remain linear numbers. Only pointer/rail geometry changes.
public static class SliderScale
{
    public static double Position(double value, double minimum, double maximum, double exponent = 1)
    {
        if (!double.IsFinite(value) || !double.IsFinite(minimum) || !double.IsFinite(maximum) || maximum <= minimum) return 0;
        return Math.Pow(Math.Clamp((value - minimum) / (maximum - minimum), 0, 1), 1 / Power(exponent));
    }
    public static double Value(double position, double minimum, double maximum, double exponent = 1)
    {
        if (!double.IsFinite(minimum) || !double.IsFinite(maximum)) return 0;
        if (!double.IsFinite(position)) return minimum;
        return minimum + Math.Pow(Math.Clamp(position, 0, 1), Power(exponent)) * Math.Max(0, maximum - minimum);
    }
    private static double Power(double value) => double.IsFinite(value) ? Math.Clamp(value, 1, 4) : 1;
}
