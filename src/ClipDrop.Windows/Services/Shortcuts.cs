using System.Windows.Input;

namespace ClipDrop.Windows.Services;

// WPF Key values are Windows virtual keys for the same physical RU/EN
// letter positions. Never compare the localized text produced by a key.
internal static class Shortcuts
{
    internal static Key Read(KeyEventArgs e) => e.Key switch
    {
        Key.System => e.SystemKey,
        // The text service owns these keystrokes, including Enter and Escape.
        Key.ImeProcessed or Key.DeadCharProcessed => Key.None,
        _ => e.Key
    };

    internal static bool Control(ModifierKeys modifiers, bool shift = false) =>
        modifiers == (shift ? ModifierKeys.Control | ModifierKeys.Shift : ModifierKeys.Control);
}
