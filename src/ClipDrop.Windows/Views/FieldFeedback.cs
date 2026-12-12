using System.Windows.Automation;
using System.Windows.Controls;

namespace ClipDrop.Windows.Views;

internal static class FieldFeedback
{
    internal static void Invalid(Control input)
    {
        input.SetResourceReference(Control.BorderBrushProperty, "Ink");
        input.SetCurrentValue(Control.BorderThicknessProperty, new System.Windows.Thickness(2));
        AutomationProperties.SetItemStatus(input, "Invalid value");
    }

    internal static void Valid(Control input, string resource)
    {
        input.SetResourceReference(Control.BorderBrushProperty, resource);
        input.SetCurrentValue(Control.BorderThicknessProperty, new System.Windows.Thickness(1));
        AutomationProperties.SetItemStatus(input, "");
    }

    internal static bool IsInvalid(Control input) =>
        AutomationProperties.GetItemStatus(input) == "Invalid value";
}
