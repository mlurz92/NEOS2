using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NEOS.App.Shell;

namespace NEOS.App.UI;

public enum CellKind { Text, Choice, Multi, Bool, Time, Date, Number, ReadOnly, Action }

/// <summary>Spaltendefinition einer <see cref="SheetGrid"/>.</summary>
public sealed class SheetColumn
{
    public string Key { get; init; } = "";
    public string Header { get; set; } = "";
    public string? HeaderSub { get; set; }
    public double Width { get; set; } = 120;
    public double MinWidth { get; set; } = 36;
    public double Stretch { get; set; }
    public bool Visible { get; set; } = true;
    public bool CanHide { get; set; } = true;
    public CellKind Kind { get; set; } = CellKind.Text;
    public Func<object, string?> Get { get; set; } = _ => null;
    public Func<object, string?>? Display { get; set; }
    public Func<object, (string? bg, string? fg)?>? Pill { get; set; }
    public Func<object, Color?>? CellBackground { get; set; }
    public Func<object, string, Task<bool>>? Set { get; set; }
    public Func<object, bool>? Editable { get; set; }
    public Func<object?, IReadOnlyList<string>>? Options { get; set; }
    public bool OptionsOnly { get; set; }
    public string Separators { get; set; } = ",;+/";
    public bool Wrap { get; set; }
    public bool Bold { get; set; }
    public bool Muted { get; set; }
    public TextAlignment? HeaderAlign { get; set; }
    public TextAlignment Align { get; set; } = TextAlignment.Left;
    public Func<object, string?>? Tooltip { get; set; }
    public Func<object, string?>? MergeKey { get; set; }
    public Func<object, string?>? Icon { get; set; }
    public Func<object, Color?>? IconColor { get; set; }
    public Func<object, Color?>? Foreground { get; set; }
    public bool Sortable { get; set; } = true;
    public Func<object, IComparable?>? SortKey { get; set; }
    public Action<object, Control>? Click { get; set; }
    public string? ActionIcon { get; set; }
    public Color? ColumnTint { get; set; }
    public Color? HeaderTint { get; set; }
    public string? HeaderTip { get; set; }
    public bool IsEditable(object row) => Set != null && Kind is not (CellKind.ReadOnly or CellKind.Action) && (Editable?.Invoke(row) ?? true);
}

/// <summary>
/// Excel-artige Tabelle: direkte Zellbearbeitung (Tippen, F2, Doppelklick), Navigation mit Tab/Enter/Pfeiltasten,
/// Dropdowns und Autovervollständigung in der Zelle, Mehrfachauswahl, Kopieren/Einfügen (auch mehrerer Zellen, TSV-kompatibel zu Excel),
/// Löschen mit Sicherheitsabfrage, Kontextmenü, anpassbare/ausblendbare Spalten, Sortierung, Rückgängig/Wiederholen,
/// Drag-and-drop von Zeilen, freie Zeile zur Neuanlage. Gezeichnet statt aus Einzel-Controls aufgebaut (schnell auch bei großen Datenmengen).
/// </summary>
public sealed class SheetGrid : Control
{
    // ------------------------------------------------------------ Konfiguration
    public string GridId { get; set; } = "";
    public List<SheetColumn> Columns { get; } = new();
    public Func<object, object> RowKey { get; set; } = r => r;
    public Func<string, string, Task<object?>>? NewRow { get; set; }
    public string NewRowHint { get; set; } = "Neuer Eintrag – hier direkt eintippen …";
    public Func<object, Color?>? RowAccent { get; set; }
    public Func<object, Color?>? RowBackground { get; set; }
    public Func<object, bool>? RowMuted { get; set; }
    public Func<object, double?>? RowMinHeight { get; set; }
    public bool AutoHeight { get; set; }
    /// <summary>Spalten proportional verkleinern statt horizontal zu scrollen (kompakte Karten).</summary>
    public bool ShrinkToFit { get; set; }
    /// <summary>Kleinster Skalierungsfaktor für nicht dehnbare Spalten bei ShrinkToFit (darunter erscheint die horizontale Bildlaufleiste).</summary>
    public double ShrinkLimit { get; set; } = 0.6;
    /// <summary>Layoutbedingt ausgeblendete Spalten (unabhängig von Benutzereinstellungen).</summary>
    public HashSet<string> AutoHidden { get; } = new();
    private bool Shown(SheetColumn c) => c.Visible && !AutoHidden.Contains(c.Key);
    public double RowHeight { get; set; } = 28;
    public double HeaderHeight { get; set; } = 30;
    public bool ShowHeader { get; set; } = true;
    public double FontSize { get; set; } = 12.5;
    public string EmptyText { get; set; } = "Keine Einträge";
    public bool AllowSort { get; set; } = true;
    public Func<IReadOnlyList<object>, Task>? DeleteRows { get; set; }
    public string DeleteRowsLabel { get; set; } = "Zeile(n) löschen …";
    public Action<object>? RowOpen { get; set; }
    public Action<ContextMenuRequest>? BuildContextMenu { get; set; }
    public string? DragFormat { get; set; }
    public Func<IReadOnlyList<object>, string>? DragPayload { get; set; }
    public Func<string, object?, bool, Task>? DropPayload { get; set; }
    public bool AcceptExternalDrop { get; set; } = true;
    public event Action? SelectionChanged;

    public sealed class ContextMenuRequest
    {
        public object? Row { get; init; }
        public SheetColumn? Column { get; init; }
        public IReadOnlyList<object> SelectedRows { get; init; } = Array.Empty<object>();
        public List<Control> Items { get; } = new();
        public void Add(string header, string? icon, Action a, bool enabled = true)
        {
            var mi = new MenuItem { Header = header, IsEnabled = enabled };
            if (icon != null) mi.Icon = new PathIcon { Data = Look.Geo(icon), Width = 14, Height = 14 };
            mi.Click += (_, _) => a();
            Items.Add(mi);
        }
        public MenuItem Sub(string header, string? icon)
        {
            var mi = new MenuItem { Header = header };
            if (icon != null) mi.Icon = new PathIcon { Data = Look.Geo(icon), Width = 14, Height = 14 };
            Items.Add(mi);
            return mi;
        }
        public void Separator() { if (Items.Count > 0 && Items[^1] is not Avalonia.Controls.Separator) Items.Add(new Avalonia.Controls.Separator()); }
    }

    // ------------------------------------------------------------ Zustand
    private List<object> _source = new();
    private List<object> _rows = new();
    private List<SheetColumn> _vis = new();
    private double[] _colX = Array.Empty<double>(), _colW = Array.Empty<double>();
    private double[] _rowY = Array.Empty<double>(), _rowH = Array.Empty<double>();
    private double _contentW, _contentH;
    private double _scrollY, _scrollX;
    private int _ar = -1, _ac = -1, _anR = -1, _anC = -1; // aktive Zelle / Anker
    private int _hoverRow = -1;
    private SheetColumn? _sortCol;
    private bool _sortDesc;
    private readonly ScrollBar _vbar = new() { Orientation = Orientation.Vertical, AllowAutoHide = false };
    private readonly ScrollBar _hbar = new() { Orientation = Orientation.Horizontal, AllowAutoHide = false };
    private readonly TextBox _editor = new() { Classes = { "cell" } };
    private readonly Popup _popup = new() { IsLightDismissEnabled = false, Placement = PlacementMode.Bottom, MaxHeight = 280 };
    private readonly ListBox _popupList = new() { Classes = { "cellpopup" }, MaxHeight = 270, MinWidth = 160 };
    private bool _editing;
    private int _er = -1, _ec = -1;
    private string _editOriginal = "";
    private bool _committing;
    private readonly Dictionary<(object, string), string> _pending = new();
    private object? _focusKeyAfterReload;
    private int _focusColAfterReload = -1;
    private (int col, double startX, double startW)? _resize;
    private bool _selecting;
    private Point _pressPoint;
    private bool _dragArmed;
    private const double Gutter = 12;
    private bool HasGutter => RowAccent != null || DragFormat != null;
    private bool HasNewRow => NewRow != null;
    private int RowCount => _rows.Count + (HasNewRow ? 1 : 0);
    private double HH => ShowHeader ? HeaderHeight : 0;

