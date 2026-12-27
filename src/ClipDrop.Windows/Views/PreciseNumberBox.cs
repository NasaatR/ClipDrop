using System;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Wpf.Ui.Controls;

namespace ClipDrop.Windows.Views;

// WPF UI numeric primitive, with ClipDrop's recoverable invalid-draft policy.
public sealed class PreciseNumberBox : NumberBox
{
    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (!IsKeyboardFocusWithin && e.ClickCount == 1)
        {
            Focus(); SelectAll();
            Dispatcher.BeginInvoke(() => { if (IsKeyboardFocusWithin) SelectAll(); }, DispatcherPriority.Input);
            e.Handled = true; return;
        }
        base.OnPreviewMouseLeftButtonDown(e);
    }
    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        // Both normal and fine steps start from the visible draft. The base
        // control can instead step from its last value or discard invalid text.
        if (Keyboard.Modifiers is ModifierKeys.None or ModifierKeys.Shift && e.Key is Key.Up or Key.Down)
        {
            if ((double.TryParse(Text, NumberStyles.Float, CultureInfo.CurrentCulture, out var value) || double.TryParse(Text, NumberStyles.Float, CultureInfo.InvariantCulture, out value)) &&
                double.IsFinite(value) && value >= Minimum && value <= Maximum)
            {
                var step = Keyboard.Modifiers == ModifierKeys.Shift ? SmallChange / 10 : SmallChange;
                var next = Math.Clamp(value + (e.Key == Key.Up ? step : -step), Minimum, Maximum);
                Value = next;
                Text = next.ToString(MaxDecimalPlaces > 0 ? "0." + new string('#', MaxDecimalPlaces) : "0", CultureInfo.CurrentCulture);
                CaretIndex = Text.Length;
            }
            e.Handled = true; return;
        }
        base.OnPreviewKeyDown(e);
    }
    public bool RetainingDraft { get; private set; }
    protected override void OnLostFocus(RoutedEventArgs e)
    {
        var draft = Text; var previous = Value;
        RetainingDraft = !(double.TryParse(draft, NumberStyles.Float, CultureInfo.CurrentCulture, out var value) ||
            double.TryParse(draft, NumberStyles.Float, CultureInfo.InvariantCulture, out value)) ||
            !double.IsFinite(value) || value < Minimum || value > Maximum;
        try
        {
            if (!RetainingDraft) SetCurrentValue(ValueProperty, value);
            base.OnLostFocus(e);
            if (RetainingDraft) { SetCurrentValue(ValueProperty, previous); SetCurrentValue(TextProperty, draft); }
        }
        finally { RetainingDraft = false; }
    }
}
