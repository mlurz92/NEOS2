using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using NEOS.App.Shell;
using NEOS.App.UI;
using NEOS.Core.Models;
using NEOS.Core.Util;

namespace NEOS.App.Modules;

/// <summary>Interventionen: Reiter Anstehend (geplant/bestätigt/offen/verschoben)/Läuft/Erledigt/Alle mit Anzahl, Zeitraum, Filter, Tabelle mit Stationsbalken, Statusübersicht und nächste Interventionen.</summary>
public sealed class InterventionsModule : ModuleView, IDateNavigable
{
    public override string Key => "interventions";
    public override string Title => "Interventionen";
    readonly PlanFilter _f = new() { Mode = "week" };
    DateOnly _from, _to;
    string _tab = "planned";
    SheetGrid _grid = null!;
    readonly Dictionary<string, (Button b, TextBlock t)> _tabs = new();
    Button _rangeBtn = null!;
    TextBlock _rangeText = null!;
    StackPanel _statusBars = null!;
    TextBlock _statusTotal = null!;
    StackPanel _next = null!;
    TextBlock _summaryTitle = null!;
    List<Appointment> _all = new();
    readonly Dictionary<string, (ComboBox box, List<long?> ids)> _filters = new();
    TextBox _search = null!;

    static readonly string[] Order = { "date", "time", "patient", "birth", "caseno", "station", "label", "itn", "responsible", "staff", "workarea", "status", "duration", "duration_actual", "urgency", "anesthesia", "anesthesia_actual", "consent", "participants", "devices", "diagnosis", "indication", "material_need", "specifics", "notes", "more" };

    protected override void Build()
    {
        _from = DateUtil.MondayOf(DateUtil.Today);
        _to = _from.AddDays(6);
        if (Prefs.Get("int.tab") is { } t) _tab = t;

        // Kopfzeile der Karte: Titel + Reiter + Neue Intervention
        var tabs = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 0 };
        foreach (var (k, l) in new[] { ("planned", "Anstehend"), ("running", "Läuft"), ("done", "Erledigt"), ("all", "Alle") })
        {
            var tb = new TextBlock { Text = l, FontSize = 13, FontWeight = FontWeight.SemiBold };
            var b = new Button { Content = tb, MinWidth = 104, HorizontalContentAlignment = HorizontalAlignment.Center };
            b.Classes.Add("tab");
            var key = k;
            b.Click += (_, _) => { _tab = key; Prefs.Set("int.tab", key); ApplyTab(); };
            _tabs[k] = (b, tb);
            tabs.Children.Add(b);
        }
        var newBtn = Look.Btn("Neue Intervention", Icons.Plus, "header", () => _ = NewIntervention());
        newBtn.IsVisible = Planning.CanPlan;
        var tools = Look.H(8, Look.IconBtn(Icons.Printer, "Drucken (Strg+P)", OnPrint, "onblue"), Look.IconBtn(Icons.FileExcel, "Exportieren", () => _ = Exporter.ExportGrid(_grid, "Interventionen", $"Interventionen {RangeLabel}", true), "onblue"), newBtn);

