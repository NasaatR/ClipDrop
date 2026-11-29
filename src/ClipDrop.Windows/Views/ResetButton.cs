using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace ClipDrop.Windows.Views;

public static class ResetButton
{
    // Lucide rotate-ccw, pinned0.468.0. Geometry and full notice are bundled.
    private static readonly Geometry Shape = MakeShape();
    private static Geometry MakeShape()
    { var value = Geometry.Parse("M3 12a9 9 0 1 0 9-9 9.75 9.75 0 0 0-6.74 2.74L3 8 M3 3v5h5"); value.Freeze(); return value; }
    public static Button Create(string name, string? help = null)
    {
        var button = new Button(); Apply(button, name, help); return button;
    }
    public static void Apply(Button button, string name, string? help = null)
    {
        var icon = new Path { Data = Shape, StrokeThickness = 2, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round, Stretch = Stretch.Uniform, Width = 16, Height = 16, IsHitTestVisible = false };
        icon.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "Ink");
        button.Content = icon; button.Width = button.Height = button.MinWidth = button.MinHeight = 32;
        button.Padding = new Thickness(7); button.Margin = new Thickness(6, 0, 0, 0);
        button.ToolTip = help ?? ("Reset " + name + " to its default");
        System.Windows.Automation.AutomationProperties.SetName(button, "Reset " + name);
    }
}
