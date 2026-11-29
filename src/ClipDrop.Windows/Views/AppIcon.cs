using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace ClipDrop.Windows.Views;

// One replaceable icon contract in the dock, Library, menus and live Settings preview.
public sealed class AppIcon : Grid
{
    public static IReadOnlyList<(string Key, string Label, string Emoji)> Roles { get; } = new[] {
        ("Save", "Save clipboard", "📥"), ("Settings", "Settings", "⚙️"), ("Library", "Library", "🗂️"),
        ("Link", "Link / attach", "🔗"), ("Pin", "Pin", "📌"), ("Close", "Close", "❌"),
        ("Plus", "Add files", "➕"), ("Paste", "Paste", "📋"), ("Copy", "Copy", "📑"),
        ("Edit", "Rename", "✏️"), ("Trash", "Trash", "🗑️"), ("Text", "Text clip", "📝"),
        ("Image", "Image clip", "🖼️"), ("File", "File clip", "📄"), ("Folder", "Folder clip", "📁"),
        ("Clipboard", "App clipboard clip", "📋"), ("Video", "Video clip", "🎬"),
        ("Reveal", "Open in app", "↗️"), ("Restore", "Restore", "♻️"), ("Grip", "Move panel", "↔️"),
        ("Hide", "Hide dock", "👁️"), ("Keep", "Keep after use", "📌"), ("Select", "Select clips", "☑️"),
        ("Panels", "Saved panels", "🗃️"),
        ("Downloads", "Downloads stack", "📂"), ("ShowFolder", "Show in Explorer", "📁"),
        ("Play", "Play", "▶️"), ("Pause", "Pause", "⏸️")
    };
    private static readonly Dictionary<string, string> RoleEmojis = Roles.ToDictionary(role => role.Key, role => role.Emoji, StringComparer.Ordinal);
    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(
        nameof(Kind), typeof(string), typeof(AppIcon), new PropertyMetadata("File", KindChanged));
    public string Kind { get => (string)GetValue(KindProperty); set => SetValue(KindProperty, value); }

    private readonly TextBlock _emoji = new() { FontFamily = new FontFamily("Segoe UI Emoji"), FontSize = 32, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center };
    private readonly Image _image = new() { Stretch = Stretch.Uniform };
    private string? _role;

    public AppIcon()
    {
        Width = 20; Height = 20; IsHitTestVisible = false;
        RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.HighQuality);
        // Fit the whole measured line box, including emoji ascenders/descenders,
        // so missing/cleared image resources still render cleanly at small sizes.
        var style = new Style(typeof(TextBlock));
        style.Setters.Add(new Setter(VisibilityProperty, Visibility.Collapsed));
        var fallback = new DataTrigger { Binding = new Binding(nameof(Image.Source)) { Source = _image }, Value = null };
        fallback.Setters.Add(new Setter(VisibilityProperty, Visibility.Visible));
        style.Triggers.Add(fallback);
        style.Seal();
        _emoji.Style = style;
        Children.Add(new Viewbox { Child = _emoji, Margin = new Thickness(1), Stretch = Stretch.Uniform });
        Children.Add(_image);
        UpdateIcon();
    }

    private static void KindChanged(DependencyObject element, DependencyPropertyChangedEventArgs args) =>
        ((AppIcon)element).UpdateIcon();

    private void UpdateIcon()
    {
        var kind = Kind;
        var role = kind is not null && RoleEmojis.ContainsKey(kind) ? kind : "File";
        if (_role == role) return;
        _role = role;
        _emoji.Text = RoleEmojis[role];
        _image.SetResourceReference(Image.SourceProperty, "IconImage." + role);
    }
}
