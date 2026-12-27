using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using ClipDrop.Core;
using ClipDrop.Windows.Services;
namespace ClipDrop.Windows.Views;

public static class ClipMenu
{
    public static ContextMenu Create(ShelfSession session, IReadOnlyList<ShelfItem> items, Window owner, bool dock, bool trash = false, Action<ShelfItem>? edit = null, string? panelId = null, Action? splitStack = null)
    {
        var selected = items.ToArray();
        var targetPanel = panelId ?? session.State.ActivePanelId;
        var menu = new ContextMenu { MaxWidth = 280, MaxHeight = Math.Max(120, Math.Min(480, WindowPlacement.WorkArea(owner).Height - 24)), FontSize = 11.5 }; Appearance.Apply(session.State.Settings, menu, dock);
        PopupDismiss.Attach(menu, owner);
        System.Windows.Automation.AutomationProperties.SetName(menu, "Clip actions");
        MenuItem? delete = null;
        MenuItem Add(string header, string id, string icon, Action run, string shortcut = "")
        {
            var glyph = new AppIcon { Kind = icon, Width = 15, Height = 15 };
            var item = new MenuItem { Header = header, Tag = id, Icon = glyph, InputGestureText = dock ? "" : shortcut, Padding = new Thickness(6, 3, 6, 3), FontSize = 11.5 };
            item.Click += (_, _) => { menu.IsOpen = false; owner.Dispatcher.BeginInvoke(run, DispatcherPriority.Background); };
            if (delete is not null) menu.Items.Insert(menu.Items.IndexOf(delete), item); else menu.Items.Add(item);
            return item;
        }
        var single = selected.Length == 1;
        if (trash) Add("Restore", "Restore", "Restore", () => session.RestoreTrash(selected));
        else
        {
            var kept = selected.Length > 0 && selected.All(i => i.KeepAfterUse);
            Add(kept ? "Use once" : "Keep after use", "Keep", "Keep", () => session.ToggleKeep(selected), "Ctrl+K");
        }
        Add("Copy", "Copy", "Copy", () => session.Copy(selected), "Ctrl+C");
        if (!trash && selected.Any(ShelfSession.CanSendToFigma))
            Add("Send to Figma", "SendToFigma", "Reveal", () => session.SendToFigma(selected), "Ctrl+Shift+F").ToolTip =
                "Send selected images to the active collection in Send to Figma";
        var more = new MenuItem { Header = "More…", Tag = "More", Icon = new AppIcon { Kind = "Library", Width = 15, Height = 15 }, StaysOpenOnClick = true, Padding = new Thickness(6, 3, 6, 3), FontSize = 11.5 };
        menu.Items.Add(more);
        if (!trash)
        {
            delete = Add(selected.Length > 1 ? $"Delete {selected.Length} clips" : "Delete", "Trash", "Trash", () => session.Remove(selected.ToList()), "Del");
            delete.ToolTip = "Move to Trash · restore in Library" + (session.State.Settings.MiddleClickDeletes ? " · middle-click for quick removal" : "");
        }
        more.Click += (sender, e) => {
            e.Handled = true; menu.Items.Remove(more);
            if (delete is not null) menu.Items.Insert(menu.Items.IndexOf(delete), new Separator()); else menu.Items.Add(new Separator());
            if (!trash && selected.Length > 0) Add("Paste", "Paste", "Paste", () => session.Paste(selected));
            if (selected.Length > 0)
            {
                var files = selected.All(i => i.FilePath is not null);
                Add(files ? (single ? "Copy path" : "Copy paths") : "Copy as text", "CopyText", "Text", () => session.Copy(selected, true), "Ctrl+Shift+C");
                if (files) Add(single ? "Copy file name" : "Copy file names", "CopyName", "Copy", () =>
                {
                    var nameItem = ShelfItem.FromText(string.Join(Environment.NewLine, selected.Select(i => Path.GetFileName(i.FilePath!))));
                    nameItem.PrivacyRestricted = selected.Any(session.HasPrivacyRestriction);
                    session.Copy(new[] { nameItem }, true);
                });
            }
            if (single)
            {
                Add("Preview", "Preview", "Image", () => new PreviewWindow(selected[0], owner).Show(), "Space");
                var item = selected[0];
                var localAvailable = LocalPathGuard.TryCheckSafeLocalEntry(item.FilePath, allowDirectory: true, out _, out var attrs);
                var openAvailable = item.Kind == ItemKind.Link
                    ? FileNavigation.TryPrepareOpen(item, out _, out _)
                    : localAvailable && (item.Kind == ItemKind.Folder
                        ? (attrs & FileAttributes.Directory) != 0
                        : item.Kind is not (ItemKind.Text or ItemKind.Clipboard) && (attrs & FileAttributes.Directory) == 0);
                if (openAvailable) Add("Open in app", "Open", "Reveal", () => Open(item, session, owner));
                if (item.FilePath is not null && localAvailable) Add("Show in Explorer", "Reveal", "Folder", () => Reveal(item, session));
            }
            if (!trash && selected.Length > 0)
            {
                if (splitStack is not null) Add("Split stack", "SplitStack", "Panels", splitStack);
                var members = session.Pins(targetPanel).Select(i => i.Id).ToHashSet();
                var pinned = selected.All(i => members.Contains(i.Id));
                Add(pinned ? "Remove from this panel" : "Add to this panel", "Pin", "Pin", () => session.TogglePin(selected, targetPanel), "Ctrl+P").ToolTip = session.PanelName(targetPanel);
                Add("Save as panel…", "SavePanel", "Panels", () => session.ShowPanels(selected), "Ctrl+Shift+N");
                if (single && edit is not null) Add("Rename / group", "Edit", "Edit", () => edit(selected[0]), "F2");
            }
            menu.Dispatcher.BeginInvoke(() =>
            {
                if (!menu.IsOpen) return;
                var itemsList = menu.Items.OfType<MenuItem>().ToArray();
                (itemsList.FirstOrDefault(i => Equals(i.Tag, "Paste")) ??
                 itemsList.FirstOrDefault(i => Equals(i.Tag, "CopyText")) ??
                 itemsList.FirstOrDefault(i => Equals(i.Tag, "Preview")))?.Focus();
            }, DispatcherPriority.Input);
        };
        return menu;
    }
    public static void Show(ContextMenu menu, FrameworkElement target, bool keyboard = false)
    {
        PopupDismiss.CloseAll();
        menu.PlacementTarget = target;
        menu.PlacementRectangle = Rect.Empty;
        menu.Placement = Window.GetWindow(target) is DockWindow ? PlacementMode.Top : keyboard ? PlacementMode.Bottom : PlacementMode.MousePoint;
        if (menu.Placement == PlacementMode.Top && !keyboard && WindowPlacement.TryCursorPoint(out var cursor))
            menu.PlacementRectangle = new Rect(target.PointFromScreen(cursor), new Size(0, 0));
        menu.IsOpen = true;
    }
    private static void Open(ShelfItem item, ShelfSession session, Window owner)
    {
        try { FileNavigation.OpenSafe(item, owner); }
        catch (Exception ex) { session.Error("Open", ex); }
    }
    private static void Reveal(ShelfItem item, ShelfSession session)
    {
        try
        {
            if (item.FilePath is not string path) return;
            var info = FileNavigation.ContainingFolder(path, session.State.Settings.DownloadsRevealMode == "WindowsExplorer");
            using var _ = Process.Start(info);
        }
        catch (Exception ex) { session.Error("Show in Explorer", ex); }
    }
}
