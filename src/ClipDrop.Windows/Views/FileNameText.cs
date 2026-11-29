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
    private double _fittedWidth = double.NaN;
    private bool _queued;
    public FileNameText()
    {
        TextWrapping = TextWrapping.NoWrap; TextTrimming = TextTrimming.CharacterEllipsis;
        SizeChanged += (_, e) =>
        {
            if (double.IsNaN(Width) && HorizontalAlignment != HorizontalAlignment.Stretch && _width > 0 &&
                !double.IsNaN(_fittedWidth) && Math.Abs(e.NewSize.Width - _fittedWidth) <= 1.5 && e.NewSize.Width < _width)
                return;
            Fit(e.NewSize.Width);
        };
        Loaded += (_, _) => Fit(ActualWidth);
    }
    private static void Changed(DependencyObject owner, DependencyPropertyChangedEventArgs e)
    {
        var label = (FileNameText)owner;
        System.Windows.Automation.AutomationProperties.SetName(label, label.FullText ?? "");
        label._signature = ""; label._width = double.NaN; label._fittedWidth = double.NaN;
        var budget = label.Budget(label.ActualWidth);
        if (budget > 0) label.Fit(budget);
        else { label.TextTrimming = TextTrimming.CharacterEllipsis; label.Text = label.FullText ?? ""; }
    }
    static FileNameText()
    {
        foreach (var property in new[] { FontFamilyProperty, FontSizeProperty, FontWeightProperty,
            FontStyleProperty, FontStretchProperty, LanguageProperty, FlowDirectionProperty, PaddingProperty, WidthProperty, MaxWidthProperty })
            property.OverrideMetadata(typeof(FileNameText), new FrameworkPropertyMetadata(FormatChanged));
    }
    private static void FormatChanged(DependencyObject owner, DependencyPropertyChangedEventArgs e)
    {
        var label = (FileNameText)owner;
        label._signature = ""; label._width = double.NaN; label._fittedWidth = double.NaN;
        label.QueueFit();
    }
    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    { base.OnDpiChanged(oldDpi, newDpi); _signature = ""; _width = double.NaN; _fittedWidth = double.NaN; QueueFit(); }
    private void QueueFit()
    {
        if (_queued || !IsLoaded) return;
        _queued = true;
        Dispatcher.BeginInvoke(() => { _queued = false; if (IsLoaded) Fit(ActualWidth); }, System.Windows.Threading.DispatcherPriority.Render);
    }
    private double Budget(double actual)
    {
        var width = double.IsFinite(Width) ? Width : actual;
        if (double.IsFinite(MaxWidth)) width = Math.Min(width, MaxWidth);
        return width;
    }
    private void Fit(double actual)
    {
        var width = Budget(actual);
        if (!double.IsFinite(width) || width <= 0) return;
        var name = FullText ?? "";
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var available = Math.Max(0, width - Padding.Left - Padding.Right - .5);
        var signature = string.Join("|", name, PreserveEnd, FontFamily.Source, FontSize, FontWeight, FontStyle, FontStretch, Language.IetfLanguageTag, dpi, FlowDirection, Padding);
        if (_signature == signature && _width.Equals(width)) return;
        _signature = signature; _width = width;
        if (!PreserveEnd)
        { _fittedWidth = double.NaN; TextTrimming = TextTrimming.CharacterEllipsis; if (Text != name) Text = name; return; }
        CultureInfo culture;
        try { culture = Language.GetSpecificCulture(); } catch (InvalidOperationException) { culture = CultureInfo.CurrentUICulture; }
        var typeface = new Typeface(FontFamily, FontStyle, FontWeight, FontStretch);
        double Measure(string text) => new FormattedText(text, culture, FlowDirection, typeface, FontSize, Brushes.Black, dpi).WidthIncludingTrailingWhitespace;
        var fitted = FileNameElision.Fit(name, available, Measure);
        _fittedWidth = Measure(fitted) + Padding.Left + Padding.Right;
        if (Text != fitted) Text = fitted;
    }
    protected override AutomationPeer OnCreateAutomationPeer() => new FullNamePeer(this);
    private sealed class FullNamePeer(FileNameText owner) : TextBlockAutomationPeer(owner)
    {
        protected override string GetNameCore() => ((FileNameText)Owner).FullText ?? "";
    }
}
