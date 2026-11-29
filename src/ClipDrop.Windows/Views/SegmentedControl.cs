using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace ClipDrop.Windows.Views;

// Accessible monochrome segmented control backed by native RadioButtons.
// Supports 2–5 mutually exclusive visible choices with arrow-key navigation.
public sealed class SegmentedControl : Border
{
    private readonly WrapPanel _items = new() { Orientation = Orientation.Horizontal };
    private readonly List<(RadioButton Button, string Value, string Label)> _options = new();
    private readonly string _groupName = "ClipDropSegment_" + Guid.NewGuid().ToString("N");
    private bool _syncing;

    public string SelectedValue { get; private set; } = "";
    public int SelectedIndex { get; private set; } = -1;
    public event Action<string>? SelectionChanged;

    public SegmentedControl(string accessibleName, IReadOnlyList<string> values, IReadOnlyList<string> labels, string? initialValue = null, IReadOnlyList<string>? tooltips = null)
    {
        CornerRadius = new CornerRadius(7);
        BorderThickness = new Thickness(1);
        Padding = new Thickness(2);
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Center;
        SetResourceReference(BackgroundProperty, "Control");
        SetResourceReference(BorderBrushProperty, "ControlStroke");
        AutomationProperties.SetName(this, accessibleName);
        KeyboardNavigation.SetDirectionalNavigation(this, KeyboardNavigationMode.Contained);
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Once);
        Child = _items;

        var style = (Style)Application.Current.FindResource("SegmentedRadioStyle");
        for (var i = 0; i < values.Count; i++)
        {
            var index = i;
            var value = values[i];
            var label = labels[i];
            var radio = new RadioButton
            {
                Style = style,
                GroupName = _groupName,
                Content = label,
                Tag = value,
                FontSize = 12,
                ToolTip = tooltips is not null && i < tooltips.Count ? tooltips[i] : $"{accessibleName}: {label}"
            };
            AutomationProperties.SetName(radio, $"{accessibleName}: {label}");
            radio.Checked += (_, _) =>
            {
                if (_syncing) return;
                SelectInternal(value, notify: true);
            };
            radio.PreviewKeyDown += (_, e) =>
            {
                var step = e.Key switch
                {
                    Key.Right or Key.Down => 1,
                    Key.Left or Key.Up => -1,
                    Key.Home => -_options.Count,
                    Key.End => _options.Count,
                    _ => 0
                };
                if (step == 0 || _options.Count == 0) return;
                e.Handled = true;
                var target = e.Key == Key.Home ? FindEnabled(0, 1)
                    : e.Key == Key.End ? FindEnabled(_options.Count - 1, -1)
                    : FindEnabled((index + step + _options.Count) % _options.Count, step);
                if (target < 0) return;
                _options[target].Button.Focus();
                _options[target].Button.IsChecked = true;
            };
            _options.Add((radio, value, label));
            _items.Children.Add(radio);
        }

        if (initialValue is not null) Select(initialValue);
        else if (values.Count > 0) Select(values[0]);
    }

    private int FindEnabled(int start, int step)
    {
        for (var visited = 0; visited < _options.Count; visited++)
        {
            var candidate = (start + visited * step + _options.Count * 2) % _options.Count;
            if (_options[candidate].Button.IsEnabled) return candidate;
        }
        return -1;
    }

    public IReadOnlyList<RadioButton> Options => _options.Select(o => o.Button).ToArray();

    public void Select(string value)
    {
        _syncing = true;
        try { SelectInternal(value, notify: false); }
        finally { _syncing = false; }
    }

    public void SelectIndex(int index)
    {
        if (index < 0 || index >= _options.Count) return;
        _options[index].Button.IsChecked = true;
    }

    private void SelectInternal(string value, bool notify)
    {
        var index = _options.FindIndex(o => o.Value == value);
        if (index < 0) index = 0;
        SelectedIndex = index;
        SelectedValue = _options[index].Value;
        for (var i = 0; i < _options.Count; i++)
            _options[i].Button.IsChecked = i == index;
        if (notify) SelectionChanged?.Invoke(SelectedValue);
    }
}
