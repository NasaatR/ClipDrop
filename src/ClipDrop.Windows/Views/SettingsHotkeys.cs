using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using ClipDrop.Windows.Services;

namespace ClipDrop.Windows.Views;

public sealed partial class SettingsWindow
{
    private void BuildShortcutGuide(DesktopIntegration? desktop)
    {
        void Shortcut(string keys, string action, string alternate = "", bool? registered = null)
        {
            var line = new Grid { Margin = new Thickness(0, 2, 0, 2), MinHeight = 29 };
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(156) });
            line.ColumnDefinitions.Add(new ColumnDefinition());
            var keycap = new Border
            {
                Child = new TextBlock { Text = keys, FontSize = 12, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap },
                Padding = new Thickness(8, 4, 8, 4), CornerRadius = new CornerRadius(5),
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center
            };
            keycap.SetResourceReference(Border.BackgroundProperty, "Control");
            line.Children.Add(keycap);
            var description = new TextBlock
            {
                Text = action + (registered switch { true => " · Registered", false => " · Unavailable", _ => "" }),
                TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(description, 1);
            line.Children.Add(description);
            AutomationProperties.SetAcceleratorKey(description, keys);
            _section.Children.Add(line);
            RegisterSearch(action, description, keys + " " + alternate);
        }

        Group("Global hotkeys");
        var note = new TextBlock
        {
            Text = "Use the same key positions in English and Russian. For example, Ctrl+F is Ctrl+А on a Russian keyboard.",
            FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8)
        };
        note.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        _section.Children.Add(note);
        Shortcut("Ctrl+Alt+Space", "Show or hide dock", "панель пробел", desktop?.HotkeyAvailable);
        Shortcut("Ctrl+Alt+L", "Open Library", "Ctrl+Alt+Д библиотека", desktop?.LibraryHotkeyAvailable);

        Group("Library shortcuts");
        Shortcut("Ctrl+,", "Open Settings", "Ctrl+Б настройки");
        Shortcut("Ctrl+F", "Search clips", "Ctrl+А поиск");
        Shortcut("Alt+1 – Alt+4", "Switch between All, Pinned, History and Trash");
        Shortcut("Ctrl+1 – Ctrl+9", "Quick paste by position in results");
        Shortcut("Enter", "Paste selection or restore from Trash");
        Shortcut("Alt+Right", "Focus row actions · use Left / Right to move and Esc to return");
        Shortcut("Ctrl+Shift+P", "Preview selected clip", "Ctrl+Shift+З предпросмотр");
        Shortcut("Ctrl+C / Ctrl+Shift+C", "Copy selection / plain text or paths", "Ctrl+С копировать");
        Shortcut("Ctrl+V / Ctrl+O", "Save clipboard / add files", "Ctrl+М Ctrl+Щ вставить");
        Shortcut("Ctrl+K / Ctrl+P", "Toggle Keep after use / pin", "Ctrl+Л Ctrl+З закрепить");
        Shortcut("Ctrl+Shift+N", "Save selection as a panel", "Ctrl+Shift+Т");
        Shortcut("Ctrl+Shift+F", "Send selected images to Figma", "Ctrl+Shift+А фигма");
        Shortcut("Delete / Ctrl+Z", "Move to Trash / undo removal", "Ctrl+Я удалить отменить");

        Group("Settings shortcuts");
        Shortcut("Ctrl+F / Ctrl+S", "Find settings / save preferences", "Ctrl+А Ctrl+Ы поиск сохранить");
        Shortcut("Ctrl+PgUp / PgDn", "Switch settings sections outside text fields");
        Shortcut("Ctrl+Shift+C", "Copy portable settings outside text fields", "Ctrl+Shift+С копировать");
        Shortcut("Ctrl+Shift+V", "Review settings from clipboard outside text fields", "Ctrl+Shift+М вставить");
    }
}
