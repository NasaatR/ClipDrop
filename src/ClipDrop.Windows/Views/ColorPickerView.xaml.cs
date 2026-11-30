using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ClipDrop.Core;

namespace ClipDrop.Windows.Views;

public partial class ColorPickerView : UserControl
{
    private enum DisplayFormat { Hex, Rgb, Hsl }
    public sealed record Draft(string Hex, string Red, string Green, string Blue, string? Hue = null, string? Saturation = null, string? Brightness = null);
    public static readonly string[] Palette = { "#111111", "#1E1E1E", "#F5F5F5", "#141C2B", "#334155", "#2563EB", "#7C3AED", "#E11D48", "#F59E0B", "#16A34A", "#06B6D4", "#FFFFFF" };
    private readonly List<(Button Button, string Color)> _swatches = new();
    private readonly Action<string> _copy;
    private readonly NumberField _hue, _saturation, _brightness;
    private HsvColor _hsv;
    private RgbColor _color;
    private DisplayFormat _format;
    private bool _sync;
    private (RgbColor From, RgbColor To)? _saturationStops, _brightnessStops;
    private RgbColor? _displayedColor;
    public event Action<string>? Changed;
    public event Action? CommitRequested;
    public event Action? CloseRequested;
    public event Action? RestoreRequested;
    public event Action? AutomaticRequested;
    public ColorPlane ColorArea => Plane;
    public Slider HueSlider => _hue.Rail;
    public NumberField SaturationField => _saturation;
    public NumberField BrightnessField => _brightness;
    public ColorPickerView(string name, RgbColor color, Action<string>? copy = null, RgbColor? defaults = null, IReadOnlyList<string>? recent = null)
    {
        _copy = copy ?? Clipboard.SetText;
        InitializeComponent();
        TitleLabel.Text = name;
        SetOpening(color);
        var baseline = ColorValues.ToHsv(defaults ?? color);
        NumberField Channel(string label, Func<double> read, double max, Action<double> write, double initial, string unit)
        {
            var row = new Grid { Margin = new Thickness(0, 2, 0, 2) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(64) }); row.ColumnDefinitions.Add(new ColumnDefinition());
            row.Children.Add(new TextBlock { Text = label, FontSize = 12, VerticalAlignment = VerticalAlignment.Center });
            var field = new NumberField(label, read, 0, max, write, .1, unit, initial, 2, label == "Hue" ? 1 : 2);
            Grid.SetColumn(field, 1); row.Children.Add(field); Channels.Children.Add(row); return field;
        }
        _hue = Channel("Hue", () => _hsv.Hue, 359.99, value => Choose(_hsv with { Hue = value }), baseline.Hue, "°");
        _saturation = Channel("Saturation", () => _hsv.Saturation * 100, 100, value => Choose(_hsv with { Saturation = value / 100 }), baseline.Saturation * 100, "%");
        _brightness = Channel("Brightness", () => _hsv.Value * 100, 100, value => Choose(_hsv with { Value = value / 100 }), baseline.Value * 100, "%");
        ResetButton.Apply(ThemeReset, "color to theme", "Remove the custom color and follow the current theme");
        void AddSwatch(Panel panel, string hex, string action)
        {
            ColorValues.TryParse(hex, out var rgb);
            var face = new Border { Width = 16, Height = 16, CornerRadius = new CornerRadius(3), Background = Brush(rgb), BorderThickness = new Thickness(1) };
            face.SetResourceReference(Border.BorderBrushProperty, "Stroke");
            var button = new Button { Content = face, Height = 26, MinHeight = 0, Padding = new Thickness(1), Margin = new Thickness(1), ToolTip = hex, BorderThickness = new Thickness(1) };
            System.Windows.Automation.AutomationProperties.SetName(button, action + hex);
            button.Click += (_, _) => { SetColor(rgb); Changed?.Invoke(_color.Hex); CommitRequested?.Invoke(); };
            panel.Children.Add(button); _swatches.Add((button, hex));
        }
        foreach (var hex in Palette) AddSwatch(Swatches, hex, "Use ");
        if (recent is { Count: > 0 })
        {
            RecentSection.Visibility = Visibility.Visible;
            foreach (var hex in recent) AddSwatch(RecentSwatches, hex, "Reuse ");
        }
        Plane.Changed += hsv => { if (!_sync) Choose(hsv); };
        Plane.CommitRequested += () => CommitRequested?.Invoke();
        foreach (var field in new[] { _hue, _saturation, _brightness }) field.Rail.Style = (Style)Application.Current.FindResource("ColorSliderStyle");
        var spectrum = new LinearGradientBrush { StartPoint = new Point(0, .5), EndPoint = new Point(1, .5) };
        foreach (var hue in new[] { 0d, 60, 120, 180, 240, 300, 360 }) spectrum.GradientStops.Add(new GradientStop(ColorFrom(ColorValues.FromHsv(new(hue, 1, 1))), hue / 360));
        spectrum.Freeze(); _hue.Rail.Background = spectrum;
        System.Windows.Automation.AutomationProperties.SetName(FormatToggle, "Color format: HEX");
        SetColor(color);
    }
    private static Color ColorFrom(RgbColor rgb) => Color.FromRgb(rgb.R, rgb.G, rgb.B);
    private static Brush Ramp(RgbColor from, RgbColor to)
    {
        var brush = new LinearGradientBrush { StartPoint = new Point(0, .5), EndPoint = new Point(1, .5) };
        for (var i = 0; i <= 24; i++)
        {
            var position = i / 24d; var t = position * position;
            byte Channel(byte a, byte b) => (byte)Math.Round(a + (b - a) * t);
            brush.GradientStops.Add(new GradientStop(Color.FromRgb(Channel(from.R, to.R), Channel(from.G, to.G), Channel(from.B, to.B)), position));
        }
        brush.Freeze(); return brush;
    }
    private static Brush Brush(RgbColor rgb) { var brush = new SolidColorBrush(Color.FromRgb(rgb.R, rgb.G, rgb.B)); brush.Freeze(); return brush; }
    public void SetOpening(RgbColor color)
    {
        OpeningFace.Background = Brush(color);
        PreviousButton.ToolTip = $"Restore {color.Hex} · original on the left, current on the right";
    }
    public void SetDefaults(RgbColor color)
    {
        var hsv = ColorValues.ToHsv(color); _hue.UpdateDefault(hsv.Hue); _saturation.UpdateDefault(hsv.Saturation * 100); _brightness.UpdateDefault(hsv.Value * 100);
    }
    public void SetColor(RgbColor color)
    {
        var next = ColorValues.ToHsv(color);
        if (next.Saturation == 0) next = next with { Hue = _hsv.Hue };
        _hsv = next; _color = color; Update(true);
    }
    private void Choose(HsvColor hsv)
    {
        _hsv = hsv; _color = ColorValues.FromHsv(hsv); Update(false); Changed?.Invoke(_color.Hex);
    }
    private void Update(bool force)
    {
        _sync = true;
        try
        {
            var saturation = (ColorValues.FromHsv(_hsv with { Saturation = 0 }), ColorValues.FromHsv(_hsv with { Saturation = 1 }));
            var brightness = (new RgbColor(0, 0, 0), ColorValues.FromHsv(_hsv with { Value = 1 }));
            if (_saturationStops != saturation)
            {
                _saturation.Rail.Background = Ramp(saturation.Item1, saturation.Item2);
                _saturationStops = saturation;
            }
            if (_brightnessStops != brightness)
            {
                _brightness.Rail.Background = Ramp(brightness.Item1, brightness.Item2);
                _brightnessStops = brightness;
            }
            Plane.Set(_hsv);
            foreach (var field in new[] { _hue, _saturation, _brightness })
            {
                if (force) field.Sync(); else field.SyncPreview();
            }
            var colorChanged = _displayedColor != _color;
            if (colorChanged) CurrentFace.Background = Brush(_color);
            _displayedColor = _color;
            if (force || !HexInput.IsKeyboardFocusWithin) { HexInput.Text = FormattedColor(); HexInput.SetResourceReference(BorderBrushProperty, "Stroke"); }
            void Channel(TextBox box, byte value)
            { if (force || !box.IsKeyboardFocusWithin) { box.Text = value.ToString(CultureInfo.InvariantCulture); box.SetResourceReference(BorderBrushProperty, "Stroke"); } }
            Channel(Red, _color.R); Channel(Green, _color.G); Channel(Blue, _color.B);
            if (!colorChanged) return;
            foreach (var entry in _swatches)
            {
                var selected = entry.Color == _color.Hex;
                entry.Button.SetResourceReference(Control.BorderBrushProperty, selected ? "Ink" : "Stroke");
                System.Windows.Automation.AutomationProperties.SetItemStatus(entry.Button, selected ? "Selected color" : "");
            }
        }
        finally { _sync = false; }
    }
    private string FormattedColor() => _format switch
    {
        DisplayFormat.Rgb => _color.RgbString,
        DisplayFormat.Hsl => ColorValues.FormatHsl(_color),
        _ => _color.Hex
    };
    private void OnFormatToggle(object sender, RoutedEventArgs e)
    {
        _format = (DisplayFormat)(((int)_format + 1) % 3);
        var label = _format switch { DisplayFormat.Rgb => "RGB", DisplayFormat.Hsl => "HSL", _ => "HEX" };
        FormatToggle.Content = label;
        System.Windows.Automation.AutomationProperties.SetName(FormatToggle, "Color format: " + label);
        HexInput.Text = FormattedColor();
        HexInput.SetResourceReference(BorderBrushProperty, "Stroke");
        Status.Text = "";
    }
    private void CommitHex()
    {
        if (_sync) return;
        if (!ColorValues.TryParse(HexInput.Text, out var color))
        { HexInput.BorderBrush = Brushes.IndianRed; Status.Text = "Enter #RRGGBB, #RGB, rgb(r,g,b), or hsl(h,s%,l%)"; return; }
        ApplyExact(color);
    }
    private void CommitChannels()
    {
        if (_sync) return;
        var validR = byte.TryParse(Red.Text, out var r); var validG = byte.TryParse(Green.Text, out var g); var validB = byte.TryParse(Blue.Text, out var b);
        if (!validR || !validG || !validB)
        {
            if (validR) Red.SetResourceReference(BorderBrushProperty, "Stroke"); else Red.BorderBrush = Brushes.IndianRed;
            if (validG) Green.SetResourceReference(BorderBrushProperty, "Stroke"); else Green.BorderBrush = Brushes.IndianRed;
            if (validB) Blue.SetResourceReference(BorderBrushProperty, "Stroke"); else Blue.BorderBrush = Brushes.IndianRed;
            Status.Text = "RGB channels use whole numbers from 0 to 255"; return;
        }
        ApplyExact(new(r, g, b));
    }
    private void ApplyExact(RgbColor color)
    {
        if (color != _color)
        {
            SetColor(color);
            Changed?.Invoke(_color.Hex);
            CommitRequested?.Invoke();
        }
        else
        {
            // Keeping the same HEX must not quantize precise HSV or make an inherited color custom.
            HexInput.Text = FormattedColor();
            HexInput.SetResourceReference(BorderBrushProperty, "Stroke");
            foreach (var channel in new[] { Red, Green, Blue }) channel.SetResourceReference(BorderBrushProperty, "Stroke");
        }
        Status.Text = "";
    }
    private bool ChannelsDraft() => !byte.TryParse(Red.Text, out var r) || !byte.TryParse(Green.Text, out var g) || !byte.TryParse(Blue.Text, out var b) || new RgbColor(r, g, b) != _color;
    public void FlushChannels() { foreach (var field in new[] { _hue, _saturation, _brightness }) field.Flush(); }
    public void CommitPendingInput()
    { foreach (var field in new[] { _hue, _saturation, _brightness }) { if (field.Input.IsKeyboardFocusWithin) field.Commit(); field.Flush(); } if (HexInput.IsKeyboardFocusWithin) CommitHex(); else if (Red.IsKeyboardFocusWithin || Green.IsKeyboardFocusWithin || Blue.IsKeyboardFocusWithin) CommitChannels(); }
    public Draft? CaptureDraft() => (_hue.HasDraft || _saturation.HasDraft || _brightness.HasDraft || !ColorValues.TryParse(HexInput.Text, out var parsed) || parsed != _color || ExactValues.IsExpanded && ChannelsDraft())
        ? new(HexInput.Text, Red.Text, Green.Text, Blue.Text, _hue.Input.Text, _saturation.Input.Text, _brightness.Input.Text) : null;
    public void RestoreDraft(Draft draft)
    {
        HexInput.Text = draft.Hex; Red.Text = draft.Red; Green.Text = draft.Green; Blue.Text = draft.Blue;
        if (draft.Hue is not null) _hue.RestoreDraft(draft.Hue);
        if (draft.Saturation is not null) _saturation.RestoreDraft(draft.Saturation);
        if (draft.Brightness is not null) _brightness.RestoreDraft(draft.Brightness);
        ExactValues.IsExpanded = ChannelsDraft();
        Status.Text = "Unfinished value kept";
    }
    private void OnHexLostFocus(object sender, KeyboardFocusChangedEventArgs e) => CommitHex();
    private void OnHexKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { CommitHex(); e.Handled = true; }
        else if (e.Key == Key.Escape && (!ColorValues.TryParse(HexInput.Text, out var parsed) || parsed != _color))
        { Update(true); Status.Text = "Valid preview kept"; e.Handled = true; }
    }
    private void OnChannelsLostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (e.NewFocus != Red && e.NewFocus != Green && e.NewFocus != Blue) CommitChannels();
    }
    private void OnChannelsKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { CommitChannels(); e.Handled = true; }
        else if (e.Key == Key.Escape && ChannelsDraft()) { Update(true); e.Handled = true; }
    }
    private void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        foreach (var field in new[] { _hue, _saturation, _brightness })
        {
            if (field.Rail.IsScrubbing) return;
            if (field.Input.IsKeyboardFocusWithin && field.HasDraft) { field.Sync(); e.Handled = true; return; }
        }
        if (HexInput.IsKeyboardFocusWithin && (!ColorValues.TryParse(HexInput.Text, out var parsed) || parsed != _color)) return;
        if ((Red.IsKeyboardFocusWithin || Green.IsKeyboardFocusWithin || Blue.IsKeyboardFocusWithin) && ChannelsDraft()) return;
        CloseRequested?.Invoke(); e.Handled = true;
    }
    private void OnDone(object sender, RoutedEventArgs e) { CommitRequested?.Invoke(); CloseRequested?.Invoke(); }
    private void OnPrevious(object sender, RoutedEventArgs e) => RestoreRequested?.Invoke();
    private void OnAutomatic(object sender, RoutedEventArgs e) { AutomaticRequested?.Invoke(); CloseRequested?.Invoke(); }
    private void OnCopy(object sender, RoutedEventArgs e)
    {
        try { CommitPendingInput(); _copy(FormattedColor()); Status.Text = $"{FormatToggle.Content} color copied"; }
        catch (System.Runtime.InteropServices.ExternalException) { Status.Text = "Clipboard busy · retry Copy"; }
    }
}
