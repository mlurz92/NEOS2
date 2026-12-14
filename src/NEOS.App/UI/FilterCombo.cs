using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace NEOS.App.UI;

/// <summary>Beschriftetes Filter-Auswahlfeld im NEOS-Stil („Alle“ + Einträge mit ID).</summary>
public sealed class FilterCombo : Border
{
    private readonly ComboBox _box;
    private readonly Func<List<(long id, string label)>> _items;
    private readonly List<long?> _ids = new();
    private bool _suspend;
    public long? Value { get; private set; }
    public event Action? Changed;

    public FilterCombo(string label, Func<List<(long id, string label)>> items, string allText = "Alle", double minWidth = 130)
    {
        _items = items;
        _allText = allText;
        _box = new ComboBox { MinWidth = minWidth, MaxWidth = 230, BorderThickness = new Thickness(0), Background = Brushes.Transparent, Padding = new Thickness(0, 0, 4, 0), MinHeight = 20, FontSize = 12.5 };
        Background = Brushes.White; BorderBrush = Look.LineStrongBrush; BorderThickness = new Thickness(1); CornerRadius = new CornerRadius(7);
        Padding = new Thickness(10, 3, 4, 2);
        VerticalAlignment = VerticalAlignment.Center;
        Child = new StackPanel { Children = { new TextBlock { Text = label, FontSize = 10.5, FontWeight = FontWeight.SemiBold, Foreground = Look.MutedBrush }, _box } };
        ToolTip.SetTip(this, $"Filter {label}");
        _box.SelectionChanged += (_, _) =>
        {
            if (_suspend || _box.SelectedIndex < 0) return;
            Value = _box.SelectedIndex < _ids.Count ? _ids[_box.SelectedIndex] : null;
            Changed?.Invoke();
        };
        Refresh();
    }

    private readonly string _allText;

    public void Refresh()
    {
        _suspend = true;
        try
        {
            var list = _items();
            _ids.Clear(); _ids.Add(null); _ids.AddRange(list.Select(x => (long?)x.id));
            _box.ItemsSource = new[] { _allText }.Concat(list.Select(x => x.label)).ToList();
            var idx = _ids.IndexOf(Value);
            if (idx < 0) { Value = null; idx = 0; }
            _box.SelectedIndex = idx;
        }
        finally { _suspend = false; }
    }

    public void Set(long? v, bool raise = false)
    {
        Value = v;
        Refresh();
        if (raise) Changed?.Invoke();
    }
}
