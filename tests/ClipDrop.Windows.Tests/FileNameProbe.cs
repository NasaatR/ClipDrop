using System;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;
using ClipDrop.Windows.Views;

internal static class FileNameProbe
{
    public static void Run(string output, Action<bool, string> check)
    {
        const string original = "Mosaic_campaign_reference_render_1080x1920_approved_v021.psd";
        var label = new FileNameText { FullText = original, FontFamily = new FontFamily("Segoe UI"), FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
        var window = new Window { Content = label, Width = 230, Height = 100, ShowInTaskbar = false };
        window.SetResourceReference(Control.BackgroundProperty, "Surface");
        window.SetResourceReference(Control.ForegroundProperty, "Ink");
        try
        {
            window.Show(); UiProbe.Pump();
            check(label.Text.Contains('…') && label.Text.StartsWith("Mosaic", StringComparison.Ordinal) && label.Text.EndsWith("v021.psd", StringComparison.Ordinal),
                "Real WPF layout preserves the distinguishing filename suffix in a narrow slot");
            var peer = UIElementAutomationPeer.CreatePeerForElement(label)!;
            check(peer.GetName() == original, "Assistive technology receives the full filename instead of the shortened display");
            var measured = new FormattedText(label.Text, CultureInfo.GetCultureInfo("en-US"), FlowDirection.LeftToRight,
                new Typeface(label.FontFamily, label.FontStyle, label.FontWeight, label.FontStretch), label.FontSize, Brushes.Black, VisualTreeHelper.GetDpi(label).PixelsPerDip);
            check(measured.WidthIncludingTrailingWhitespace <= label.ActualWidth, "Rendered filename width fits the actual native column");
            UiProbe.CaptureWindow(window, Path.Combine(output, "filename-middle-dark.png"));
            window.Width = 760; UiProbe.Pump();
            check(label.Text == original, "Widening the native column restores the exact original name");
            window.Width = 240; label.FontSize = 20; UiProbe.Pump();
            check(label.Text.Contains('…') && label.Text.EndsWith(".psd", StringComparison.Ordinal), "Changing font size recalculates filename fitting without a stale width cache");
            var changed = original.Replace("v021", "v022"); label.FullText = changed; UiProbe.Pump();
            check(label.Text.EndsWith("v022.psd", StringComparison.Ordinal) && peer.GetName() == changed, "Recycling a filename updates both the visible ending and accessible full name");
            label.FullText = "Отчёт_финальная_съёмка_👩🏽‍🎨_v07.tar.gz"; UiProbe.Pump();
            check(label.Text.EndsWith(".tar.gz", StringComparison.Ordinal), "Actual WPF font fitting retains a compound extension in a Unicode name");
            label.PreserveEnd = false; label.FullText = original; UiProbe.Pump();
            check(label.Text == original && label.TextTrimming == TextTrimming.CharacterEllipsis, "Text-note mode retains the existing native end-trimming policy");
        }
        finally { window.Close(); }
    }
}
