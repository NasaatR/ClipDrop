using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using NumberBoxSpinButtonPlacementMode = Wpf.Ui.Controls.NumberBoxSpinButtonPlacementMode;

namespace ClipDrop.Windows.Views;

// One numeric primitive for settings and color channels. Pending pointer input
// is cancelled before scoped reset or external preset changes, never replayed.
public sealed class NumberField : Grid
{
    private readonly Func<double> _read;
    private readonly Action<double> _write;
    private readonly double _min, _max, _step;
    private double _default;
    private readonly string _unit;
    private readonly int _decimals;
    private readonly DispatcherTimer _preview = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private readonly PreciseNumberBox _box;
    private bool _syncing, _invalidDraft;
    private double? _pending;
    private long _resetRevision;
    public string Label { get; }
    public System.Windows.Controls.TextBox Input => _box;
    public ScrubSlider Rail { get; }
    public Button ResetButton { get; }
    public NumberField(string label, Func<double> read, double min, double max, Action<double> write, double step = 1, string unit = "", double? defaultValue = null, int decimals = 2, double exponent = 1, double? sliderMax = null, double? sliderMin = null)
    {
        Label = label; _unit = unit; _read = read; _write = write; _min = min; _max = max; _step = step; _decimals = decimals;
        _default = Math.Clamp(defaultValue ?? read(), min, max);
        ColumnDefinitions.Add(new ColumnDefinition()); ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(88) }); ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(38) });
        var unitSuffix = unit.Length > 0 ? " " + unit : "";
        var unitTag = unit.Length > 0 ? $" ({unit})" : "";
        Rail = new ScrubSlider { Minimum = sliderMin ?? min, Maximum = sliderMax ?? max, SmallChange = step, LargeChange = Math.Max(step, ((sliderMax ?? max) - (sliderMin ?? min)) / 10), MinWidth = 48, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0), ToolTip = $"{label} · double-click to reset to {_default:0.##}{unitSuffix}" };
        _box = new PreciseNumberBox { Minimum = min, Maximum = max, SmallChange = step, LargeChange = Math.Max(step, (max - min) / 10), MaxDecimalPlaces = decimals,
            SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Hidden, ClearButtonEnabled = false, AcceptsExpression = false,
            MinHeight = 36, MinWidth = 0, Padding = new Thickness(6, 4, 6, 4), TextAlignment = TextAlignment.Right, VerticalContentAlignment = VerticalAlignment.Center,
            Style = (Style)Application.Current.FindResource("PreciseNumberBoxStyle"), ToolTip = $"{label}{unitTag} · {min:0.##}–{max:0.##}" };
        ResetButton = global::ClipDrop.Windows.Views.ResetButton.Create(label, $"Default: {_default:0.##}{unitSuffix} · double-click slider to reset · Shift-drag for fine control");
        System.Windows.Automation.AutomationProperties.SetName(Input, label + " value");
        System.Windows.Automation.AutomationProperties.SetName(Rail, label + " slider");
        System.Windows.Automation.AutomationProperties.SetHelpText(Rail, $"Double-click to reset to {_default:0.##}{unitSuffix}");
        System.Windows.Automation.AutomationProperties.SetName(ResetButton, "Reset " + label);
        Children.Add(Rail);
        var numeric = new Grid(); numeric.Children.Add(_box);
        if (unit.Length > 0)
        {
            _box.Padding = new Thickness(5, 4, 21, 4);
            var units = new TextBlock { Text = unit, FontSize = 10, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0), IsHitTestVisible = false };
            units.SetResourceReference(TextBlock.ForegroundProperty, "Muted"); numeric.Children.Add(units);
        }
        SetColumn(numeric, 1); Children.Add(numeric); SetColumn(ResetButton, 2); Children.Add(ResetButton);
        ResetButton.Click += (_, _) => ResetToDefault(); Rail.ResetRequested += ResetToDefault;
        _preview.Tick += (_, _) => Flush();
        Rail.ValueChanged += (_, _) => { if (!_syncing) { Display(Rail.Value); Queue(Rail.Value); } };
        _box.ValueChanged += (_, _) => { if (!_syncing && !_box.RetainingDraft && _box.Value is double value && double.IsFinite(value)) { Queue(value); Flush(); } };
        Rail.ScrubCompleted += () => { ClampExtendedFromRail(); Flush(); };
        Rail.BoundaryInteracted += () => { ClampExtendedFromRail(); Flush(); };
        Rail.LostKeyboardFocus += (_, _) => Flush();
        Rail.PreviewMouseWheel += (_, e) => { if (Rail.IsKeyboardFocused) { Rail.Value = Math.Clamp(Rail.Value + Math.Sign(e.Delta) * step, Rail.Minimum, Rail.Maximum); e.Handled = true; } };
        Rail.ScaleExponent = exponent;
        Input.LostKeyboardFocus += (_, _) => Commit();
        Input.PreviewKeyDown += (_, e) => {
            if (e.Key == Key.Enter) { Commit(); e.Handled = true; }
            else if (e.Key == Key.Escape) { Sync(); e.Handled = true; }
        };
        Input.PreviewMouseWheel += (_, e) => {
            if (!Input.IsKeyboardFocusWithin) return;
            e.Handled = true;
            var value = TryDraft(out var draft) ? draft : _read(); Queue(value + Math.Sign(e.Delta) * _step); Flush();
        };
        Unloaded += (_, _) => Flush(); Sync();
    }
    private double Normalize(double value) => Math.Clamp(Math.Round(value, _decimals), _min, _max);
    private void Queue(double value) { _pending = Normalize(value); if (!_preview.IsEnabled) _preview.Start(); }
    private void Display(double value)
    {
        if (Input.IsKeyboardFocusWithin) return;
        _syncing = true;
        try { _box.Value = Normalize(value); }
        finally { _syncing = false; }
    }
    public void Sync()
    {
        _preview.Stop(); _pending = null; _invalidDraft = false; Rail.CancelScrub(); _syncing = true;
        try
        {
            var current = Normalize(_read());
            Rail.Value = current;
            _box.Value = current;
            var format = _decimals > 0 ? "0." + new string('#', _decimals) : "0";
            _box.Text = current.ToString(format, CultureInfo.CurrentCulture);
            var unitSuffix = _unit.Length > 0 ? " " + _unit : "";
            var extended = current < Rail.Minimum - .00001 || current > Rail.Maximum + .00001;
            Rail.Tag = extended ? "extended" : null;
            Rail.ToolTip = extended
                ? $"{Label} · extended value {current:0.##}{unitSuffix} (rail {Rail.Minimum:0.##}–{Rail.Maximum:0.##}) · double-click to reset to {_default:0.##}{unitSuffix}"
                : $"{Label} · double-click to reset to {_default:0.##}{unitSuffix}";
        }
        finally { _syncing = false; }
        Input.SetResourceReference(Control.BorderBrushProperty, "ControlStroke");
        ResetButton.IsEnabled = Math.Abs(Normalize(_read()) - Normalize(_default)) > .00001;
    }
    public void SyncPreview() { if (_pending is null && !_invalidDraft && !Rail.IsScrubbing && !Input.IsKeyboardFocusWithin) Sync(); }
    public void Flush()
    {
        _preview.Stop(); if (_pending is not double value) return; _pending = null;
        if (_read() != value) _write(value);
        ResetButton.IsEnabled = Math.Abs(Normalize(_read()) - Normalize(_default)) > .00001;
        if (!Rail.IsScrubbing) Sync();
    }
    public bool Commit()
    {
        if (_syncing) return false;
        if (_box.RetainingDraft || !TryDraft(out var value)) { _invalidDraft = true; Input.BorderBrush = Brushes.IndianRed; return false; }
        _preview.Stop(); _pending = null; value = Normalize(value);
        if (_read() != value) _write(value); Sync(); return true;
    }
    public void UpdateDefault(double value)
    {
        _default = Math.Clamp(value, _min, _max);
        var unitSuffix = _unit.Length > 0 ? " " + _unit : "";
        ResetButton.ToolTip = $"Default: {_default:0.##}{unitSuffix} · double-click slider to reset · Shift-drag for fine control";
        System.Windows.Automation.AutomationProperties.SetHelpText(Rail, $"Double-click to reset to {_default:0.##}{unitSuffix}");
        Sync();
    }
    private void ClampExtendedFromRail()
    {
        if (_syncing) return;
        var current = _read();
        if (current < Rail.Minimum - .00001 || current > Rail.Maximum + .00001)
            Queue(Rail.Value);
    }
    public void CommitIfFocused()
    {
        if (Input.IsKeyboardFocusWithin && HasDraft && TryDraft(out _)) Commit();
        Flush();
    }
    internal void DisposeTimers()
    {
        _preview.Stop();
        _pending = null;
        Rail.CancelScrub();
    }
    public void ResetToDefault()
    {
        var revision = ++_resetRevision;
        _preview.Stop(); _pending = null; _invalidDraft = false; Rail.CancelScrub();
        _syncing = true;
        try
        {
            if (Input.IsKeyboardFocusWithin) Rail.Focus();
            if (revision != _resetRevision) return;
            if (_read() != _default) _write(_default);
        }
        finally { _syncing = false; }
        Sync();
    }
    public void RestoreDraft(string text)
    {
        Input.Text = text;
        _invalidDraft = !TryDraft(out _);
        if (_invalidDraft) Input.BorderBrush = Brushes.IndianRed;
        else Input.SetResourceReference(Control.BorderBrushProperty, "ControlStroke");
    }
    public bool HasDraft => !TryDraft(out var value) || Math.Abs(value - Normalize(_read())) > .00001;
    private bool TryDraft(out double value) =>
        (double.TryParse(Input.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out value) || double.TryParse(Input.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out value)) && double.IsFinite(value) && value >= _min && value <= _max;
}