        // Filterzeile
        _rangeText = new TextBlock { FontSize = 13, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        _rangeBtn = new Button { Content = Look.H(10, _rangeText, Look.Icon(Icons.CalendarMonth, 16, Look.BlueBrush)), Padding = new Thickness(12, 5) };
        _rangeBtn.Classes.Add("neos"); _rangeBtn.Classes.Add("secondary");
        _rangeBtn.Click += async (_, _) => await PickRange();
        var prev = Look.IconBtn(Icons.ChevronLeft, "Vorheriger Zeitraum (Alt+←)", () => Step(-1));
        var next = Look.IconBtn(Icons.ChevronRight, "Nächster Zeitraum (Alt+→)", () => Step(1));
        var quick = new ComboBox { ItemsSource = new[] { "Diese Woche", "Nächste Woche", "Heute", "Nächste 14 Tage", "Dieser Monat", "Letzte 30 Tage", "Dieses Jahr" }, PlaceholderText = "Schnellwahl", MinWidth = 130 };
        quick.SelectionChanged += (_, _) =>
        {
            var t0 = DateUtil.Today;
            (DateOnly a, DateOnly b)? r = quick.SelectedIndex switch
            {
                0 => (DateUtil.MondayOf(t0), DateUtil.MondayOf(t0).AddDays(6)),
                1 => (DateUtil.MondayOf(t0).AddDays(7), DateUtil.MondayOf(t0).AddDays(13)),
                2 => (t0, t0),
                3 => (t0, t0.AddDays(13)),
                4 => (new DateOnly(t0.Year, t0.Month, 1), new DateOnly(t0.Year, t0.Month, DateTime.DaysInMonth(t0.Year, t0.Month))),
                5 => (t0.AddDays(-29), t0),
                6 => (new DateOnly(t0.Year, 1, 1), new DateOnly(t0.Year, 12, 31)),
                _ => null,
            };
            if (r is { } rr) { _from = rr.a; _to = rr.b; _ = Reload(); }
            quick.SelectedIndex = -1;
        };
        var filterRow = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(14, 10, 14, 6) };
        void Add(Control c, double right = 10) { c.Margin = new Thickness(0, 0, right, 6); c.VerticalAlignment = VerticalAlignment.Center; filterRow.Children.Add(c); }
        Add(Look.T("Zeitraum:", 12.5, FontWeight.SemiBold, Look.MutedBrush), 8);
        Add(_rangeBtn, 4); Add(prev, 2); Add(next, 8); Add(quick, 18);
        AddFilter(filterRow, "type", "Intervention:", () => AppState.Md.Of(Cat.InterventionType).Select(l => ((long?)l.Id, l.Name)).ToList());
        AddFilter(filterRow, "station", "Station:", () => AppState.Md.Of(Cat.Station).Select(l => ((long?)l.Id, l.Name)).ToList());
        AddFilter(filterRow, "status", "Status:", () => AppState.Md.Of(Cat.Status).Select(l => ((long?)l.Id, l.Name)).ToList());
        AddFilter(filterRow, "staff", "Arzt:", () => AppState.Md.Staff.Where(s => s.Active).OrderBy(s => s.SortOrder).ThenBy(s => s.Name).Select(s => ((long?)s.Id, s.FullName)).ToList());
        _search = Look.SearchBox("Patient / Fallnr. / Indikation …", t => { _f.Search = t; ApplyTab(); }, 230);
        Add(_search, 6);
        Add(Look.IconBtn(Icons.Close, "Filter zurücksetzen", () =>
        {
            _f.ClearFilters();
            foreach (var (_, (box, _)) in _filters) box.SelectedIndex = 0;
            _search.Text = "";
            ApplyTab();
        }));

        // Tabelle
        var cols = Planning.Columns(withDate: true, withWorkarea: true);
        cols = Order.Select(k => cols.FirstOrDefault(c => c.Key == k)).Where(c => c != null).Select(c => c!).Concat(cols.Where(c => !Order.Contains(c.Key))).ToList();
        cols.First(c => c.Key == "responsible").Visible = true;
        cols.First(c => c.Key == "responsible").Header = "Arzt"; cols.First(c => c.Key == "responsible").HeaderTip = "Verantwortlicher Arzt / Hauptinterventionalist";
        cols.First(c => c.Key == "staff").Visible = false;
        cols.First(c => c.Key == "consent").Visible = false;
        cols.First(c => c.Key == "birth").Visible = false;
        cols.First(c => c.Key == "caseno").Visible = false;
        cols.First(c => c.Key == "label").Header = "Intervention";
        cols.First(c => c.Key == "patient").Header = "Patient (geb.)";
        cols.First(c => c.Key == "patient").Display = r => ((Appointment)r).PatientShort;
        var more = cols.First(c => c.Key == "more");
        more.ActionIcon = Icons.Pencil;
        _grid = Planning.CreateGrid("int.main", cols, () => DateUtil.Iso(_from <= DateUtil.Today && DateUtil.Today <= _to ? DateUtil.Today : _from), () => null, Reload, false, "intervention");
        _grid.RowAccent = r => Planning.StationAccent((Appointment)r);
        _grid.EmptyText = "Keine Interventionen im gewählten Zeitraum / Filter";
        _grid.NewRowHint = "Neue Intervention – Datum oder Uhrzeit eintippen …";
        var gridBox = new DockPanel();
        DockPanel.SetDock(filterRow, Dock.Top); gridBox.Children.Add(filterRow);
        var gridHost = new Border { Margin = new Thickness(10, 0, 10, 10), Child = _grid };
        gridBox.Children.Add(gridHost);
        var main = Look.Card(gridBox, "Interventionen", Icons.Needle, tools, true, tabs);

