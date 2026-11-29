using System;
using System.Globalization;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;
using ClipDrop.Core;

namespace ClipDrop.Windows.Views;

// Bind FullText, not Text. A normal TextBlock remains the renderer, so theme,
// font inheritance, line metrics and native text accessibility stay intact.
public sealed class FileNameText : TextBlock
{
    public static readonly DependencyProperty FullTextProperty = DependencyProperty.Register(nameof(FullText), typeof(string), typeof(FileNameText), new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsMeasure, Changed));
    public static readonly DependencyProperty PreserveEndProperty = DependencyProperty.Register(nameof(PreserveEnd), typeof(bool), typeof(FileNameText), new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsMeasure, Changed));
    public string FullText { get => (string)GetValue(FullTextProperty); set => SetValue(FullTextProperty, value); }
    public bool PreserveEnd { get => (bool)GetValue(PreserveEndProperty); set => SetValue(PreserveEndProperty, value); }
    private string _signature = "";
    private double _width = double.NaN;
    private bool _queued;
    public FileNameText()
    {
        TextWrapping = TextWrapping.NoWrap; TextTrimming = TextTrimming.CharacterEllipsis;
        SizeChanged += (_, e) => Fit(e.NewSize.Width);
        Loaded += (_, _) => Fit(ActualWidth);
    }
    private static void Changed(DependencyObject owner, DependencyPropertyChangedEventArgs e)
    {
        var label = (FileNameText)owner;
        System.Windows.Automation.AutomationProperties.SetName(label, label.FullText ?? "");
        if (label.ActualWidth > 0) label.Fit(label.ActualWidth);
        else label.Text = label.FullText ?? "";
    }
    static FileNameText()
    {
        foreach (var property in new[] { FontFamilyProperty, FontSizeProperty, FontWeightProperty,
            FontStyleProperty, FontStretchProperty, LanguageProperty, FlowDirectionProperty })
            property.OverrideMetadata(typeof(FileNameText), new FrameworkPropertyMetadata(FormatChanged));
    }
    private static void FormatChanged(DependencyObject owner, DependencyPropertyChangedEventArgs e) => ((FileNameText)owner).QueueFit();
    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    { base.OnDpiChanged(oldDpi, newDpi); QueueFit(); }
    private void QueueFit()
    {
        if (_queued || !IsLoaded) return;
        _queued = true;
        Dispatcher.BeginInvoke(() => { _queued = false; if (IsLoaded) Fit(ActualWidth); }, System.Windows.Threading.DispatcherPriority.Render);
    }
    private void Fit(double width)
    {
        var name = FullText ?? "";
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var signature = string.Join("|", name, PreserveEnd, FontFamily.Source, FontSize, FontWeight, FontStyle, FontStretch, Language.IetfLanguageTag, dpi, FlowDirection);
        if (_signature == signature && _width.Equals(width)) return;
        _signature = signature; _width = width;
        if (!PreserveEnd)
        { TextTrimming = TextTrimming.CharacterEllipsis; Text = name; return; }
        CultureInfo culture;
        try { culture = Language.GetSpecificCulture(); } catch (InvalidOperationException) { culture = CultureInfo.CurrentUICulture; }
        var typeface = new Typeface(FontFamily, FontStyle, FontWeight, FontStretch);
        var fitted = FileNameElision.Fit(name, Math.Max(0, width - .5), text => new FormattedText(text, culture, FlowDirection,
            typeface, FontSize, Brushes.Black, dpi).WidthIncludingTrailingWhitespace);
        if (Text != fitted) Text = fitted;
    }
    protected override AutomationPeer OnCreateAutomationPeer() => new FullNamePeer(this);
    private sealed class FullNamePeer(FileNameText owner) : TextBlockAutomationPeer(owner)
    {
        protected override string GetNameCore() => ((FileNameText)Owner).FullText ?? "";
    }
}
