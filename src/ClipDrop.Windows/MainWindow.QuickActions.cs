using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ClipDrop.Windows.Views;

namespace ClipDrop.Windows;

public partial class MainWindow
{
    // A held pointer/Space press must not follow a virtualized row when new
    // captures arrive or a filter replaces the item before button release.
    private void OnQuickContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is not ItemRow || sender is not StackPanel actions) return;
        if (actions.IsMouseCaptureWithin && Mouse.Captured is Button pressed) pressed.ReleaseMouseCapture();
        if (actions.IsKeyboardFocusWithin && Keyboard.IsKeyDown(Key.Space)) ItemList.Focus();
    }

    // These controls target one live clip, independently of the batch selection.
    // Recycled containers and outstanding search edits cannot target stale clips.
    private void OnQuickAction(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is not Button { DataContext: ItemRow row } button) return;
        FlushSearch();
        if (!button.IsVisible || !ReferenceEquals(button.DataContext, row) ||
            Container(button) is not { } host ||
            !ReferenceEquals(host, ItemList.ItemContainerGenerator.ContainerFromItem(row)) ||
            !_rowCache.TryGetValue(row.Item.Id, out var current) || !ReferenceEquals(current, row)) return;

        var single = new[] { row.Item };
        switch (button.Name)
        {
            case "QuickCopy":
                Session.Copy(single);
                break;
            case "QuickScope":
                if (_filter == "Trash") Session.RestoreTrash(single);
                else if (_filter == "History") Session.AddHistoryToPanel(single, PanelContext);
                else Session.ToggleKeep(single);
                break;
            case "QuickMore":
                Session.Paster?.CaptureTarget();
                var menu = _filter == "History" ? HistoryMenu(single)
                    : ClipMenu.Create(Session, single, this, false, _filter == "Trash", EditItem, PanelContext);
                // The buttons can collapse as focus moves into the popup.
                // Anchor to the row and close on recycling or removal.
                void Invalidate(object sender, DependencyPropertyChangedEventArgs args) => menu.IsOpen = false;
                void Removed(object sender, RoutedEventArgs args) => menu.IsOpen = false;
                button.DataContextChanged += Invalidate;
                button.Unloaded += Removed;
                menu.Closed += (_, _) => {
                    button.DataContextChanged -= Invalidate;
                    button.Unloaded -= Removed;
                };
                ClipMenu.Show(menu, host, true);
                break;
        }
    }

    internal bool HandleQuickActionKey(Key key, ModifierKeys modifiers)
    {
        if (_editing is not null || !ItemList.IsKeyboardFocusWithin ||
            Keyboard.FocusedElement is not DependencyObject source ||
            Container(source) is not ListBoxItem { DataContext: ItemRow } container) return false;
        if (key == Key.Right && modifiers == ModifierKeys.Alt)
        {
            var bar = FindActionBar(container);
            return bar?.Children.OfType<Button>().FirstOrDefault()?.Focus() == true;
        }
        if (modifiers != ModifierKeys.None || source is not Button button ||
            VisualTreeHelper.GetParent(button) is not StackPanel { Name: "QuickActions" } actions)
            return false;
        if (key == Key.Escape) return container.Focus();
        if (key is not (Key.Left or Key.Right)) return false;
        var index = actions.Children.IndexOf(button);
        var count = actions.Children.Count;
        return actions.Children[(index + (key == Key.Left ? -1 : 1) + count) % count].Focus();
    }

    private static StackPanel? FindActionBar(DependencyObject node)
    {
        if (node is StackPanel { Name: "QuickActions" } panel) return panel;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            if (FindActionBar(VisualTreeHelper.GetChild(node, i)) is { } result) return result;
        return null;
    }
}
