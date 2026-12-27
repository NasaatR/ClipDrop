using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using ClipDrop.Core;
using ClipDrop.Windows.Services;

namespace ClipDrop.Windows.Views;

public sealed class PreviewWindow : Window
{
    public PreviewWindow(ShelfItem item, Window? owner = null)
    {
        Title = item.Title; Width = 640; Height = 480; MinWidth = 300; MinHeight = 220;
        var validOwner = owner is not null && owner.IsVisible && PresentationSource.FromVisual(owner) is not null;
        if (validOwner) Owner = owner;
        WindowStartupLocation = validOwner && owner is not DockWindow ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen;
        Loaded += (_, _) => WindowPlacement.Clamp(this);
        SetResourceReference(BackgroundProperty, "Surface");
        SetResourceReference(ForegroundProperty, "Ink");
        DwmWindowChrome.Attach(this);
        if (item.Kind is ItemKind.File or ItemKind.Image && MediaFiles.IsVideo(item.FilePath) && item.FilePath is string video)
        {
            MinWidth = 520;
            var preview = new VideoPreview(video); Content = preview;
            Closed += (_, _) => preview.Dispose();
        }
        else if (item.Kind is ItemKind.Image or ItemKind.File && (item.Kind == ItemKind.Image || MediaFiles.IsImage(item.FilePath)) && item.FilePath is string imagePath)
        {
            var loading = new TextBlock { Text = "Loading preview…", HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(20) };
            loading.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            Content = loading;
            var closed = false;
            Closed += (_, _) => closed = true;
            Loaded += async (_, _) =>
            {
                try
                {
                    var bitmap = await Task.Run(() =>
                    {
                        var status = LocalPathGuard.CheckSafeLocalEntry(imagePath, allowDirectory: false, out var safeImagePath, out _);
                        if (status == LocalPathStatus.Unsafe)
                            throw new InvalidOperationException("Network or redirected file paths cannot be previewed.");
                        if (status == LocalPathStatus.Missing)
                            throw new FileNotFoundException("Image preview unavailable.", imagePath);
                        if (new FileInfo(safeImagePath).Length > ImageFiles.MaximumBytes)
                            throw new InvalidDataException("Image is too large for a preview; drag its original file instead.");
                        return ImageFiles.Load(ClipDrop.Core.SettingsBundle.ReadBounded(safeImagePath, ImageFiles.MaximumBytes));
                    });
                    if (!closed) Content = new Image { Source = bitmap, Margin = new Thickness(16), Stretch = System.Windows.Media.Stretch.Uniform };
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    if (!closed) Content = new TextBlock { Text = "Preview unavailable. The original file can still be transferred if it exists.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(20) };
                }
            };
        }
        else Content = new TextBox { Text = item.Kind == ItemKind.Clipboard ? "Original clipboard formats\n\n" + string.Join("\n", item.Clipboard?.Formats.Select(f => f.Name.Length > 0 ? f.Name : "Windows format " + f.StandardId) ?? Array.Empty<string>()) : item.FilePath ?? item.Content, IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(12) };
        KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) Close(); };
    }
}
