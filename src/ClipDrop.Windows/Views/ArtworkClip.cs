using System;
using System.Windows;
using System.Windows.Media;

namespace ClipDrop.Windows.Views;

// Clip only the displayed artwork. Custom PNG bytes and thumbnail sources stay intact.
public static class ArtworkClip
{
    public static readonly DependencyProperty RadiusProperty = DependencyProperty.RegisterAttached(
        "Radius", typeof(double), typeof(ArtworkClip), new PropertyMetadata(0d, RadiusChanged));
    public static void SetRadius(FrameworkElement target, double value) => target.SetValue(RadiusProperty, value);
    public static double GetRadius(FrameworkElement target) => (double)target.GetValue(RadiusProperty);
    private static void RadiusChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        var target = (FrameworkElement)sender;
        if ((double)args.OldValue > 0) target.SizeChanged -= Resized;
        if ((double)args.NewValue > 0) target.SizeChanged += Resized;
        Update(target);
    }
    private static void Resized(object sender, SizeChangedEventArgs args) => Update((FrameworkElement)sender);
    private static void Update(FrameworkElement target)
    {
        var radius = Math.Min(GetRadius(target), Math.Min(target.ActualWidth, target.ActualHeight) / 2);
        if (radius <= 0) { target.ClearValue(UIElement.ClipProperty); return; }
        var clip = new RectangleGeometry(new Rect(target.RenderSize), radius, radius);
        clip.Freeze();
        target.Clip = clip;
    }
}
