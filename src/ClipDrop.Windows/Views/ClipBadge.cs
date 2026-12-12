using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using ClipDrop.Core;

namespace ClipDrop.Windows.Views;

// Semantic badges are a separate layer from the user's neutral surface palette.
// One frozen brush per meaning. Never project these colors onto image pixels.
public sealed class ClipBadge : Border
{
    private static SolidColorBrush Solid(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private static readonly SolidColorBrush
        Png = Solid(0x00, 0x68, 0x83),
        Jpg = Solid(0xA6, 0x40, 0x27),
        WebP = Solid(0x14, 0x70, 0x49),
        Figma = Solid(0x77, 0x42, 0xB4),
        Photoshop = Solid(0x1D, 0x50, 0xAB),
        Folder = Solid(0x86, 0x58, 0x02),
        Missing = Solid(0xAF, 0x27, 0x4C);

    public static string For(ShelfItem item)
    {
        if (item.Kind == ItemKind.Folder) return "Folder";
        if (item.Kind is not (ItemKind.File or ItemKind.Image)) return "";
        return Path.GetExtension(item.FilePath)?.ToLowerInvariant() switch
        {
            ".png" => "PNG",
            ".jpg" or ".jpeg" or ".jfif" => "JPG",
            ".webp" => "WebP",
            ".fig" or ".jam" => "Figma",
            ".psd" or ".psb" => "Photoshop",
            _ => ""
        };
    }

    public static readonly DependencyProperty LabelProperty = DependencyProperty.Register(
        nameof(Label), typeof(string), typeof(ClipBadge), new PropertyMetadata("", Changed));
    public static readonly DependencyProperty CompactProperty = DependencyProperty.Register(
        nameof(Compact), typeof(bool), typeof(ClipBadge), new PropertyMetadata(false, Changed));
    public string Label { get => (string)GetValue(LabelProperty); set => SetValue(LabelProperty, value); }
    public bool Compact { get => (bool)GetValue(CompactProperty); set => SetValue(CompactProperty, value); }

    private readonly TextBlock _caption = new() {
        FontWeight = FontWeights.SemiBold, Foreground = Brushes.White,
        VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center
    };

    public ClipBadge()
    {
        CornerRadius = new CornerRadius(5);
        VerticalAlignment = VerticalAlignment.Center;
        HorizontalAlignment = HorizontalAlignment.Center;
        IsHitTestVisible = false;
        Child = _caption;
        Refresh();
    }

    private static void Changed(DependencyObject sender, DependencyPropertyChangedEventArgs _) => ((ClipBadge)sender).Refresh();

    private void Refresh()
    {
        var label = Label ?? "";
        Background = label switch {
            "PNG" => Png, "JPG" => Jpg, "WebP" => WebP,
            "Figma" => Figma, "Photoshop" => Photoshop, "Folder" => Folder,
            "Missing" => Missing, _ => null
        };
        Visibility = Background is null ? Visibility.Collapsed : Visibility.Visible;
        AutomationProperties.SetName(this, label);
        Padding = new Thickness(Compact ? 3 : 5, 1, Compact ? 3 : 5, 1);
        _caption.FontSize = Compact ? 9 : 10;
        _caption.Text = Compact && label == "Photoshop" ? "Ps" : label;
    }
}