    private static readonly Typeface Tf = new(Look.Font, FontStyle.Normal, FontWeight.Normal);
    private static readonly Typeface TfBold = new(Look.Font, FontStyle.Normal, FontWeight.SemiBold);
    private static readonly Typeface TfItalic = new(Look.Font, FontStyle.Italic, FontWeight.Normal);
    private static readonly IBrush BText = new ImmutableSolidColorBrush(Look.Text);
    private static readonly IBrush BMuted = new ImmutableSolidColorBrush(Look.TextMuted);
    private static readonly IBrush BHeader = new ImmutableSolidColorBrush(Color.Parse("#EEF3F9"));
    private static readonly IBrush BHover = new ImmutableSolidColorBrush(Color.Parse("#F5F9FE"));
    private static readonly IBrush BSel = new ImmutableSolidColorBrush(Color.FromArgb(70, 47, 111, 192));
    private static readonly IBrush BPending = new ImmutableSolidColorBrush(Color.Parse("#1F5FA8"));
    private static readonly IPen PLine = new ImmutablePen(new ImmutableSolidColorBrush(Color.Parse("#E5EBF2")), 1);
    private static readonly IPen PHeadLine = new ImmutablePen(new ImmutableSolidColorBrush(Color.Parse("#D3DEEA")), 1);
    private static readonly IPen PActive = new ImmutablePen(new ImmutableSolidColorBrush(Look.Accent), 2);
    private static readonly IPen PSelBorder = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromArgb(160, 47, 111, 192)), 1);
    private readonly Dictionary<string, FormattedText> _ftCache = new();
    private readonly Dictionary<string, Geometry> _geoCache = new();

    public SheetGrid()
    {
        Focusable = true;
        ClipToBounds = true;
        Cursor = Cursor.Default;
        VisualChildren.Add(_vbar); LogicalChildren.Add(_vbar);
        VisualChildren.Add(_hbar); LogicalChildren.Add(_hbar);
        VisualChildren.Add(_editor); LogicalChildren.Add(_editor);
        _popup.Child = new Border { Child = _popupList, Background = Brushes.White, BorderBrush = Look.LineStrongBrush, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 3, Blur = 12, Color = Color.FromArgb(60, 0, 30, 80) }) };
        _popup.PlacementTarget = _editor;
        LogicalChildren.Add(_popup);
        _editor.IsVisible = false;
        _editor.FontSize = FontSize;
        _vbar.PropertyChanged += (_, e) => { if (e.Property == RangeBase.ValueProperty) { _scrollY = _vbar.Value; PositionEditor(); InvalidateVisual(); } };
        _hbar.PropertyChanged += (_, e) => { if (e.Property == RangeBase.ValueProperty) { _scrollX = _hbar.Value; PositionEditor(); InvalidateVisual(); } };
        AddHandler(KeyDownEvent, OnPreviewKeyDown, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        _editor.TextChanged += (_, _) => { if (_editing) UpdatePopup(false); };
        _editor.LostFocus += async (_, _) =>
        {
            await Task.Delay(120);
            if (!_editing || _committing) return;
            if (_editor.IsKeyboardFocusWithin || _popupList.IsKeyboardFocusWithin) return;
            if (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is Visual fv && (fv == this || (_popup.Child is Visual pc && pc.IsVisualAncestorOf(fv)))) return;
            await CommitEdit(0, 0, keepFocus: false);
        };
        _popupList.PointerReleased += async (_, _) =>
        {
            if (_popupList.SelectedItem is string s) { ApplyOption(s); await CommitEdit(0, 0); }
        };
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DropEvent, OnDrop);
    }

    // ------------------------------------------------------------ Daten
    public IReadOnlyList<object> Rows => _rows;

    public void SetRows(IEnumerable<object> rows)
    {
        object? activeKey = _ar >= 0 && _ar < _rows.Count ? RowKey(_rows[_ar]) : null;
        bool activeWasNew = HasNewRow && _ar == _rows.Count;
        object? editKey = _editing && _er >= 0 && _er < _rows.Count ? RowKey(_rows[_er]) : null;
        _source = rows.ToList();
        ApplySort();
        _ftCache.Clear();
        _pending.Clear();
        int Find(object? key) => key is null ? -1 : _rows.FindIndex(r => Equals(RowKey(r), key));
        if (_focusKeyAfterReload != null && Find(_focusKeyAfterReload) is var fi and >= 0)
        {
            _ar = _anR = fi;
            if (_focusColAfterReload >= 0) _ac = _anC = _focusColAfterReload;
            _focusKeyAfterReload = null;
        }
        else if (activeKey != null) { var i = Find(activeKey); _ar = _anR = i >= 0 ? i : Math.Min(_ar, RowCount - 1); }
        else if (activeWasNew) _ar = _anR = RowCount - 1;
        if (_editing)
        {
            if (editKey != null) { var i = Find(editKey); if (i < 0) { CancelEdit(); Toasts.Show("Der bearbeitete Eintrag wurde zwischenzeitlich von einem anderen Benutzer entfernt oder verschoben.", "warn"); } else _er = i; }
            else if (HasNewRow && _er >= 0) _er = _rows.Count;
        }
        InvalidateMeasure();
        InvalidateVisual();
    }

    public void Refresh() { _ftCache.Clear(); InvalidateMeasure(); InvalidateVisual(); }

    private void ApplySort()
    {
        _rows = _source;
        if (_sortCol != null)
        {
            var key = _sortCol.SortKey ?? (r => (IComparable?)(_sortCol.Get(r) ?? ""));
            var cmp = Comparer<object>.Create((a, b) => CompareKeys(key(a), key(b)));
            _rows = (_sortDesc ? _source.OrderByDescending(r => r, cmp) : _source.OrderBy(r => r, cmp)).ToList();
        }
    }

    private static int CompareKeys(IComparable? a, IComparable? b)
    {
        if (a is null && b is null) return 0;
        if (a is null) return 1;
        if (b is null) return -1;
        if (a is string sa && b is string sb)
        {
            if (double.TryParse(sa.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var da) && double.TryParse(sb.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var db)) return da.CompareTo(db);
            return string.Compare(sa, sb, StringComparison.CurrentCultureIgnoreCase);
        }
        try { return a.CompareTo(b); } catch { return string.Compare(a.ToString(), b.ToString(), StringComparison.CurrentCulture); }
    }

    public void LoadPrefs()
    {
        if (GridId.Length == 0) return;
        foreach (var c in Columns)
        {
            if (Prefs.Get($"grid.{GridId}.w.{c.Key}") is { } w && double.TryParse(w, NumberStyles.Float, CultureInfo.InvariantCulture, out var wd)) c.Width = Math.Max(c.MinWidth, wd);
            if (c.CanHide && Prefs.Get($"grid.{GridId}.v.{c.Key}") is { } v) c.Visible = v == "1";
        }
        InvalidateMeasure();
    }

    public IReadOnlyList<object> SelectedRows()
    {
        if (_ar < 0) return Array.Empty<object>();
        int a = Math.Min(_ar, _anR), b = Math.Max(_ar, _anR);
        var l = new List<object>();
        for (int i = Math.Max(0, a); i <= b && i < _rows.Count; i++) l.Add(_rows[i]);
        return l;
    }

    public object? ActiveRow => _ar >= 0 && _ar < _rows.Count ? _rows[_ar] : null;
    public bool IsEditing => _editing;

    public void FocusRow(object key, string? colKey = null)
    {
        var i = _rows.FindIndex(r => Equals(RowKey(r), key));
        var ci = colKey is null ? -1 : _vis.FindIndex(c => c.Key == colKey);
        if (i < 0) { _focusKeyAfterReload = key; _focusColAfterReload = ci; return; }
        _ar = _anR = i;
        if (ci >= 0) _ac = _anC = ci; else if (_ac < 0) _ac = _anC = 0;
        EnsureVisible(); InvalidateVisual();
    }

    public void FocusNewRow(string? colKey = null)
    {
        if (!HasNewRow) return;
        _ar = _anR = _rows.Count;
        var ci = colKey is null ? _vis.FindIndex(c => c.Set != null) : _vis.FindIndex(c => c.Key == colKey);
        _ac = _anC = Math.Max(0, ci);
        Focus(); EnsureVisible(); InvalidateVisual();
    }

    // ------------------------------------------------------------ Layout
    private void ComputeColumns(double width)
    {
        _vis = Columns.Where(Shown).ToList();
        _colX = new double[_vis.Count]; _colW = new double[_vis.Count];
        double x = HasGutter ? Gutter : 0, total = x;
        foreach (var c in _vis) total += c.Width;
        double avail = width - (_vbarVisible ? 12 : 0);
        double extra = Math.Max(0, avail - total);
        double stretchSum = _vis.Sum(c => c.Stretch);
        // ShrinkToFit: zuerst dehnbare Spalten (Bemerkung o. ä.) bis 70 px, dann übrige breite Textspalten proportional; kompakte Spalten (≤ 100 px: Datum, Zeit, Status) bleiben unverändert.
        var target = _vis.Select(c => c.Width).ToArray();
        if (ShrinkToFit && width > 0 && total > avail)
        {
            double over = total - avail;
            // gleichmäßig über alle dehnbaren Spalten verteilen (Wasserstandsverfahren), keine unter 70 px
            for (int guard = 0; guard < 8 && over > 0.5; guard++)
            {
                var idx = Enumerable.Range(0, _vis.Count).Where(i => _vis[i].Stretch > 0 && target[i] > 70.5).ToList();
                if (idx.Count == 0) break;
                double share = over / idx.Count;
                foreach (var i in idx) { var d = Math.Min(share, target[i] - 70); target[i] -= d; over -= d; }
            }
            if (over > 0)
            {
                double flex = 0;
                for (int i = 0; i < _vis.Count; i++) if (target[i] > 100 && _vis[i].Stretch == 0) flex += target[i];
                if (flex > 0)
                {
                    double f = Math.Max(ShrinkLimit, (flex - over) / flex);
                    // Kopfzeilentext bleibt lesbar: keine Spalte schmaler als ihre Überschrift (Näherung 7,2 px je Zeichen + Innenabstand)
                    for (int i = 0; i < _vis.Count; i++) if (target[i] > 100 && _vis[i].Stretch == 0) target[i] = Math.Max(Math.Min(target[i], Math.Max(64, _vis[i].Header.Length * 7.2 + 18)), target[i] * f);
                }
            }
        }
        for (int i = 0; i < _vis.Count; i++)
        {
            var baseW = target[i];
            var w = baseW + (stretchSum > 0 ? extra * _vis[i].Stretch / stretchSum : 0);
            _colX[i] = x; _colW[i] = w; x += w;
        }
        _contentW = x;
        if (_ac >= _vis.Count) _ac = _anC = _vis.Count - 1;
    }

    private bool _vbarVisible;

    /// <summary>Stellt sicher, dass Zeilen-/Spaltengeometrie zum aktuellen Datenstand passt (Render vor Measure).</summary>
    private void SyncLayout()
    {
        if (_colW.Length != Columns.Count(Shown)) ComputeColumns(Math.Max(0, Bounds.Width));
        if (_rowH.Length != RowCount) ComputeRows();
    }

    private void ComputeRows()
    {
        int n = RowCount;
        _rowY = new double[n + 1]; _rowH = new double[n];
        double y = 0;
        bool wrap = _vis.Any(c => c.Wrap);
        for (int i = 0; i < n; i++)
        {
            double h = RowHeight;
            if (i < _rows.Count)
            {
                var row = _rows[i];
                if (RowMinHeight?.Invoke(row) is { } mh) h = Math.Max(h, mh);
                if (wrap)
                    for (int c = 0; c < _vis.Count; c++)
                    {
                        if (!_vis[c].Wrap) continue;
                        var t = CellText(row, _vis[c]);
                        if (string.IsNullOrEmpty(t)) continue;
                        var ft = Ft(t, _vis[c].Bold, BText, Math.Max(10, _colW[c] - 13 - (_vis[c].Icon?.Invoke(row) != null ? 22 : 0)), true);
                        h = Math.Max(h, ft.Height + 10);
                    }
            }
            _rowY[i] = y; _rowH[i] = h; y += h;
        }
        _rowY[n] = y;
        _contentH = y;
    }

    protected override Size MeasureOverride(Size available)
    {
        var w = double.IsInfinity(available.Width) ? Columns.Where(Shown).Sum(c => c.Width) + (HasGutter ? Gutter : 0) : available.Width;
        _vbarVisible = false;
        ComputeColumns(w);
        ComputeRows();
        double emptyH = _rows.Count == 0 && !HasNewRow ? 44 : 0;
        if (AutoHeight)
        {
            var hbar = _contentW > w + 0.5 ? 12 : 0;
            return new Size(w, HH + _contentH + emptyH + hbar + 2);
        }
        var h = double.IsInfinity(available.Height) ? Math.Min(600, HH + _contentH + emptyH + 2) : available.Height;
        if (HH + _contentH + 2 > h) { _vbarVisible = true; ComputeColumns(w); ComputeRows(); }
        _editor.Measure(new Size(400, 200));
        _vbar.Measure(new Size(12, h)); _hbar.Measure(new Size(w, 12));
        return new Size(w, h);
    }

    protected override Size ArrangeOverride(Size final)
    {
        double vw = final.Width, vh = final.Height - HH;
        bool needH = _contentW > vw + 0.5;
        bool needV = !AutoHeight && _contentH > vh - (needH ? 12 : 0) + 0.5;
        if (needV != _vbarVisible) { _vbarVisible = needV; ComputeColumns(final.Width); ComputeRows(); needH = _contentW > vw - (needV ? 12 : 0) + 0.5; }
        _vbar.IsVisible = needV; _hbar.IsVisible = needH;
        double viewH = vh - (needH ? 12 : 0), viewW = vw - (needV ? 12 : 0);
        _vbar.Maximum = Math.Max(0, _contentH - viewH); _vbar.ViewportSize = viewH; _vbar.SmallChange = RowHeight; _vbar.LargeChange = Math.Max(RowHeight, viewH - RowHeight);
        _hbar.Maximum = Math.Max(0, _contentW - viewW); _hbar.ViewportSize = viewW; _hbar.SmallChange = 40; _hbar.LargeChange = viewW * 0.8;
        _scrollY = Math.Clamp(_scrollY, 0, _vbar.Maximum); _vbar.Value = _scrollY;
        _scrollX = Math.Clamp(_scrollX, 0, _hbar.Maximum); _hbar.Value = _scrollX;
        if (!needV) _scrollY = 0;
        if (!needH) _scrollX = 0;
        _vbar.Arrange(new Rect(final.Width - 12, HH, 12, Math.Max(0, viewH)));
        _hbar.Arrange(new Rect(0, final.Height - 12, Math.Max(0, viewW), 12));
        PositionEditor();
        return final;
    }

    private Rect CellRect(int r, int c)
    {
        if (r < 0 || c < 0 || r >= _rowH.Length || c >= _colW.Length) return default;
        return new Rect(_colX[c] - _scrollX, HH + _rowY[r] - _scrollY, _colW[c], _rowH[r]);
    }

    private void PositionEditor()
    {
        if (!_editing) return;
        var rc = CellRect(_er, _ec);
        if (rc.Width <= 0) return;
        var h = _vis[_ec].Wrap ? Math.Max(rc.Height, 60) : rc.Height;
        _editor.Arrange(new Rect(rc.X + 1, rc.Y + 1, Math.Max(40, rc.Width - 2), Math.Max(20, h - 2)));
    }

    // ------------------------------------------------------------ Zeichnen
    private FormattedText Ft(string text, bool bold, IBrush brush, double maxW = 0, bool wrap = false, bool italic = false, double? size = null)
    {
        var fs = (size ?? FontSize) * Look.FontScale;
        var key = string.Concat(text, "\u0001", bold ? "b" : "n", italic ? "i" : "", brush.GetHashCode().ToString(), "\u0001", ((int)maxW).ToString(), wrap ? "w" : "", fs.ToString(CultureInfo.InvariantCulture));
        if (_ftCache.TryGetValue(key, out var ft)) return ft;
        ft = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, italic ? TfItalic : bold ? TfBold : Tf, fs, brush);
        if (maxW > 0)
        {
            ft.MaxTextWidth = maxW;
            if (!wrap) { ft.MaxLineCount = 1; ft.Trimming = TextTrimming.CharacterEllipsis; }
        }
        if (_ftCache.Count > 6000) _ftCache.Clear();
        _ftCache[key] = ft;
        return ft;
    }

    private Geometry G(string path)
    {
        if (!_geoCache.TryGetValue(path, out var g)) _geoCache[path] = g = Geometry.Parse(path);
        return g;
    }

    private string? CellText(object row, SheetColumn c)
    {
        if (_pending.TryGetValue((RowKey(row), c.Key), out var p)) return p;
        return (c.Display ?? c.Get)(row);
    }

    public override void Render(DrawingContext ctx)
    {
        SyncLayout();
        var b = Bounds;
        ctx.FillRectangle(Brushes.White, new Rect(0, 0, b.Width, b.Height));
        double viewBottom = b.Height - (_hbar.IsVisible ? 12 : 0);
        double viewRight = b.Width - (_vbar.IsVisible ? 12 : 0);

        using (ctx.PushClip(new Rect(0, HH, viewRight, Math.Max(0, viewBottom - HH))))
        {
            // Spaltentönung (z. B. heutiger Tag)
            for (int c = 0; c < _vis.Count; c++)
                if (_vis[c].ColumnTint is { } tint)
                    ctx.FillRectangle(new SolidColorBrush(tint), new Rect(_colX[c] - _scrollX, HH, _colW[c], Math.Min(_contentH, viewBottom - HH)));

            int first = Math.Max(0, LowerBound(_scrollY));
            int rc = Math.Min(RowCount, _rowH.Length);
            for (int r = first; r < rc; r++)
            {
                double y = HH + _rowY[r] - _scrollY;
                if (y > viewBottom) break;
                DrawRow(ctx, r, y, viewRight);
            }
            DrawMerged(ctx, viewBottom);
            DrawSelection(ctx);
            if (_rows.Count == 0 && !HasNewRow)
            {
                var ft = Ft(EmptyText, false, BMuted, 0, false, true);
                ctx.DrawText(ft, new Point(Math.Max(12, (viewRight - ft.Width) / 2), HH + 14));
            }
        }
        if (ShowHeader) DrawHeader(ctx, viewRight);
    }

    private int LowerBound(double y)
    {
        int lo = 0, hi = Math.Min(RowCount, _rowH.Length) - 1, ans = 0;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;
            if (_rowY[mid] + _rowH[mid] < y) lo = mid + 1; else { ans = mid; hi = mid - 1; }
        }
        return ans;
    }

    private void DrawHeader(DrawingContext ctx, double viewRight)
    {
        ctx.FillRectangle(BHeader, new Rect(0, 0, Bounds.Width, HH));
        using (ctx.PushClip(new Rect(0, 0, viewRight, HH)))
        {
            for (int c = 0; c < _vis.Count; c++)
            {
                var col = _vis[c];
                var x = _colX[c] - _scrollX;
                if (col.HeaderTint is { } ht) ctx.FillRectangle(new SolidColorBrush(ht), new Rect(x, 0, _colW[c], HH));
                var label = col.Header + (_sortCol == col ? (_sortDesc ? "  ▼" : "  ▲") : "");
                var maxW = Math.Max(8, _colW[c] - 12);
                if (col.HeaderSub != null)
                {
                    var t1 = Ft(label, true, BText, maxW, false, false, FontSize + 0.5);
                    var t2 = Ft(col.HeaderSub, true, BText, maxW, false, false, FontSize + 0.5);
                    var ha = col.HeaderAlign ?? col.Align;
                    double tx1 = Align(ha, x, _colW[c], t1.Width), tx2 = Align(ha, x, _colW[c], t2.Width);
                    var tot = t1.Height + t2.Height;
                    ctx.DrawText(t1, new Point(tx1, (HH - tot) / 2));
                    ctx.DrawText(t2, new Point(tx2, (HH - tot) / 2 + t1.Height));
                }
                else
                {
                    var t = Ft(label, true, BText, maxW, false);
                    ctx.DrawText(t, new Point(Align(col.HeaderAlign ?? col.Align, x, _colW[c], t.Width), Math.Max(2, (HH - t.Height) / 2)));
                }
                ctx.DrawLine(PLine, new Point(x + _colW[c] - 0.5, 5), new Point(x + _colW[c] - 0.5, HH - 5));
            }
        }
        ctx.DrawLine(PHeadLine, new Point(0, HH - 0.5), new Point(Bounds.Width, HH - 0.5));
    }

    private static double Align(TextAlignment a, double x, double w, double tw) => a switch
    {
        TextAlignment.Center => x + Math.Max(6, (w - tw) / 2),
        TextAlignment.Right => x + Math.Max(6, w - tw - 7),
        _ => x + 7,
    };

    private void DrawRow(DrawingContext ctx, int r, double y, double viewRight)
    {
        double h = _rowH[r];
        bool isNew = r >= _rows.Count;
        var row = isNew ? null : _rows[r];
        if (row != null && RowBackground?.Invoke(row) is { } rb) ctx.FillRectangle(new SolidColorBrush(rb), new Rect(-_scrollX, y, _contentW, h));
        if (r == _hoverRow && !isNew) ctx.FillRectangle(BHover, new Rect(-_scrollX, y, _contentW, h));
        bool muted = row != null && RowMuted?.Invoke(row) == true;

        if (HasGutter && row != null)
        {
            if (RowAccent?.Invoke(row) is { } ac) ctx.DrawRectangle(new SolidColorBrush(ac), null, new RoundedRect(new Rect(3 - _scrollX, y + 4, 4, h - 8), 2));
            if (DragFormat != null && r == _hoverRow)
            {
                using (ctx.PushTransform(Matrix.CreateScale(0.5, 0.5) * Matrix.CreateTranslation(-1 - _scrollX, y + h / 2 - 6)))
                    ctx.DrawGeometry(BMuted, null, G(Icons.DragVertical));
            }
        }

        for (int c = 0; c < _vis.Count; c++)
        {
            var col = _vis[c];
            double x = _colX[c] - _scrollX, w = _colW[c];
            if (x > viewRight) break;
            if (x + w < 0) continue;
            if (isNew)
            {
                if (c == FirstEditableCol())
                    ctx.DrawText(Ft("+  " + NewRowHint, false, BMuted, Math.Max(40, _contentW - x - 20), false, true), new Point(x + 7, y + (h - 16) / 2));
                continue;
            }
            if (col.MergeKey != null && IsMerged(r, col)) continue; // verbundene Zellen: zweiter Durchgang
            DrawCell(ctx, row!, col, x, y, w, h, muted);
            ctx.DrawLine(PLine, new Point(x + w - 0.5, y), new Point(x + w - 0.5, y + h));
            ctx.DrawLine(PLine, new Point(x, y + h - 0.5), new Point(x + w, y + h - 0.5));
        }
        if (HasGutter) ctx.DrawLine(PLine, new Point(-_scrollX, y + h - 0.5), new Point(Gutter - _scrollX, y + h - 0.5));
    }

    private bool IsMerged(int r, SheetColumn col)
    {
        if (col.MergeKey == null || r >= _rows.Count) return false;
        var k = col.MergeKey(_rows[r]);
        if (k == null) return false;
        return (r > 0 && col.MergeKey(_rows[r - 1]) == k) || (r + 1 < _rows.Count && col.MergeKey(_rows[r + 1]) == k);
    }

    /// <summary>Zweiter Durchgang: vertikal verbundene Zellen (z. B. Gruppe „Sonstiges“ im Wochenplan).</summary>
    private void DrawMerged(DrawingContext ctx, double viewBottom)
    {
        for (int c = 0; c < _vis.Count; c++)
        {
            var col = _vis[c];
            if (col.MergeKey == null) continue;
            double x = _colX[c] - _scrollX, w = _colW[c];
            int r = 0;
            while (r < _rows.Count)
            {
                var k = col.MergeKey(_rows[r]);
                int en = r;
                if (k != null) while (en + 1 < _rows.Count && col.MergeKey(_rows[en + 1]) == k) en++;
                if (en > r)
                {
                    double gy = HH + _rowY[r] - _scrollY, gh = _rowY[en] + _rowH[en] - _rowY[r];
                    if (gy < viewBottom && gy + gh > HH)
                    {
                        var bg = RowBackground?.Invoke(_rows[r]);
                        ctx.FillRectangle(bg is { } bc ? new SolidColorBrush(bc) : Brushes.White, new Rect(x, gy, w, gh));
                        DrawCell(ctx, _rows[r], col, x, gy, w, gh, false);
                        ctx.DrawLine(PLine, new Point(x + w - 0.5, gy), new Point(x + w - 0.5, gy + gh));
                        ctx.DrawLine(PLine, new Point(x, gy + gh - 0.5), new Point(x + w, gy + gh - 0.5));
                    }
                }
                r = en + 1;
            }
        }
    }

    private int FirstEditableCol()
    {
        for (int i = 0; i < _vis.Count; i++) if (_vis[i].Set != null && _vis[i].Kind is not (CellKind.ReadOnly or CellKind.Action)) return i;
        return 0;
    }

    private void DrawCell(DrawingContext ctx, object row, SheetColumn col, double x, double y, double w, double h, bool muted)
    {
        if (col.CellBackground?.Invoke(row) is { } cb) ctx.FillRectangle(new SolidColorBrush(cb), new Rect(x, y, w, h));
        var key = (RowKey(row), col.Key);
        bool pending = _pending.ContainsKey(key);
        if (col.Kind == CellKind.Action)
        {
            // zeilenabhängiges Symbol (z. B. Erledigt-Kreis) hat Vorrang vor dem festen Aktionssymbol
            var aIcon = col.Icon?.Invoke(row) ?? col.ActionIcon;
            if (aIcon != null)
            {
                var aBrush = col.Icon?.Invoke(row) != null && col.IconColor?.Invoke(row) is { } ic ? new SolidColorBrush(ic) : BMuted;
                var sc = col.Icon != null ? 0.75 : 0.66;
                using (ctx.PushTransform(Matrix.CreateScale(sc, sc) * Matrix.CreateTranslation(x + (w - 24 * sc) / 2, y + (h - 24 * sc) / 2)))
                    ctx.DrawGeometry(aBrush, null, G(aIcon));
            }
            return;
        }
        if (col.Kind == CellKind.Bool)
        {
            var v = col.Get(row);
            var on = v is "1" or "ja" or "Ja" or "true" or "x";
            var txt = string.IsNullOrEmpty(v) ? "" : on ? "ja" : "nein";
            if (txt.Length > 0)
            {
                var ftb = Ft(txt, false, pending ? BPending : muted ? BMuted : BText);
                ctx.DrawText(ftb, new Point(Align(col.Align, x, w, ftb.Width), y + (h - ftb.Height) / 2));
            }
            return;
        }
        var text = CellText(row, col);
        if (string.IsNullOrEmpty(text) && col.Icon == null) return;
        double tx = x + 7;
        if (col.Icon?.Invoke(row) is { } ip)
        {
            var ic = col.IconColor?.Invoke(row) ?? Look.Blue;
            double ix = string.IsNullOrEmpty(text) && col.Align == TextAlignment.Center ? x + (w - 16) / 2 : tx;
            using (ctx.PushTransform(Matrix.CreateScale(0.67, 0.67) * Matrix.CreateTranslation(ix, y + (h - 16) / 2)))
                ctx.DrawGeometry(new SolidColorBrush(ic), null, G(ip));
            tx += 22;
        }
        if (string.IsNullOrEmpty(text)) return;
        if (!pending && col.Pill?.Invoke(row) is { } pill)
        {
            var fg = new SolidColorBrush(Look.C(pill.fg, Look.Text));
            var ft = Ft(text, true, fg, Math.Max(10, w - 22), false, false, FontSize - 1);
            double pw = Math.Min(w - 10, ft.Width + 16), ph = Math.Min(h - 6, ft.Height + 5);
            double px = col.Align == TextAlignment.Center ? x + (w - pw) / 2 : tx - 2;
            var rr = new RoundedRect(new Rect(px, y + (h - ph) / 2, pw, ph), 4);
            ctx.DrawRectangle(new SolidColorBrush(Look.C(pill.bg, Color.Parse("#E5E8EC"))), null, rr);
            ctx.DrawText(ft, new Point(px + (pw - ft.Width) / 2, y + (h - ft.Height) / 2));
            return;
        }
        IBrush brush = pending ? BPending : muted || col.Muted ? BMuted : col.Foreground?.Invoke(row) is { } fc ? new SolidColorBrush(fc) : BText;
        var maxW = Math.Max(8, x + w - tx - 6);
        var f = Ft(text, col.Bold, brush, maxW, col.Wrap, pending);
        double ty = col.Wrap ? y + Math.Max(5, (h - f.Height) / 2) : y + (h - f.Height) / 2;
        double ax = col.Align == TextAlignment.Left ? tx : Align(col.Align, x, w, f.Width);
        ctx.DrawText(f, new Point(ax, ty));
        if (muted && RowMuted != null && col.Key is "patient" or "label")
            ctx.DrawLine(new Pen(BMuted, 1), new Point(ax, ty + f.Height / 2), new Point(ax + Math.Min(f.Width, maxW), ty + f.Height / 2));
    }

    private void DrawSelection(DrawingContext ctx)
    {
        if (_ar < 0 || _ac < 0 || _ar >= RowCount || _ac >= _vis.Count) return;
        int r1 = Math.Min(_ar, _anR), r2 = Math.Max(_ar, _anR), c1 = Math.Min(_ac, _anC), c2 = Math.Max(_ac, _anC);
        r1 = Math.Max(0, r1); c1 = Math.Max(0, c1);
        if (r2 >= RowCount) r2 = RowCount - 1;
        if (c2 >= _vis.Count) c2 = _vis.Count - 1;
        var a = CellRect(r1, c1); var bb = CellRect(r2, c2);
        var sel = new Rect(a.TopLeft, bb.BottomRight);
        if (r1 != r2 || c1 != c2)
        {
            ctx.FillRectangle(BSel, sel);
            ctx.DrawRectangle(null, PSelBorder, sel.Deflate(0.5));
        }
        if (!IsKeyboardFocusWithin && !_editing) return;
        var act = CellRect(_ar, _ac);
        ctx.DrawRectangle(null, PActive, act.Deflate(1));
        var col = _vis[_ac];
        bool isNew = _ar >= _rows.Count;
        if (!_editing && (col.Kind == CellKind.Choice || col.Options != null) && (isNew ? col.Set != null : col.IsEditable(_rows[_ar])))
        {
            using (ctx.PushTransform(Matrix.CreateScale(0.6, 0.6) * Matrix.CreateTranslation(act.Right - 17, act.Y + (act.Height - 14) / 2)))
                ctx.DrawGeometry(BMuted, null, G(Icons.ChevronDown));
        }
    }

    // ------------------------------------------------------------ Hit-Test
    private (int r, int c, bool header, int resizeCol, bool gutter) Hit(Point p)
    {
        int c = -1, rc = -1;
        double x = p.X + _scrollX;
        for (int i = 0; i < _vis.Count; i++)
        {
            if (Math.Abs(x - (_colX[i] + _colW[i])) <= 4 && p.Y < HH) rc = i;
            if (x >= _colX[i] && x < _colX[i] + _colW[i]) c = i;
        }
        if (ShowHeader && p.Y < HH) return (-1, c, true, rc, false);
        SyncLayout();
        double y = p.Y - HH + _scrollY;
        int r = -1;
        if (y >= 0 && y < _contentH) r = LowerBound(y);
        if (r >= _rowH.Length) r = -1;
        if (r >= 0 && r < RowCount && !(y >= _rowY[r] && y < _rowY[r] + _rowH[r])) r = -1;
        bool gutter = HasGutter && x < Gutter;
        if (gutter && c < 0) c = 0;
        // verbundene Zellen: auf erste Zeile der Gruppe abbilden
        if (r >= 0 && r < _rows.Count && c >= 0 && _vis[c].MergeKey is { } mk && mk(_rows[r]) is { } k)
            while (r > 0 && mk(_rows[r - 1]) == k) r--;
        return (r, c, false, -1, gutter);
    }

    // ------------------------------------------------------------ Maus
    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var p = e.GetPosition(this);
        if (_resize is { } rz)
        {
            var col = _vis[rz.col];
            col.Width = Math.Max(col.MinWidth, rz.startW + (p.X - rz.startX));
            if (col.Stretch > 0) col.Stretch = 0;
            InvalidateMeasure(); InvalidateVisual();
            return;
        }
        var h = Hit(p);
        Cursor = h.header && h.resizeCol >= 0 ? new Cursor(StandardCursorType.SizeWestEast) : h.gutter && DragFormat != null && h.r >= 0 && h.r < _rows.Count ? new Cursor(StandardCursorType.SizeAll) : Cursor.Default;
        if (_dragArmed && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && (Math.Abs(p.X - _pressPoint.X) > 5 || Math.Abs(p.Y - _pressPoint.Y) > 5))
        {
            _dragArmed = false;
            StartDrag(e);
            return;
        }
        if (_selecting && h.r >= 0 && h.c >= 0)
        {
            if (h.r != _ar || h.c != _ac) { _ar = Math.Min(h.r, RowCount - 1); _ac = h.c; InvalidateVisual(); }
        }
        if (h.r != _hoverRow) { _hoverRow = h.r; InvalidateVisual(); }
        // Tooltip mit vollständigem Zellinhalt
        string? tip = null;
        if (h.header && h.c >= 0) tip = _vis[h.c].HeaderTip ?? _vis[h.c].Header + (_vis[h.c].Sortable && AllowSort ? " – Klick: sortieren, Rechtsklick: Spalten ein-/ausblenden" : "");
        else if (h.r >= 0 && h.r < _rows.Count && h.c >= 0)
        {
            var col = _vis[h.c];
            tip = col.Tooltip?.Invoke(_rows[h.r]);
            if (tip == null && col.Kind is not (CellKind.Action or CellKind.Bool))
            {
                var t = CellText(_rows[h.r], col);
                if (!string.IsNullOrEmpty(t) && (t.Length > 12 || t.Contains('\n'))) { var ft = Ft(t, col.Bold, BText); if (ft.Width > _colW[h.c] - 14 && !col.Wrap) tip = t; }
            }
        }
        if (!Equals(ToolTip.GetTip(this), tip)) { ToolTip.SetIsOpen(this, false); ToolTip.SetTip(this, tip); }
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _hoverRow = -1; InvalidateVisual();
    }

    protected override async void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var p = e.GetPosition(this);
        var pt = e.GetCurrentPoint(this);
        var h = Hit(p);
        if (_editing && !(h.r == _er && h.c == _ec)) { if (!await CommitEdit(0, 0)) return; }
        Focus();
        if (h.header)
        {
            if (pt.Properties.IsRightButtonPressed) { ShowColumnMenu(); e.Handled = true; return; }
            if (h.resizeCol >= 0) { _resize = (h.resizeCol, p.X, _colW[h.resizeCol]); e.Pointer.Capture(this); e.Handled = true; return; }
            if (h.c >= 0 && AllowSort && _vis[h.c].Sortable && _vis[h.c].Kind != CellKind.Action)
            {
                if (_sortCol == _vis[h.c]) { if (_sortDesc) { _sortCol = null; _sortDesc = false; } else _sortDesc = true; }
                else { _sortCol = _vis[h.c]; _sortDesc = false; }
                ApplySort(); InvalidateMeasure(); InvalidateVisual();
            }
            e.Handled = true;
            return;
        }
        if (h.r < 0 || h.c < 0) { e.Handled = true; return; }
        bool shift = (e.KeyModifiers & KeyModifiers.Shift) != 0;
        if (pt.Properties.IsRightButtonPressed)
        {
            if (!InSelection(h.r, h.c)) { _ar = _anR = h.r; _ac = _anC = h.c; }
            InvalidateVisual();
            ShowContextMenu(h.r, h.c);
            e.Handled = true;
            return;
        }
        if (h.gutter && DragFormat != null && h.r < _rows.Count)
        {
            if (!InSelection(h.r, 0)) { _ar = _anR = h.r; _ac = _anC = Math.Max(0, h.c); }
            _dragArmed = true; _pressPoint = p;
            InvalidateVisual(); e.Handled = true;
            return;
        }
        bool wasActive = h.r == _ar && h.c == _ac && _anR == _ar && _anC == _ac;
        if (shift && _ar >= 0) { _ar = h.r; _ac = h.c; }
        else { _ar = _anR = h.r; _ac = _anC = h.c; _selecting = true; e.Pointer.Capture(this); }
        SelectionChanged?.Invoke();
        InvalidateVisual();
        var col = _vis[h.c];
        bool isNew = h.r >= _rows.Count;
        if (col.Kind == CellKind.Action && !isNew && col.Click != null) { col.Click(_rows[h.r], this); _selecting = false; e.Pointer.Capture(null); e.Handled = true; return; }
        if (e.ClickCount == 2 && !isNew)
        {
            _selecting = false; e.Pointer.Capture(null);
            if (col.IsEditable(_rows[h.r])) StartEdit(null, true);
            else RowOpen?.Invoke(_rows[h.r]);
        }
        else if (!isNew && col.Kind == CellKind.Bool && col.IsEditable(_rows[h.r]) && wasActive)
        {
            await ToggleBool(h.r, col);
        }
        else if (wasActive && !shift && (col.Kind == CellKind.Choice || col.Options != null) && (isNew ? col.Set != null : col.IsEditable(_rows[h.r])))
        {
            _selecting = false; e.Pointer.Capture(null);
            StartEdit(null, true, openList: true);
        }
        else if (isNew && e.ClickCount >= 1 && col.Set != null && col.Kind is not (CellKind.ReadOnly or CellKind.Action))
        {
            _selecting = false; e.Pointer.Capture(null);
            StartEdit(null, true, openList: col.Kind == CellKind.Choice);
        }
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_resize is { } rz)
        {
            var col = _vis[rz.col];
            if (GridId.Length > 0) Prefs.Set($"grid.{GridId}.w.{col.Key}", col.Width.ToString(CultureInfo.InvariantCulture));
            _resize = null;
        }
        _selecting = false; _dragArmed = false;
        e.Pointer.Capture(null);
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        if (_vbar.IsVisible && !AutoHeight)
        {
            var old = _scrollY;
            _scrollY = Math.Clamp(_scrollY - e.Delta.Y * RowHeight * 3, 0, _vbar.Maximum);
            if ((e.KeyModifiers & KeyModifiers.Shift) != 0 && _hbar.IsVisible) { _scrollY = old; _scrollX = Math.Clamp(_scrollX - e.Delta.Y * 60, 0, _hbar.Maximum); _hbar.Value = _scrollX; }
            _vbar.Value = _scrollY;
            PositionEditor(); InvalidateVisual();
            if (old != _scrollY) e.Handled = true;
        }
        else if (_hbar.IsVisible && (e.KeyModifiers & KeyModifiers.Shift) != 0)
        {
            _scrollX = Math.Clamp(_scrollX - e.Delta.Y * 60, 0, _hbar.Maximum); _hbar.Value = _scrollX; InvalidateVisual(); e.Handled = true;
        }
        base.OnPointerWheelChanged(e);
    }

    private bool InSelection(int r, int c) =>
        r >= Math.Min(_ar, _anR) && r <= Math.Max(_ar, _anR) && c >= Math.Min(_ac, _anC) && c <= Math.Max(_ac, _anC);

    // ------------------------------------------------------------ Tastatur
    private async void OnPreviewKeyDown(object? sender, KeyEventArgs e)
    {
        if (!_editing) return;
        bool shift = (e.KeyModifiers & KeyModifiers.Shift) != 0;
        bool alt = (e.KeyModifiers & KeyModifiers.Alt) != 0;
        bool ctrl = (e.KeyModifiers & KeyModifiers.Control) != 0;
        var col = _vis[_ec];
        switch (e.Key)
        {
            case Key.Escape:
                e.Handled = true;
                if (_popup.IsOpen) { _popup.IsOpen = false; return; }
                CancelEdit();
                return;
            case Key.Enter when (alt || (shift && col.Wrap)) && col.Wrap:
                {
                    e.Handled = true;
                    var ci = _editor.CaretIndex;
                    _editor.Text = (_editor.Text ?? "").Insert(ci, "\n");
                    _editor.CaretIndex = ci + 1;
                    return;
                }
            case Key.Enter:
                e.Handled = true;
                if (_popup.IsOpen && _popupList.SelectedItem is string s) ApplyOption(s);
                await CommitEdit(shift ? -1 : 1, 0);
                return;
            case Key.Tab:
                e.Handled = true;
                if (_popup.IsOpen && _popupList.SelectedItem is string s2) ApplyOption(s2);
                await CommitEdit(0, shift ? -1 : 1, wrapRows: true);
                return;
            case Key.Down when alt || (e.Key == Key.F4):
                e.Handled = true; UpdatePopup(true); return;
            case Key.F4:
                e.Handled = true; UpdatePopup(true); return;
            case Key.Down when _popup.IsOpen:
                e.Handled = true; MovePopup(1); return;
            case Key.Up when _popup.IsOpen:
                e.Handled = true; MovePopup(-1); return;
            case Key.PageDown when _popup.IsOpen:
                e.Handled = true; MovePopup(8); return;
            case Key.PageUp when _popup.IsOpen:
                e.Handled = true; MovePopup(-8); return;
            case Key.Down when !col.Wrap:
                e.Handled = true; await CommitEdit(1, 0); return;
            case Key.Up when !col.Wrap:
                e.Handled = true; await CommitEdit(-1, 0); return;
            case Key.Z when ctrl && (_editor.Text ?? "") == _editOriginal:
                e.Handled = true; CancelEdit(); await UndoManager.Undo(); return;
        }
    }

    protected override async void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (_editing || e.Handled) return;
        bool shift = (e.KeyModifiers & KeyModifiers.Shift) != 0;
        bool ctrl = (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0;
        if (_ar < 0 && RowCount > 0) { _ar = _anR = 0; _ac = _anC = 0; }
        if (_ar < 0) return;
        switch (e.Key)
        {
            case Key.Up: Move(-1, 0, shift); break;
            case Key.Down when (e.KeyModifiers & KeyModifiers.Alt) != 0: StartEdit(null, true, openList: true); break;
            case Key.Down: Move(1, 0, shift); break;
            case Key.Left: Move(0, -1, shift); break;
            case Key.Right: Move(0, 1, shift); break;
            case Key.PageDown: Move(Math.Max(1, (int)(Bounds.Height / RowHeight) - 2), 0, shift); break;
            case Key.PageUp: Move(-Math.Max(1, (int)(Bounds.Height / RowHeight) - 2), 0, shift); break;
            case Key.Home when ctrl: _ar = _anR = 0; _ac = _anC = 0; EnsureVisible(); break;
            case Key.End when ctrl: _ar = _anR = RowCount - 1; EnsureVisible(); break;
            case Key.Home: Move(0, -_ac, shift); break;
            case Key.End: Move(0, _vis.Count - 1 - _ac, shift); break;
            case Key.Tab: MoveTab(shift ? -1 : 1); break;
            case Key.Enter when ctrl: if (ActiveRow is { } ar) RowOpen?.Invoke(ar); break;
            case Key.Enter: if (shift) Move(-1, 0, false); else if (_ar >= _rows.Count && HasNewRow) StartEdit(null, true); else Move(1, 0, false); break;
            case Key.F2: StartEdit(null, false); break;
            case Key.F4: StartEdit(null, true, openList: true); break;
            case Key.Space when _vis[_ac].Kind == CellKind.Bool && _ar < _rows.Count: await ToggleBool(_ar, _vis[_ac]); break;
            case Key.Delete when ctrl: await RequestDeleteRows(); break;
            case Key.Delete or Key.Back: await ClearSelection(); break;
            case Key.C when ctrl: await CopySelection(); break;
            case Key.X when ctrl: await CopySelection(); await ClearSelection(); break;
            case Key.V when ctrl: await PasteClipboard(); break;
            case Key.A when ctrl: _anR = 0; _anC = 0; _ar = Math.Max(0, _rows.Count - 1); _ac = _vis.Count - 1; break;
            case Key.Z when ctrl: await UndoManager.Undo(); break;
            case Key.Y when ctrl: await UndoManager.Redo(); break;
            default: return;
        }
        e.Handled = true;
        SelectionChanged?.Invoke();
        InvalidateVisual();
    }

    protected override void OnTextInput(TextInputEventArgs e)
    {
        base.OnTextInput(e);
        if (_editing || string.IsNullOrEmpty(e.Text) || e.Text.Any(char.IsControl)) return;
        if (_ar < 0 || _ac < 0) return;
        if (_vis[_ac].Kind == CellKind.Bool) return;
        StartEdit(e.Text, false);
        e.Handled = true;
    }

    protected override void OnGotFocus(GotFocusEventArgs e) { base.OnGotFocus(e); InvalidateVisual(); }
    protected override void OnLostFocus(Avalonia.Interactivity.RoutedEventArgs e) { base.OnLostFocus(e); InvalidateVisual(); }

    private void Move(int dr, int dc, bool extend)
    {
        if (RowCount == 0 || _vis.Count == 0) return;
        _ar = Math.Clamp(_ar + dr, 0, RowCount - 1);
        _ac = Math.Clamp(_ac + dc, 0, _vis.Count - 1);
        // verbundene Zellen überspringen
        if (dr != 0 && _vis[_ac].MergeKey is { } mk && _ar < _rows.Count && mk(_rows[_ar]) is { } k)
        {
            if (dr > 0) { while (_ar + 1 < _rows.Count && mk(_rows[_ar + 1]) == k) _ar++; }
            while (_ar > 0 && mk(_rows[_ar - 1]) == k && dr < 0) _ar--;
        }
        if (!extend) { _anR = _ar; _anC = _ac; }
        EnsureVisible();
    }

    private void MoveTab(int dir)
    {
        if (_vis.Count == 0) return;
        int c = _ac + dir, r = _ar;
        while (true)
        {
            if (c >= _vis.Count) { c = 0; r++; }
            if (c < 0) { c = _vis.Count - 1; r--; }
            if (r < 0 || r >= RowCount) return;
            var col = _vis[c];
            bool editable = r >= _rows.Count ? col.Set != null && col.Kind is not (CellKind.ReadOnly or CellKind.Action) : col.IsEditable(_rows[r]);
            if (editable) break;
            c += dir;
        }
        _ar = _anR = r; _ac = _anC = c;
        EnsureVisible();
    }

    private void EnsureVisible()
    {
        if (_ar < 0 || _ar >= _rowH.Length) return;
        if (AutoHeight)
        {
            var rc = CellRect(_ar, Math.Max(0, _ac));
            this.BringIntoView(new Rect(0, rc.Y - 4, Bounds.Width, rc.Height + 8));
        }
        else
        {
            double viewH = Bounds.Height - HH - (_hbar.IsVisible ? 12 : 0);
            if (_rowY[_ar] < _scrollY) _scrollY = _rowY[_ar];
            else if (_rowY[_ar] + _rowH[_ar] > _scrollY + viewH) _scrollY = _rowY[_ar] + _rowH[_ar] - viewH;
            _scrollY = Math.Clamp(_scrollY, 0, Math.Max(0, _contentH - viewH));
            _vbar.Value = _scrollY;
        }
        if (_ac >= 0 && _ac < _colX.Length)
        {
            double viewW = Bounds.Width - (_vbar.IsVisible ? 12 : 0);
            if (_colX[_ac] < _scrollX) _scrollX = _colX[_ac];
            else if (_colX[_ac] + _colW[_ac] > _scrollX + viewW) _scrollX = _colX[_ac] + _colW[_ac] - viewW;
            _scrollX = Math.Clamp(_scrollX, 0, Math.Max(0, _contentW - viewW));
            _hbar.Value = _scrollX;
        }
        InvalidateVisual();
    }

    // ------------------------------------------------------------ Bearbeiten
    public void StartEdit(string? initial, bool selectAll, bool openList = false)
    {
        if (_ar < 0 || _ac < 0 || _ar >= RowCount) return;
        var col = _vis[_ac];
        bool isNew = _ar >= _rows.Count;
        if (isNew ? (col.Set == null || col.Kind is CellKind.ReadOnly or CellKind.Action) : !col.IsEditable(_rows[_ar]))
        {
            if (!isNew && initial != null && col.Set == null) Toasts.Show("Dieses Feld ist schreibgeschützt bzw. wird automatisch berechnet.", "info", 2500);
            else if (!isNew && col.Set != null) Toasts.Show("Keine Bearbeitungsberechtigung für dieses Feld.", "warn", 3000);
            return;
        }
        if (col.Kind == CellKind.Bool && !isNew) { _ = ToggleBool(_ar, col); return; }
        _editing = true; _er = _ar; _ec = _ac;
        _anR = _ar; _anC = _ac;
        _editOriginal = isNew ? "" : col.Get(_rows[_ar]) ?? "";
        _editor.AcceptsReturn = col.Wrap;
        _editor.TextWrapping = col.Wrap ? TextWrapping.Wrap : TextWrapping.NoWrap;
        _editor.FontSize = FontSize * Look.FontScale;
        _editor.FontWeight = col.Bold ? FontWeight.SemiBold : FontWeight.Normal;
        _editor.Text = initial ?? _editOriginal;
        _editor.IsVisible = true;
        EnsureVisible();
        PositionEditor();
        _editor.Focus();
        if (initial != null) { _editor.CaretIndex = _editor.Text?.Length ?? 0; _editor.SelectionStart = _editor.SelectionEnd = _editor.CaretIndex; }
        else if (selectAll) _editor.SelectAll();
        else _editor.CaretIndex = _editor.Text?.Length ?? 0;
        UpdatePopup(openList);
        InvalidateVisual();
    }

    private List<string> _popupItems = new();

    private void UpdatePopup(bool forceAll)
    {
        if (!_editing) return;
        var col = _vis[_ec];
        if (col.Options == null) { _popup.IsOpen = false; return; }
        var row = _er < _rows.Count ? _rows[_er] : null;
        var all = col.Options(row);
        var text = _editor.Text ?? "";
        string token = text;
        if (col.Kind == CellKind.Multi)
        {
            int idx = text.LastIndexOfAny(col.Separators.ToCharArray());
            token = idx >= 0 ? text[(idx + 1)..] : text;
        }
        token = token.Trim();
        IEnumerable<string> items;
        if (forceAll || token.Length == 0 || (col.Kind == CellKind.Choice && text == _editOriginal))
            items = all;
        else
        {
            var f = Core.Util.Text.Fold(token);
            items = all.Where(o => Core.Util.Text.Fold(o).StartsWith(f, StringComparison.Ordinal))
                .Concat(all.Where(o => !Core.Util.Text.Fold(o).StartsWith(f, StringComparison.Ordinal) && Core.Util.Text.Fold(o).Contains(f, StringComparison.Ordinal)));
        }
        _popupItems = items.Distinct().Take(200).ToList();
        if (_popupItems.Count == 0 || (_popupItems.Count == 1 && string.Equals(_popupItems[0], token, StringComparison.OrdinalIgnoreCase) && !forceAll))
        {
            _popup.IsOpen = false; return;
        }
        if (!forceAll && col.Kind != CellKind.Choice && token.Length == 0) { _popup.IsOpen = false; return; }
        _popupList.ItemsSource = _popupItems;
        var cur = col.Kind == CellKind.Multi ? token : text;
        var sel = _popupItems.FindIndex(i => string.Equals(i, cur, StringComparison.OrdinalIgnoreCase));
        _popupList.SelectedIndex = sel >= 0 ? sel : token.Length > 0 ? 0 : -1;
        _popupList.MinWidth = Math.Max(160, _colW[_ec]);
        _popup.IsOpen = true;
        if (_popupList.SelectedItem != null) _popupList.ScrollIntoView(_popupList.SelectedItem);
    }

    private void MovePopup(int d)
    {
        if (_popupItems.Count == 0) return;
        var i = Math.Clamp(_popupList.SelectedIndex + d, 0, _popupItems.Count - 1);
        _popupList.SelectedIndex = i;
        _popupList.ScrollIntoView(_popupItems[i]);
    }

    private void ApplyOption(string s)
    {
        var col = _vis[_ec];
        if (col.Kind == CellKind.Multi)
        {
            var text = _editor.Text ?? "";
            int idx = text.LastIndexOfAny(col.Separators.ToCharArray());
            var prefix = idx >= 0 ? text[..(idx + 1)] : "";
            if (prefix.Length > 0 && !prefix.EndsWith(' ')) prefix += " ";
            _editor.Text = prefix + s;
        }
        else _editor.Text = s;
        _editor.CaretIndex = _editor.Text?.Length ?? 0;
        _popup.IsOpen = false;
    }

    public void CancelEdit()
    {
        if (!_editing) return;
        _editing = false;
        _popup.IsOpen = false;
        _editor.IsVisible = false;
        Focus();
        InvalidateVisual();
    }

    /// <summary>Übernimmt die Eingabe (automatische Speicherung) und bewegt die aktive Zelle.</summary>
    public async Task<bool> CommitEdit(int dr, int dc, bool wrapRows = false, bool keepFocus = true)
    {
        if (!_editing || _committing) return true;
        _committing = true;
        try
        {
            var col = _vis[_ec];
            var text = (_editor.Text ?? "").Trim();
            if (col.Wrap) text = (_editor.Text ?? "").Replace("\r\n", "\n").Trim();
            bool isNew = _er >= _rows.Count;
            int r = _er, c = _ec;
            _editing = false;
            _popup.IsOpen = false;
            _editor.IsVisible = false;
            if (keepFocus) Focus();
            if (col.OptionsOnly && text.Length > 0 && col.Options != null)
            {
                var opts = col.Options(isNew ? null : _rows[r]);
                var match = opts.FirstOrDefault(o => string.Equals(o, text, StringComparison.OrdinalIgnoreCase))
                            ?? opts.FirstOrDefault(o => Core.Util.Text.Fold(o).StartsWith(Core.Util.Text.Fold(text), StringComparison.Ordinal));
                if (match == null)
                {
                    Toasts.Show($"„{text}“ ist kein gültiger Eintrag für {col.Header}. Bitte aus der Liste wählen (Alt+↓).", "warn");
                    _ar = r; _ac = c; InvalidateVisual();
                    return false;
                }
                text = match;
            }
            if (isNew)
            {
                if (text.Length == 0) { InvalidateVisual(); return true; }
                var created = await NewRow!(col.Key, text);
                if (created != null)
                {
                    var key = RowKey(created);
                    _focusKeyAfterReload = key;
                    _focusColAfterReload = c;
                    if (!_rows.Any(x => Equals(RowKey(x), key))) { _source.Add(created); ApplySort(); InvalidateMeasure(); }
                    var ni = _rows.FindIndex(x => Equals(RowKey(x), key));
                    if (ni >= 0)
                    {
                        _ar = _anR = ni;
                        _ac = _anC = c;
                        if (dc != 0) MoveTab(dc);
                        else if (dr > 0) { /* in derselben Zeile bleiben, um weitere Angaben einzugeben */ MoveTab(1); }
                    }
                    UndoManager.Push(new UndoEntry($"Neuanlage ({col.Header})", null, null));
                }
                InvalidateVisual();
                return created != null;
            }
            var row = _rows[r];
            var old = col.Get(row) ?? "";
            if (text != old.Trim() && !(text.Length == 0 && old.Length == 0))
            {
                var key = (RowKey(row), col.Key);
                _pending[key] = text;
                InvalidateVisual();
                Advance(dr, dc, wrapRows);
                bool ok;
                try { ok = await col.Set!(row, text); }
                catch (Exception ex) { Ui.HandleError(ex, false); ok = false; }
                _pending.Remove(key);
                if (ok)
                {
                    var rk = RowKey(row);
                    var setter = col.Set!;
                    var grid = this;
                    UndoManager.Push(new UndoEntry($"{col.Header}: „{Short(old)}“ → „{Short(text)}“",
                        async () => grid.FindRow(rk) is { } rr ? await setter(rr, old) : await setter(row, old),
                        async () => grid.FindRow(rk) is { } rr ? await setter(rr, text) : await setter(row, text)));
                }
                _ftCache.Clear();
                InvalidateMeasure(); InvalidateVisual();
                return ok;
            }
            Advance(dr, dc, wrapRows);
            InvalidateVisual();
            return true;
        }
        finally { _committing = false; }
    }

    private static string Short(string s) => s.Length > 30 ? s[..28] + "…" : s;

    public object? FindRow(object key) => _rows.FirstOrDefault(r => Equals(RowKey(r), key)) ?? _source.FirstOrDefault(r => Equals(RowKey(r), key));

    private void Advance(int dr, int dc, bool wrapRows)
    {
        if (dc != 0) { if (wrapRows) MoveTab(dc); else Move(0, dc, false); }
        else if (dr != 0) Move(dr, 0, false);
        SelectionChanged?.Invoke();
    }

    private async Task ToggleBool(int r, SheetColumn col)
    {
        var row = _rows[r];
        var v = col.Get(row);
        var on = v is "1" or "ja" or "Ja" or "true";
        var nv = on ? "nein" : "ja";
        var key = (RowKey(row), col.Key);
        _pending[key] = nv; InvalidateVisual();
        bool ok = await col.Set!(row, nv);
        _pending.Remove(key);
        if (ok)
        {
            var rk = RowKey(row); var s = col.Set!; var grid = this;
            UndoManager.Push(new UndoEntry($"{col.Header}", async () => await s(grid.FindRow(rk) ?? row, on ? "ja" : "nein"), async () => await s(grid.FindRow(rk) ?? row, nv)));
        }
        InvalidateVisual();
    }

    // ------------------------------------------------------------ Zwischenablage
    private (int r1, int r2, int c1, int c2) Sel()
    {
        int r1 = Math.Min(_ar, _anR), r2 = Math.Max(_ar, _anR), c1 = Math.Min(_ac, _anC), c2 = Math.Max(_ac, _anC);
        return (Math.Max(0, r1), Math.Min(r2, _rows.Count - 1), Math.Max(0, c1), Math.Min(c2, _vis.Count - 1));
    }

    public async Task CopySelection()
    {
        if (_ar < 0 || _rows.Count == 0) return;
        var (r1, r2, c1, c2) = Sel();
        var sb = new System.Text.StringBuilder();
        for (int r = r1; r <= r2; r++)
        {
            for (int c = c1; c <= c2; c++)
            {
                if (c > c1) sb.Append('\t');
                var t = _vis[c].Kind == CellKind.Action ? "" : _vis[c].Get(_rows[r]) ?? "";
                if (t.Contains('\n') || t.Contains('\t') || t.Contains('"')) t = "\"" + t.Replace("\"", "\"\"") + "\"";
                sb.Append(t);
            }
            if (r < r2) sb.Append("\r\n");
        }
        var cb = TopLevel.GetTopLevel(this)?.Clipboard;
        if (cb != null) await cb.SetTextAsync(sb.ToString());
        var n = (r2 - r1 + 1) * (c2 - c1 + 1);
        Toasts.Show(n == 1 ? "Zelle kopiert." : $"{n} Zellen kopiert.", "info", 1500);
    }

    public static List<List<string>> ParseTsv(string text)
    {
        var rows = new List<List<string>>();
        var cur = new List<string>();
        var sb = new System.Text.StringBuilder();
        bool q = false;
        for (int i = 0; i < text.Length; i++)
        {
            char ch = text[i];
            if (q)
            {
                if (ch == '"' && i + 1 < text.Length && text[i + 1] == '"') { sb.Append('"'); i++; }
                else if (ch == '"') q = false;
                else sb.Append(ch);
            }
            else if (ch == '"' && sb.Length == 0) q = true;
            else if (ch == '\t') { cur.Add(sb.ToString()); sb.Clear(); }
            else if (ch == '\r') { }
            else if (ch == '\n') { cur.Add(sb.ToString()); sb.Clear(); rows.Add(cur); cur = new List<string>(); }
            else sb.Append(ch);
        }
        if (sb.Length > 0 || cur.Count > 0) { cur.Add(sb.ToString()); rows.Add(cur); }
        return rows;
    }

    public async Task PasteClipboard()
    {
        var cb = TopLevel.GetTopLevel(this)?.Clipboard;
        if (cb == null || _ar < 0) return;
        var text = await cb.TryGetTextAsync();
        if (string.IsNullOrEmpty(text)) return;
        var data = ParseTsv(text.TrimEnd('\r', '\n'));
        if (data.Count == 0) return;
        // eine Zelle kopiert und mehrere markiert: in alle markierten Zellen einfügen
        if (data.Count == 1 && data[0].Count == 1 && (_ar != _anR || _ac != _anC))
        {
            var (r1, r2, c1, c2) = Sel();
            var fill = new List<List<string>>();
            for (int r = r1; r <= r2; r++) fill.Add(Enumerable.Repeat(data[0][0], c2 - c1 + 1).ToList());
            data = fill; _ar = r1; _ac = c1;
        }
        int startR = Math.Min(_ar, _anR), startC = Math.Min(_ac, _anC);
        int changed = 0, failed = 0, created = 0;
        if (data.Count * data.Max(d => d.Count) > 20 && !await Dialogs.Confirm("Einfügen", $"{data.Count} Zeile(n) × {data.Max(d => d.Count)} Spalte(n) einfügen? Vorhandene Inhalte im Zielbereich werden überschrieben.", "Einfügen")) return;
        for (int i = 0; i < data.Count; i++)
        {
            int r = startR + i;
            object? row = r < _rows.Count ? _rows[r] : null;
            var line = data[i];
            int j0 = 0;
            if (row == null)
            {
                if (!HasNewRow) break;
                // erste nicht leere Zelle legt den Datensatz an
                while (j0 < line.Count && (string.IsNullOrWhiteSpace(line[j0]) || startC + j0 >= _vis.Count || _vis[startC + j0].Set == null)) j0++;
                if (j0 >= line.Count) continue;
                row = await NewRow!(_vis[startC + j0].Key, line[j0].Trim());
                if (row == null) { failed++; continue; }
                created++;
                _source.Add(row); ApplySort();
                j0++;
            }
            for (int j = j0; j < line.Count; j++)
            {
                int c = startC + j;
                if (c >= _vis.Count) break;
                var col = _vis[c];
                if (!col.IsEditable(row)) continue;
                var v = line[j].Trim();
                if ((col.Get(row) ?? "") == v) continue;
                if (await col.Set!(row, v)) changed++; else failed++;
            }
        }
        InvalidateMeasure(); InvalidateVisual();
        Toasts.Show($"Eingefügt: {changed} Zelle(n){(created > 0 ? $", {created} neue Zeile(n)" : "")}{(failed > 0 ? $" – {failed} nicht übernommen" : "")}.", failed > 0 ? "warn" : "ok");
    }

    public async Task ClearSelection()
    {
        if (_ar < 0 || _rows.Count == 0) return;
        var (r1, r2, c1, c2) = Sel();
        var targets = new List<(object row, SheetColumn col)>();
        for (int r = r1; r <= r2; r++)
            for (int c = c1; c <= c2; c++)
                if (_vis[c].IsEditable(_rows[r]) && !string.IsNullOrEmpty(_vis[c].Get(_rows[r]))) targets.Add((_rows[r], _vis[c]));
        if (targets.Count == 0) return;
        if (targets.Count > 1 && !await Dialogs.Confirm("Inhalte löschen", $"{targets.Count} Zellinhalte löschen? (Rückgängig mit Strg+Z möglich)", "Löschen", true)) return;
        if (targets.Count == 1 && targets[0].col.Kind is CellKind.Choice && targets[0].col.Key is "status") { /* Status leeren ist erlaubt */ }
        foreach (var (row, col) in targets)
        {
            var old = col.Get(row) ?? "";
            if (await col.Set!(row, ""))
            {
                var rk = RowKey(row); var s = col.Set!; var grid = this;
                UndoManager.Push(new UndoEntry($"{col.Header} geleert", async () => await s(grid.FindRow(rk) ?? row, old), async () => await s(grid.FindRow(rk) ?? row, "")));
            }
        }
        InvalidateVisual();
    }

    public async Task RequestDeleteRows()
    {
        if (DeleteRows == null) return;
        var rows = SelectedRows();
        if (rows.Count == 0) return;
        await DeleteRows(rows);
    }

    // ------------------------------------------------------------ Menüs
    private void ShowContextMenu(int r, int c)
    {
        var rows = SelectedRows();
        var req = new ContextMenuRequest { Row = r < _rows.Count ? _rows[r] : null, Column = c >= 0 ? _vis[c] : null, SelectedRows = rows };
        if (req.Row != null && RowOpen != null) req.Add("Öffnen / Details", Icons.TextBoxOutline, () => RowOpen(req.Row));
        BuildContextMenu?.Invoke(req);
        req.Separator();
        if (req.Row != null && req.Column is { } col && col.IsEditable(req.Row)) req.Add("Bearbeiten (F2)", Icons.Pencil, () => StartEdit(null, false));
        req.Add("Kopieren (Strg+C)", Icons.ContentCopy, () => _ = CopySelection(), _rows.Count > 0);
        req.Add("Einfügen (Strg+V)", Icons.ContentPaste, () => _ = PasteClipboard());
        req.Add("Zellinhalt löschen (Entf)", Icons.Close, () => _ = ClearSelection(), req.Row != null);
        if (DeleteRows != null && rows.Count > 0) { req.Separator(); req.Add(DeleteRowsLabel + " (Strg+Entf)", Icons.Delete, () => _ = RequestDeleteRows()); }
        req.Separator();
        req.Add(UndoManager.CanUndo ? "Rückgängig: " + UndoManager.UndoLabel : "Rückgängig", Icons.Undo, () => _ = UndoManager.Undo(), UndoManager.CanUndo);
        req.Add("Wiederholen", Icons.Redo, () => _ = UndoManager.Redo(), UndoManager.CanRedo);
        var menu = new ContextMenu { ItemsSource = req.Items, Placement = PlacementMode.Pointer };
        menu.Open(this);
    }

    private void ShowColumnMenu()
    {
        var items = new List<Control>();
        var head = new MenuItem { Header = "Sichtbare Spalten", IsEnabled = false };
        items.Add(head);
        foreach (var c in Columns.Where(c => c.CanHide && c.Kind != CellKind.Action))
        {
            var col = c;
            var mi = new MenuItem { Header = c.Header.Length > 0 ? c.Header : c.Key, Icon = c.Visible ? new PathIcon { Data = Look.Geo(Icons.Check), Width = 14, Height = 14 } : null };
            mi.Click += (_, _) =>
            {
                col.Visible = !col.Visible;
                if (GridId.Length > 0) Prefs.Set($"grid.{GridId}.v.{col.Key}", col.Visible ? "1" : "0");
                InvalidateMeasure(); InvalidateVisual();
            };
            items.Add(mi);
        }
        items.Add(new Avalonia.Controls.Separator());
        var reset = new MenuItem { Header = "Spaltenbreiten zurücksetzen" };
        reset.Click += (_, _) =>
        {
            foreach (var c in Columns) Prefs.Set($"grid.{GridId}.w.{c.Key}", null);
            Toasts.Show("Spaltenbreiten werden beim nächsten Öffnen des Moduls zurückgesetzt.", "info");
        };
        items.Add(reset);
        if (_sortCol != null)
        {
            var ns = new MenuItem { Header = "Sortierung aufheben (chronologisch)" };
            ns.Click += (_, _) => { _sortCol = null; ApplySort(); InvalidateMeasure(); InvalidateVisual(); };
            items.Add(ns);
        }
        new ContextMenu { ItemsSource = items, Placement = PlacementMode.Pointer }.Open(this);
    }

    // ------------------------------------------------------------ Drag & Drop
    private async void StartDrag(PointerEventArgs e)
    {
        if (DragFormat == null || DragPayload == null) return;
        var rows = SelectedRows();
        if (rows.Count == 0) return;
        var data = new DataTransfer();
        data.Add(DataTransferItem.Create(Fmt(DragFormat), DragPayload(rows)));
        try { await DragDrop.DoDragDropAsync(e, data, DragDropEffects.Move | DragDropEffects.Copy); }
        catch (Exception ex) { ErrorLog.Write("Drag&Drop", ex); }
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, DataFormat<string>> _formats = new();
    /// <summary>Anwendungsinternes Datenformat für Ziehen und Ablegen (Bezeichner nur aus Buchstaben, Ziffern, Punkt und Bindestrich).</summary>
    public static DataFormat<string> Fmt(string name) => _formats.GetOrAdd(name, n =>
        DataFormat.CreateStringApplicationFormat(System.Text.RegularExpressions.Regex.Replace(n, "[^A-Za-z0-9.-]", "-")));

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        if (DragFormat != null && DropPayload != null && e.DataTransfer.Contains(Fmt(DragFormat)))
        {
            e.DragEffects = (e.KeyModifiers & KeyModifiers.Control) != 0 ? DragDropEffects.Copy : DragDropEffects.Move;
            var h = Hit(e.GetPosition(this));
            if (h.r != _hoverRow) { _hoverRow = h.r; InvalidateVisual(); }
        }
        else e.DragEffects = DragDropEffects.None;
        e.Handled = true;
    }

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        if (DragFormat == null || DropPayload == null || !e.DataTransfer.Contains(Fmt(DragFormat))) return;
        var payload = e.DataTransfer.TryGetValue(Fmt(DragFormat));
        if (payload == null) return;
        var h = Hit(e.GetPosition(this));
        var target = h.r >= 0 && h.r < _rows.Count ? _rows[h.r] : null;
        e.Handled = true;
        await DropPayload(payload, target, (e.KeyModifiers & KeyModifiers.Control) != 0);
    }
}

