using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClipDrop.Core;
using ClipDrop.Windows.Services;

internal static class Capture46Probe
{
    internal static void Run(string root, Action<bool, string> check)
    {
        check(KeyInterop.KeyFromVirtualKey(0x43) == Key.C && KeyInterop.KeyFromVirtualKey(0x56) == Key.V &&
            KeyInterop.KeyFromVirtualKey(0x50) == Key.P && KeyInterop.KeyFromVirtualKey(0xBC) == Key.OemComma &&
            !Shortcuts.Control(ModifierKeys.Control | ModifierKeys.Alt),
            "Copy, paste, preview and settings use virtual key positions, with no AltGr interception");
        var store = new StateStore(Path.Combine(root, "image-burst"));
        var state = store.Load();
        using var session = new ShelfSession(store, state);
        var colors = new[] { Colors.Coral, Colors.MediumSeaGreen, Colors.RoyalBlue, Colors.OrangeRed, Colors.Magenta, Colors.Gold };
        foreach (var color in colors)
        {
            var pixels = new byte[] { color.B, color.G, color.R, 255 };
            var bitmap = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, pixels, 4);
            var data = new DataObject();
            data.SetImage(bitmap);
            if (!session.Capture(data)) throw new InvalidOperationException("Burst image rejected");
        }
        check(state.Items.Count == colors.Length && state.Items.All(i => i.Kind == ItemKind.Image && File.Exists(i.FilePath)) &&
            state.Items.Select(i => i.FilePath).Distinct().Count() == colors.Length, "In-memory STA burst preserves six independent full-color image assets");
        var loaded = new StateStore(store.Root).Load();
        check(loaded.Items.Count == colors.Length && loaded.Items.All(i => i.IsPinned),
            "A fast multi-image burst persists every pin across restart");
        IconAssets.Initialize(root);
    }
}
