using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using ClipDrop.Windows.Services;

namespace ClipDrop.Windows.Views;

// Theme-matched R=G=B modal dialogs replacing unstyled OS white MessageBox chrome.
public static class ThemedDialog
{
    public static bool Confirm(Window? owner, string title, string message, string confirmLabel = "Apply", string cancelLabel = "Cancel", bool defaultCancel = false)
    {
        var unused = false;
        return Confirm(owner, title, message, confirmLabel, cancelLabel, null, ref unused, defaultCancel);
    }

    public static bool Confirm(Window? owner, string title, string message, string confirmLabel, string cancelLabel, string? optionLabel, ref bool optionChecked, bool defaultCancel = false)
    {
        var accepted = false;
        var dialog = CreateWindow(owner, title, 460, 0);
        var layout = new StackPanel { Margin = new Thickness(18, 14, 18, 16) };
        layout.Children.Add(new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 8) });
        var body = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, FontSize = 12.5, LineHeight = 18 };
        body.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
        var review = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 300 };
        layout.Children.Add(review);
        void FitReview()
        {
            review.MaxHeight = Math.Clamp(WindowPlacement.WorkArea(dialog).Height - 225, 72, 420);
            WindowPlacement.FitToMonitor(dialog);
        }
        dialog.Loaded += (_, _) => FitReview();
        dialog.DpiChanged += (_, _) => dialog.Dispatcher.BeginInvoke(new Action(() => { if (dialog.IsLoaded) FitReview(); }));

        CheckBox? option = null;
        if (!string.IsNullOrWhiteSpace(optionLabel))
        {
            option = new CheckBox
            {
                Content = optionLabel,
                IsChecked = optionChecked,
                Margin = new Thickness(0, 12, 0, 0),
                Style = (Style)Application.Current.FindResource("SquareCheckBoxStyle")
            };
            layout.Children.Add(option);
        }

        var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        var cancel = new Button { Content = cancelLabel, MinWidth = 84, Margin = new Thickness(0, 0, 8, 0), IsCancel = true, IsDefault = defaultCancel };
        var confirm = new Button { Content = confirmLabel, MinWidth = 96, Tag = "primary", IsDefault = !defaultCancel };
        confirm.SetResourceReference(Control.BackgroundProperty, "Accent");
        confirm.Click += (_, _) => { accepted = true; dialog.DialogResult = true; dialog.Close(); };
        cancel.Click += (_, _) => { dialog.DialogResult = false; dialog.Close(); };
        buttons.Children.Add(cancel);
        buttons.Children.Add(confirm);
        layout.Children.Add(buttons);

        dialog.SizeToContent = SizeToContent.Height;
        dialog.Content = layout;
        dialog.Loaded += (_, _) => (defaultCancel ? cancel : confirm).Focus();
        dialog.ShowDialog();
        if (accepted && option is not null) optionChecked = option.IsChecked == true;
        return accepted;
    }

    public static void ShowText(Window? owner, string title, string hint, string text)
    {
        var dialog = CreateWindow(owner, title, 560, 380);
        var layout = new DockPanel { Margin = new Thickness(16, 14, 16, 16) };
        var header = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
        header.Children.Add(new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeights.SemiBold });
        var subtitle = new TextBlock { Text = hint, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
        subtitle.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        header.Children.Add(subtitle);
        DockPanel.SetDock(header, Dock.Top);
        layout.Children.Add(header);

        var footer = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        var close = new Button { Content = "Close", MinWidth = 84, IsCancel = true, IsDefault = true };
        close.Click += (_, _) => dialog.Close();
        footer.Children.Add(close);
        DockPanel.SetDock(footer, Dock.Bottom);
        layout.Children.Add(footer);

        var box = new TextBox
        {
            Text = text, IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            FontFamily = new System.Windows.Media.FontFamily("Consolas"), FontSize = 11.5
        };
        AutomationProperties.SetName(box, title);
        layout.Children.Add(box);
        dialog.Content = layout;
        dialog.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
        dialog.ShowDialog();
    }

    public static string? PromptText(Window? owner, string title, string hint, string actionLabel, string initialText = "")
    {
        string? result = null;
        var dialog = CreateWindow(owner, title, 560, 380);
        var layout = new DockPanel { Margin = new Thickness(16, 14, 16, 16) };
        var header = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
        header.Children.Add(new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeights.SemiBold });
        var subtitle = new TextBlock { Text = hint, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
        subtitle.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        header.Children.Add(subtitle);
        DockPanel.SetDock(header, Dock.Top);
        layout.Children.Add(header);

        var box = new TextBox
        {
            Text = initialText, AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            FontFamily = new System.Windows.Media.FontFamily("Consolas"), FontSize = 11.5
        };
        AutomationProperties.SetName(box, title);

        var footer = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        var cancel = new Button { Content = "Cancel", MinWidth = 84, Margin = new Thickness(0, 0, 8, 0), IsCancel = true };
        var apply = new Button { Content = actionLabel, MinWidth = 104, Tag = "primary" };
        apply.SetResourceReference(Control.BackgroundProperty, "Accent");
        apply.Click += (_, _) => { result = box.Text; dialog.DialogResult = true; dialog.Close(); };
        cancel.Click += (_, _) => { dialog.DialogResult = false; dialog.Close(); };
        footer.Children.Add(cancel);
        footer.Children.Add(apply);
        DockPanel.SetDock(footer, Dock.Bottom);
        layout.Children.Add(footer);
        layout.Children.Add(box);

        dialog.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
            { result = box.Text; dialog.DialogResult = true; dialog.Close(); e.Handled = true; }
        };
        dialog.Content = layout;
        dialog.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
        dialog.ShowDialog();
        return result;
    }

    private static Window CreateWindow(Window? owner, string title, double width, double height)
    {
        var validOwner = owner is not null && owner.IsVisible && PresentationSource.FromVisual(owner) is not null;
        var window = new Window
        {
            Title = title,
            Width = width,
            MinWidth = 340,
            ShowInTaskbar = false,
            ResizeMode = height > 0 ? ResizeMode.CanResize : ResizeMode.NoResize,
            WindowStartupLocation = validOwner ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen
        };
        if (height > 0) { window.Height = height; window.MinHeight = 260; }
        if (validOwner) { window.Owner = owner; window.Topmost = owner!.Topmost; }
        window.SetResourceReference(Window.BackgroundProperty, "Surface");
        window.SetResourceReference(Control.ForegroundProperty, "Ink");
        DwmWindowChrome.Attach(window);
        window.Loaded += (_, _) => WindowPlacement.FitToMonitor(window);
        WindowPlacement.OnScaleChanged(window, () => WindowPlacement.FitToMonitor(window));
        return window;
    }
}