// ================================================================ Rückgängig/Wiederholen

public sealed record UndoEntry(string Label, Func<Task<bool>>? Undo, Func<Task<bool>>? Redo);

/// <summary>Anwendungsweite Rückgängig-Funktion für Zellbearbeitungen (Strg+Z / Strg+Y).</summary>
public static class UndoManager
{
    private static readonly List<UndoEntry> UndoStack = new();
    private static readonly List<UndoEntry> RedoStack = new();
    public static bool CanUndo => UndoStack.Count > 0 && UndoStack[^1].Undo != null;
    public static bool CanRedo => RedoStack.Count > 0;
    public static string UndoLabel => UndoStack.Count > 0 ? UndoStack[^1].Label : "";

    public static void Push(UndoEntry e)
    {
        UndoStack.Add(e);
        if (UndoStack.Count > 200) UndoStack.RemoveAt(0);
        RedoStack.Clear();
    }

    public static async Task Undo()
    {
        if (UndoStack.Count == 0) { Toasts.Show("Nichts rückgängig zu machen.", "info", 1500); return; }
        var e = UndoStack[^1];
        if (e.Undo == null) { Toasts.Show($"„{e.Label}“ kann nicht automatisch rückgängig gemacht werden (bitte Eintrag ggf. löschen).", "info"); UndoStack.RemoveAt(UndoStack.Count - 1); return; }
        UndoStack.RemoveAt(UndoStack.Count - 1);
        if (await e.Undo()) { RedoStack.Add(e); Toasts.Show("Rückgängig: " + e.Label, "info", 2000); }
    }

    public static async Task Redo()
    {
        if (RedoStack.Count == 0) return;
        var e = RedoStack[^1];
        RedoStack.RemoveAt(RedoStack.Count - 1);
        if (e.Redo != null && await e.Redo()) { UndoStack.Add(e); Toasts.Show("Wiederholt: " + e.Label, "info", 2000); }
    }

    public static void Clear() { UndoStack.Clear(); RedoStack.Clear(); }
}