        // Untere Karten
        _statusBars = new StackPanel { Spacing = 7, Margin = new Thickness(16, 6, 16, 14) };
        _statusTotal = new TextBlock { FontWeight = FontWeight.Bold, FontSize = 13.5, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(16, 10, 16, 0), Foreground = Look.TextBrush };
        _summaryTitle = new TextBlock();
        var statusCard = Look.Card(new StackPanel { Children = { _statusTotal, _statusBars } }, "Übersicht Interventionen", Icons.ChartBar, null, false);
        _next = new StackPanel { Spacing = 6, Margin = new Thickness(14, 10, 14, 14) };
        var nextCard = Look.Card(new ScrollViewer { Content = _next, MaxHeight = 260 }, "Nächste Interventionen", Icons.CalendarClock, null, false);

        var bottom = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 14, Margin = new Thickness(0, 14, 0, 0) };
        bottom.Children.Add(statusCard);
        Grid.SetColumn(nextCard, 1); bottom.Children.Add(nextCard);

        var root = new Grid { RowDefinitions = new RowDefinitions("*,Auto"), Margin = new Thickness(18, 14, 14, 10) };
        root.Children.Add(main);
        Grid.SetRow(bottom, 1); root.Children.Add(bottom);
        Content = root;
        UpdateRange();
    }

    void AddFilter(WrapPanel host, string key, string label, Func<List<(long? id, string label)>> items)
    {
        var box = new ComboBox { MinWidth = 120, MaxWidth = 210 };
        var ids = new List<long?>();
        void Fill()
        {
            var cur = ids.Count > 0 && box.SelectedIndex > 0 ? ids[box.SelectedIndex] : null;
            var l = items();
            ids.Clear(); ids.Add(null); ids.AddRange(l.Select(x => x.id));
            box.ItemsSource = new[] { "Alle" }.Concat(l.Select(x => x.label)).ToList();
            box.SelectedIndex = Math.Max(0, ids.IndexOf(cur));
        }
        Fill();
        AppState.MasterDataChanged += () => Ui.Post(Fill);
        box.SelectionChanged += (_, _) =>
        {
            var v = box.SelectedIndex > 0 && box.SelectedIndex < ids.Count ? ids[box.SelectedIndex] : null;
            switch (key) { case "type": _f.TypeId = v; break; case "station": _f.StationId = v; break; case "status": _f.StatusId = v; break; case "staff": _f.StaffId = v; break; }
            ApplyTab();
        };
        _filters[key] = (box, ids);
        var sp = Look.H(6, Look.T(label, 12.5, FontWeight.SemiBold, Look.MutedBrush), box);
        sp.Margin = new Thickness(0, 0, 14, 6);
        host.Children.Add(sp);
    }

    string RangeLabel => _from == _to ? DateUtil.De2(_from) : $"{DateUtil.De2(_from)} – {DateUtil.De2(_to)}";

    void UpdateRange() => _rangeText.Text = RangeLabel;

    async Task PickRange()
    {
        var a = new CalendarDatePicker { SelectedDate = _from.ToDateTime(TimeOnly.MinValue), Width = 170 };
        var b = new CalendarDatePicker { SelectedDate = _to.ToDateTime(TimeOnly.MinValue), Width = 170 };
        var r = await Dialogs.Show("Zeitraum wählen", Look.H(12, Look.Labeled("Von", a), Look.Labeled("Bis", b)), new[] { ("cancel", "Abbrechen", "secondary"), ("ok", "Übernehmen", "primary") }, 420, Icons.CalendarRange);
        if (r != "ok" || a.SelectedDate is not { } da || b.SelectedDate is not { } db) return;
        var f = DateOnly.FromDateTime(da); var t = DateOnly.FromDateTime(db);
        if (t < f) (f, t) = (t, f);
        if (t.DayNumber - f.DayNumber > 3660) { Toasts.Show("Zeitraum zu groß (max. 10 Jahre).", "warn"); return; }
        _from = f; _to = t;
        await Reload();
    }

    public void Step(int dir)
    {
        int len = _to.DayNumber - _from.DayNumber + 1;
        _from = _from.AddDays(dir * len); _to = _to.AddDays(dir * len);
        _ = Reload();
    }

    static string Bucket(Appointment a)
    {
        var s = AppState.Md.L(a.StatusId);
        if (s?.Has(LookupFlags.Running) == true) return "running";
        if (s?.Has(LookupFlags.Performed) == true) return "done";
        if (s?.Has(LookupFlags.Cancelled) == true) return "cancelled";
        return "planned";
    }

    public override async Task Reload()
    {
        UpdateRange();
        var from = DateUtil.Iso(_from); var to = DateUtil.Iso(_to);
        var t0 = DateUtil.Today;
        var dataT = Ui.Load(() => AppState.Svc.GetInterventions(from, to));
        var nextT = Ui.Load(() => AppState.Svc.GetInterventions(DateUtil.Iso(t0), DateUtil.Iso(t0.AddDays(30))), true);
        var data = await dataT;
        if (data == null) return;
        _all = data;
        ApplyTab();
        UpdateNext(await nextT ?? new());
    }

    void ApplyTab()
    {
        var filtered = _all.Where(a => _f.Matches(a)).ToList();
        foreach (var (k, (b, t)) in _tabs)
        {
            int n = k == "all" ? filtered.Count : filtered.Count(a => Bucket(a) == k);
            var name = k switch { "planned" => "Anstehend", "running" => "Läuft", "done" => "Erledigt", _ => "Alle" };
            t.Text = $"{name} ({n})";
            b.Classes.Set("selected", k == _tab);
        }
        var rows = _tab == "all" ? filtered : filtered.Where(a => Bucket(a) == _tab);
        _grid.SetRows(rows.OrderBy(a => a.Date).ThenBy(a => a.Time ?? "99"));
        UpdateStatus(filtered);
    }

    void UpdateStatus(List<Appointment> list)
    {
        _statusBars.Children.Clear();
        _statusTotal.Text = $"{RangeLabel} · Gesamt: {list.Count}";
        var groups = AppState.Md.Of(Cat.Status).Select(s => (s, n: list.Count(a => a.StatusId == s.Id))).Where(x => x.n > 0 || !x.s.Has(LookupFlags.Cancelled)).ToList();
        int none = list.Count(a => a.StatusId == null);
        int max = Math.Max(1, groups.Select(g => g.n).DefaultIfEmpty(0).Max());
        foreach (var (s, n) in groups)
            _statusBars.Children.Add(StatusRow(s.Name, s.Color, n, max, () => { if (_filters.TryGetValue("status", out var f)) f.box.SelectedIndex = Math.Max(0, f.ids.IndexOf(s.Id)); _tab = "all"; ApplyTab(); }));
        if (none > 0) _statusBars.Children.Add(StatusRow("ohne Status", "#CDD3DB", none, max, null));
    }

    static Control StatusRow(string name, string? color, int n, int max, Action? click)
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("16,110,34,*"), Height = 22 };
        var sq = new Border { Width = 12, Height = 12, CornerRadius = new CornerRadius(3), Background = Look.B(Look.C(color, Look.TextMuted)), VerticalAlignment = VerticalAlignment.Center };
        g.Children.Add(sq);
        var l = Look.T(name, 13); Grid.SetColumn(l, 1); g.Children.Add(l);
        var c = Look.T(n.ToString(), 13, FontWeight.Bold); Grid.SetColumn(c, 2); g.Children.Add(c);
        var track = new Border { Background = Look.B("#E6ECF3"), CornerRadius = new CornerRadius(5), Height = 10, VerticalAlignment = VerticalAlignment.Center };
        var fill = new Border { Background = Look.B(Look.C(color, Look.TextMuted)), CornerRadius = new CornerRadius(5), Height = 10, HorizontalAlignment = HorizontalAlignment.Left };
        var barGrid = new Grid { ColumnDefinitions = new ColumnDefinitions($"{Math.Max(n, 0.001)}*,{Math.Max(max - n, 0.001)}*") };
        barGrid.Children.Add(fill);
        fill.HorizontalAlignment = HorizontalAlignment.Stretch;
        var holder = new Panel { Children = { track, barGrid }, VerticalAlignment = VerticalAlignment.Center };
        if (n == 0) fill.IsVisible = false;
        Grid.SetColumn(holder, 3); g.Children.Add(holder);
        if (click != null) { g.Cursor = new Cursor(StandardCursorType.Hand); g.Background = Brushes.Transparent; g.PointerPressed += (_, _) => click(); ToolTip.SetTip(g, $"Nur „{name}“ anzeigen"); }
        return g;
    }

    void UpdateNext(List<Appointment> list)
    {
        _next.Children.Clear();
        var now = DateTime.Now;
        var upcoming = list.Where(a => Bucket(a) is "planned" or "running")
            .Where(a => a.DateValue > DateUtil.Today || a.StartMinutes is null || a.StartMinutes >= now.Hour * 60 + now.Minute - 30 || Bucket(a) == "running")
            .OrderBy(a => a.Date).ThenBy(a => a.Time ?? "99").Take(8).ToList();
        if (upcoming.Count == 0) { _next.Children.Add(Look.T("Keine anstehenden Interventionen in den nächsten 30 Tagen.", 12.5, FontWeight.Normal, Look.MutedBrush)); return; }
        foreach (var a in upcoming)
        {
            var d = a.DateValue;
            string day = d == DateUtil.Today ? "heute" : d == DateUtil.Today.AddDays(1) ? "morgen" : $"{DateUtil.WeekdayShort(d)} {DateUtil.DeShort(d)}";
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("78,60,*") };
            var dayBox = new Border { Background = Look.B(d == DateUtil.Today ? Look.BlueLight : Color.Parse("#F3F6FA")), CornerRadius = new CornerRadius(5), Padding = new Thickness(8, 5), Margin = new Thickness(0, 0, 6, 0), Child = Look.T(day, 12.5, FontWeight.Bold, Look.BlueBrush) };
            g.Children.Add(dayBox);
            var time = Look.T(a.Time ?? "–", 13, FontWeight.Bold); time.Margin = new Thickness(6, 0); Grid.SetColumn(time, 1); g.Children.Add(time);
            var txt = new TextBlock { Text = $"{a.PatientShort}  –  {a.Label}" + (AppState.Md.L(a.WorkareaId) is { } w ? $"  –  {w.Display}" : ""), FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            if (Bucket(a) == "running") txt.Foreground = Look.B(Look.Ok);
            Grid.SetColumn(txt, 2); g.Children.Add(txt);
            var row = new Border
            {
                Child = g, BorderBrush = Look.LineStrongBrush, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7), Padding = new Thickness(4), Background = Brushes.White,
                Cursor = new Cursor(StandardCursorType.Hand),
            };
            ToolTip.SetTip(row, "Interventionsdetails öffnen");
            row.PointerPressed += (_, _) => _ = AppointmentDetail.Open(a.Id);
            _next.Children.Add(row);
        }
    }

    async Task NewIntervention()
    {
        if (!Planning.CanPlan) return;
        if (_tab is "done" or "running") { _tab = "planned"; ApplyTab(); }
        await Task.Yield();
        _grid.FocusNewRow("date");
    }

    public override void OnNew() => _ = NewIntervention();
    public override void FocusSearch() { _search.Focus(); _search.SelectAll(); }
    public override void OnPrint() => _ = Exporter.PrintGrid(_grid, $"Interventionen {RangeLabel}", _tab == "all" ? null : $"Reiter: {_tabs[_tab].t.Text}");
    public override void OnNavigateDate(DateOnly date)
    {
        _from = DateUtil.MondayOf(date); _to = _from.AddDays(6);
        if (IsBuilt) _ = Reload();
    }
}
