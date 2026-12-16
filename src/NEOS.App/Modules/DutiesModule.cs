using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using NEOS.App.Shell;
using NEOS.App.UI;
using NEOS.Core.Export;
using NEOS.Core.Models;
using NEOS.Core.Services;
using NEOS.Core.Util;

namespace NEOS.App.Modules;

/// <summary>
/// Dienstplanung: Mitarbeiter in Zeilen, Kalendertage in Spalten (Monat/Woche), Tagesliste mit Dienstzeiten.
/// Dienstlinien (z. B. 24/7-Interventionshintergrunddienst) als eigene Besetzungszeilen, Warnungen bei Doppelbelegung,
/// unbesetzten Pflichtdiensten und Diensten trotz Abwesenheit. Kopieren, Übernahme in den Wochenplan, Druck und Export.
/// </summary>
public sealed class DutiesModule : ModuleView
{
    public override string Key => "duties";
    public override string Title => "Dienstplanung";
    static INeosService Svc => AppState.Svc;
    static bool CanEdit => AppState.Can(Perm.DutyEdit);

    string _view = "month";
    DateOnly _date = DateUtil.Today;
    List<Duty> _duties = new();
    Dictionary<(long staff, DateOnly d), List<string>> _issues = new();
    Dictionary<(long type, DateOnly d), string> _lineIssues = new();

    SheetGrid _grid = null!, _dayGrid = null!, _stats = null!;
    FilterCombo _typeFilter = null!, _staffFilter = null!;
    TextBlock _period = null!, _periodSub = null!, _cardTitle = null!, _summary = null!;
    Border _issueBar = null!; TextBlock _issueText = null!;
    Border _matrixCard = null!, _dayCard = null!, _statsCard = null!;
    Action<string> _setView = null!;
    CheckBox _showLines = null!;

    // ------------------------------------------------------------ Zeilenmodelle
    abstract class RowBase { public abstract string Key { get; } }
    sealed class StaffRow : RowBase
    {
        public Staff S = null!;
        public Dictionary<DateOnly, List<Duty>> By = new();
        public override string Key => "s" + S.Id;
    }
    sealed class LineRow : RowBase
    {
        public Lookup T = null!;
        public Dictionary<DateOnly, List<Duty>> By = new();
        public override string Key => "l" + T.Id;
    }
    sealed class DayRow
    {
        public Duty? D;
        public Lookup? T;
        public Staff? S;
        public string? Issue;
        public string Key => D != null ? "d" + D.Id : "u" + T?.Id;
    }

    static List<Lookup> Types(bool includeInactive = false) => AppState.Md.Of(Cat.DutyType, includeInactive).ToList();
    static Lookup? Type(long id) => AppState.Md.L(id);
    static string? Extra(Lookup? l, string key)
    {
        if (l?.Extra == null) return null;
        foreach (var part in l.Extra.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = part.Split('=', 2);
            if (kv.Length == 2 && kv[0].Trim() == key) return kv[1].Trim();
        }
        return null;
    }
    /// <summary>Kurzbezeichnung für schmale Kalenderzellen: Kürzel, sonst die ersten Buchstaben des Nachnamens.</summary>
    static string StaffShort(Staff s) { if (s.ShortCode is { Length: > 0 and <= 3 } sc) return sc; var n = s.Name.Split(' ', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? "?"; return n.Length <= 2 ? n : n[..2]; }
    static Staff? FindStaffLoose(string token)
    {
        var s = AppState.Md.FindStaff(token);
        if (s != null) return s;
        var t = token.Trim();
        var act = AppState.Md.Staff.Where(x => x.Active).ToList();
        return act.FirstOrDefault(x => StaffShort(x).Equals(t, StringComparison.OrdinalIgnoreCase) || StaffName(x).Equals(t, StringComparison.OrdinalIgnoreCase))
            ?? (act.Where(x => x.Name.StartsWith(t, StringComparison.OrdinalIgnoreCase)).ToList() is { Count: 1 } one ? one[0] : null);
    }
    static string StaffName(Staff s) => string.Join(" ", new[] { s.Title, s.Name }.Where(x => !string.IsNullOrWhiteSpace(x)));
    static string TimeOf(Duty d)
    {
        var t = Type(d.DutyTypeId);
        var st = d.StartTime ?? Extra(t, "start"); var en = d.EndTime ?? Extra(t, "end");
        return st != null || en != null ? $"{st ?? "?"}–{en ?? "?"}" : "";
    }

    (DateOnly from, DateOnly to) Range => _view switch
    {
        "day" => (_date, _date),
        "week" => (DateUtil.MondayOf(_date), DateUtil.MondayOf(_date).AddDays(6)),
        _ => (new DateOnly(_date.Year, _date.Month, 1), new DateOnly(_date.Year, _date.Month, 1).AddMonths(1).AddDays(-1)),
    };

    // ------------------------------------------------------------ Aufbau
    protected override void Build()
    {
        _view = Prefs.Get("duty.view") is "day" or "week" or "month" ? Prefs.Get("duty.view")! : "month";

        _period = new TextBlock { FontSize = 15, FontWeight = FontWeight.Bold, Foreground = Look.NavyBrush };
        _periodSub = new TextBlock { FontSize = 12, Foreground = Look.MutedBrush };
        var periodBox = new Border
        {
            Background = Brushes.White, BorderBrush = Look.LineStrongBrush, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7), Padding = new Thickness(14, 4), MinWidth = 190,
            Child = new StackPanel { Children = { _period, _periodSub } }, Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand),
        };
        ToolTip.SetTip(periodBox, "Zeitraum über Datum wählen");
        periodBox.PointerPressed += async (_, _) =>
        {
            var d = await Dialogs.PickDate("Zeitraum wählen", _date);
            if (d != null) { _date = d.Value; await Reload(); }
        };
        var prev = Look.IconBtn(Icons.ChevronLeft, "Zurück (Alt+←)", () => Step(-1));
        var next = Look.IconBtn(Icons.ChevronRight, "Weiter (Alt+→)", () => Step(1));
        var today = Look.Btn("Heute", Icons.CalendarToday, "primary", () => { _date = DateUtil.Today; _ = Reload(); });
        var seg = Look.Segmented(new[] { ("day", "Tag"), ("week", "Woche"), ("month", "Monat") }, _view, v => { _view = v; Prefs.Set("duty.view", v); _ = Reload(); }, out _setView);

        _typeFilter = new FilterCombo("Dienstlinie", () => Types().Select(t => (t.Id, t.Name)).ToList());
        _staffFilter = new FilterCombo("Mitarbeiter", () => AppState.Md.Staff.Where(s => s.Active).OrderBy(s => s.SortOrder).ThenBy(s => s.Name).Select(s => (s.Id, StaffName(s))).ToList());
        _typeFilter.Changed += () => _ = Reload();
        _staffFilter.Changed += () => _ = Reload();
        var reset = Look.IconBtn(Icons.FilterRemove, "Filter zurücksetzen", () => { _typeFilter.Set(null); _staffFilter.Set(null); _ = Reload(); });

        var copy = Look.Btn("Kopieren …", Icons.ContentCopy, "header", () => _ = CopyDialog(), "Vorhandene Dienstpläne in einen anderen Zeitraum kopieren");
        copy.IsVisible = CanEdit;
        var toWp = Look.Btn("In Wochenplan übernehmen", Icons.CalendarSync, "header", () => _ = TransferToWeekplan(), "Dienste mit Wochenplan-Zuordnung (z. B. Hintergrunddienst) in den Wochenplan übernehmen");
        toWp.IsVisible = AppState.Can(Perm.WeekplanEdit);
        var print = Look.Btn("Drucken", Icons.Printer, "secondary", OnPrint, "Druckvorschau (Strg+P)");
        var export = Look.Btn("Export", Icons.Export, "secondary");
        export.Click += (_, _) => ExportMenu(export);

        var bar = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
        foreach (var c in new Control[] { prev, periodBox, next, today, seg, _typeFilter, _staffFilter, reset, print, export })
        {
            c.Margin = new Thickness(0, 0, c == prev ? 6 : 10, 6);
            c.VerticalAlignment = VerticalAlignment.Center;
            bar.Children.Add(c);
        }

        // Warnleiste
        _issueText = new TextBlock { FontSize = 12.5, Foreground = Look.B("#8A4B00"), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        var allIssues = Look.Btn("Alle anzeigen", null, "secondary", () => _ = ShowIssues());
        var ib = new DockPanel();
        var icon = Look.Icon(Icons.Alert, 18, Look.B(Look.Warn)); icon.Margin = new Thickness(0, 0, 10, 0);
        DockPanel.SetDock(icon, Dock.Left); ib.Children.Add(icon);
        DockPanel.SetDock(allIssues, Dock.Right); ib.Children.Add(allIssues);
        ib.Children.Add(_issueText);
        _issueBar = new Border { Background = Look.B("#FFF4E0"), BorderBrush = Look.B("#F3C77A"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 6), Margin = new Thickness(0, 0, 0, 10), IsVisible = false, Child = ib };

        // Matrix
        _grid = new SheetGrid { GridId = "duty.matrix", AutoHeight = true, ShrinkToFit = true, AllowSort = false, RowHeight = 30, HeaderHeight = 44, FontSize = 12.5, RowKey = r => ((RowBase)r).Key, EmptyText = "Keine Mitarbeiter – bitte in Einstellungen › Stammdaten › Mitarbeiter anlegen." };
        _grid.RowBackground = r => r is LineRow ? Color.Parse("#EEF4FB") : null;
        _grid.BuildContextMenu = MatrixMenu;
        _cardTitle = new TextBlock();
        _summary = new TextBlock { FontSize = 12, Foreground = Look.MutedBrush, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        _showLines = new CheckBox { Content = "Dienstlinien anzeigen", IsChecked = Prefs.Get("duty.lines") != "0", FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center };
        _showLines.IsCheckedChanged += (_, _) => { Prefs.Set("duty.lines", _showLines.IsChecked == true ? "1" : "0"); Fill(); };
        var legend = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        void FillLegend()
        {
            legend.Children.Clear();
            foreach (var t in Types())
            {
                var p = Look.Pill(t.Display, t.Color, t.TextColor, 11);
                p.Margin = new Thickness(0, 2, 4, 2);
                ToolTip.SetTip(p, t.Name + (TimeText(t) is { Length: > 0 } tt ? $"\n{tt}" : "") + (t.Has(LookupFlags.Absence) ? "\nAbwesenheit" : "") + (t.Has(LookupFlags.Exclusive) ? "\nnur eine Person pro Tag" : "") + (t.Has(LookupFlags.RequiredDaily) ? "\ntäglich zu besetzen" : ""));
                legend.Children.Add(p);
            }
        }
        FillLegend();
        AppState.MasterDataChanged += () => Ui.Post(() => { FillLegend(); _typeFilter.Refresh(); _staffFilter.Refresh(); });
        var head = new DockPanel { Margin = new Thickness(12, 8, 12, 6) };
        DockPanel.SetDock(_showLines, Dock.Right); head.Children.Add(_showLines);
        head.Children.Add(Look.V(4, _summary, legend));
        var matrixBody = new DockPanel();
        DockPanel.SetDock(head, Dock.Top); matrixBody.Children.Add(head);
        matrixBody.Children.Add(new Border { Margin = new Thickness(10, 0, 10, 10), Child = _grid });
        var headRight = Look.H(8);
        if (CanEdit) headRight.Children.Add(Look.Btn("Dienst eintragen", Icons.Plus, "header", () => _ = AddDutyDialog(null, null)));
        headRight.Children.Add(copy);
        headRight.Children.Add(toWp);
        if (AppState.Can(Perm.MasterData))
            headRight.Children.Add(Look.Btn("Diensttypen", Icons.Cog, "header", async () =>
            {
                await MainWindow.Instance!.Navigate("settings");
                MainWindow.Instance.GetModule<SettingsModule>()?.OpenSection("duties");
            }));
        _matrixCard = Look.Card(matrixBody, "Dienstplan", Icons.ClockOutline, headRight);

        // Tagesliste
        _dayGrid = new SheetGrid { GridId = "duty.day", AutoHeight = true, AllowSort = false, RowHeight = 32, FontSize = 13, RowKey = r => ((DayRow)r).Key, EmptyText = "Keine Dienste an diesem Tag" };
        _dayGrid.RowBackground = r => ((DayRow)r).D == null ? Color.Parse("#FDECEC") : null;
        _dayGrid.DeleteRows = DeleteDayRows;
        _dayGrid.DeleteRowsLabel = "Dienst(e) entfernen …";
        BuildDayColumns();
        var dayHead = Look.H(8);
        if (CanEdit) dayHead.Children.Add(Look.Btn("Dienst eintragen", Icons.Plus, "header", () => _ = AddDutyDialog(_date, null)));
        _dayCard = Look.Card(new Border { Margin = new Thickness(10), Child = _dayGrid }, "Dienste am Tag", Icons.CalendarClock, dayHead);

        // Statistik
        _stats = new SheetGrid { GridId = "duty.stats", AutoHeight = true, AllowSort = true, RowHeight = 28, FontSize = 12.5, RowKey = r => ((StaffRow)r).Key, EmptyText = "Keine Dienste im Zeitraum" };
        _statsCard = Look.Card(new Border { Margin = new Thickness(10), Child = _stats }, "Dienstanzahl pro Mitarbeiter", Icons.Sigma);
        _statsCard.Margin = new Thickness(0, 12, 0, 0);

        var stack = new StackPanel { Children = { _issueBar, _matrixCard, _dayCard, _statsCard } };
        var scroll = new ScrollViewer { Content = stack, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        var root = new DockPanel { Margin = new Thickness(18, 14, 14, 10) };
        DockPanel.SetDock(bar, Dock.Top); root.Children.Add(bar);
        root.Children.Add(scroll);
        Content = root;
        KeyDown += (_, e) =>
        {
            if (e.KeyModifiers == Avalonia.Input.KeyModifiers.Alt && e.Key is Avalonia.Input.Key.Left or Avalonia.Input.Key.Right)
            { Step(e.Key == Avalonia.Input.Key.Left ? -1 : 1); e.Handled = true; }
        };
    }

    static string TimeText(Lookup t) => Extra(t, "start") is { } s ? $"{s}–{Extra(t, "end") ?? "?"}" : "";

    void Step(int dir)
    {
        _date = _view switch { "day" => _date.AddDays(dir), "week" => _date.AddDays(7 * dir), _ => _date.AddMonths(dir) };
        _ = Reload();
    }

    public override void OnNavigateDate(DateOnly date) { _date = date; if (IsBuilt) _ = Reload(); }
    protected override bool Affects(IReadOnlyList<ChangeInfo> changes) => changes.Any(c => c.Entity is null or "duties" or "lookups" or "staff");

    // ------------------------------------------------------------ Laden
    public override async Task Reload()
    {
        _setView(_view);
        var (f, t) = Range;
        _period.Text = _view switch
        {
            "day" => $"{DateUtil.WeekdayLong(_date)}, {DateUtil.De2(_date)}",
            "week" => $"KW {DateUtil.IsoWeek(f)} / {DateUtil.IsoWeekYear(f)}",
            _ => $"{DateUtil.MonthName(_date.Month)} {_date.Year}",
        };
        _periodSub.Text = _view == "day" ? (DateUtil.Holiday(_date) is { } h ? h.name : $"KW {DateUtil.IsoWeek(_date)}") : $"{DateUtil.DeShort(f)} – {DateUtil.De2(t)}";
        // Für Wochenend-/Nachtdienste und Warnungen den Vortag mitladen
        var from = DateUtil.Iso(f.AddDays(-1)); var to = DateUtil.Iso(t);
        var list = await Ui.Load(() => Svc.GetDuties(from, to));
        if (list == null) return;
        if (Range != (f, t)) return;
        _duties = list;
        ComputeIssues();
        Fill();
    }

    void ComputeIssues()
    {
        _issues.Clear(); _lineIssues.Clear();
        var (f, t) = Range;
        var types = Types(true).ToDictionary(x => x.Id);
        var byDate = _duties.GroupBy(d => DateUtil.ParseDate(d.Date)!.Value).ToDictionary(g => g.Key, g => g.ToList());
        void Add(long staff, DateOnly d, string msg)
        {
            if (!_issues.TryGetValue((staff, d), out var l)) _issues[(staff, d)] = l = new();
            if (!l.Contains(msg)) l.Add(msg);
        }
        for (var d = f; d <= t; d = d.AddDays(1))
        {
            var day = byDate.TryGetValue(d, out var x) ? x : new List<Duty>();
            foreach (var ty in types.Values.Where(v => v.Active))
            {
                var holders = day.Where(z => z.DutyTypeId == ty.Id).ToList();
                if (ty.Has(LookupFlags.Exclusive) && holders.Count > 1)
                {
                    var names = string.Join(", ", holders.Select(h => AppState.Md.S(h.StaffId) is { } s ? StaffName(s) : "?"));
                    _lineIssues[(ty.Id, d)] = $"Doppelbelegung {ty.Display}: {names}";
                    foreach (var h in holders) Add(h.StaffId, d, $"Doppelbelegung {ty.Display} ({names})");
                }
                else if (ty.Has(LookupFlags.RequiredDaily) && holders.Count == 0)
                    _lineIssues[(ty.Id, d)] = $"{ty.Display} unbesetzt";
            }
            foreach (var g in day.GroupBy(z => z.StaffId))
            {
                var abs = g.Where(z => types.TryGetValue(z.DutyTypeId, out var ty) && ty.Has(LookupFlags.Absence)).ToList();
                var work = g.Where(z => types.TryGetValue(z.DutyTypeId, out var ty) && !ty.Has(LookupFlags.Absence)).ToList();
                if (abs.Count > 0 && work.Count > 0)
                    Add(g.Key, d, $"Dienst {string.Join("/", work.Select(w => types[w.DutyTypeId].Display))} trotz Abwesenheit ({string.Join("/", abs.Select(a => types[a.DutyTypeId].Name))})");
                // Mehrere exklusive Dienstlinien gleichzeitig (z. B. HD und Dienstarzt) – Hinweis
                var excl = work.Where(w => types[w.DutyTypeId].Has(LookupFlags.Exclusive)).ToList();
                if (excl.Count > 1) Add(g.Key, d, $"Mehrere Dienstlinien gleichzeitig: {string.Join(", ", excl.Select(w => types[w.DutyTypeId].Display))}");
            }
        }
        var n = _issues.Count + _lineIssues.Count;
        if (n == 0) { _issueBar.IsVisible = false; return; }
        var all = _lineIssues.OrderBy(k => k.Key.d).Select(k => $"{DateUtil.DeShort(k.Key.d)} {k.Value}")
            .Concat(_issues.Where(k => !k.Value.All(v => v.StartsWith("Doppelbelegung"))).OrderBy(k => k.Key.d).Select(k => $"{DateUtil.DeShort(k.Key.d)} {(AppState.Md.S(k.Key.staff) is { } s ? StaffName(s) : "")}: {string.Join("; ", k.Value.Where(v => !v.StartsWith("Doppelbelegung")))}")).ToList();
        _issueText.Text = $"{all.Count} Hinweis(e) im Zeitraum: " + string.Join(" · ", all.Take(3)) + (all.Count > 3 ? " …" : "");
        _issueBar.IsVisible = all.Count > 0;
        _issueList = all;
    }
    List<string> _issueList = new();

    async Task ShowIssues()
    {
        var tb = new SelectableTextBlock { Text = string.Join("\n", _issueList), FontSize = 12.5, TextWrapping = TextWrapping.Wrap };
        await Dialogs.Show("Hinweise zur Dienstplanung", new ScrollViewer { MaxHeight = 420, Content = tb }, new[] { ("ok", "Schließen", "primary") }, 620, Icons.Alert);
    }

    IEnumerable<Duty> Filtered(IEnumerable<Duty> d) => _typeFilter.Value is { } tf ? d.Where(x => x.DutyTypeId == tf) : d;

    void Fill()
    {
        var (f, t) = Range;
        bool day = _view == "day";
        _matrixCard.IsVisible = !day;
        _dayCard.IsVisible = day;
        _statsCard.IsVisible = _view != "day";
        var inRange = _duties.Where(d => DateUtil.ParseDate(d.Date) is { } x && x >= f && x <= t).ToList();
        var shown = Filtered(inRange).ToList();
        var types = Types(true).ToDictionary(x => x.Id);
        int work = shown.Count(d => types.TryGetValue(d.DutyTypeId, out var ty) && !ty.Has(LookupFlags.Absence));
        int abs = shown.Count - work;
        _summary.Text = $"{work} Dienste · {abs} Abwesenheitstage im Zeitraum" + (_typeFilter.Value is { } tf && types.TryGetValue(tf, out var tt) ? $" · Filter: {tt.Name}" : "");
        if (day) { FillDay(); return; }

        var staff = AppState.Md.Staff.Where(s => s.Active || inRange.Any(d => d.StaffId == s.Id)).OrderBy(s => s.SortOrder).ThenBy(s => s.Name).ToList();
        if (_staffFilter.Value is { } sf) staff = staff.Where(s => s.Id == sf).ToList();
        var rows = new List<object>();
        if (_showLines.IsChecked == true)
            foreach (var ty in Types().Where(x => x.Has(LookupFlags.Exclusive) || x.Has(LookupFlags.RequiredDaily)))
            {
                if (_typeFilter.Value is { } tf2 && tf2 != ty.Id) continue;
                var lr = new LineRow { T = ty };
                foreach (var d in inRange.Where(d => d.DutyTypeId == ty.Id)) Add(lr.By, d);
                rows.Add(lr);
            }
        foreach (var s in staff)
        {
            var sr = new StaffRow { S = s };
            foreach (var d in shown.Where(d => d.StaffId == s.Id)) Add(sr.By, d);
            if (_typeFilter.Value != null && sr.By.Count == 0) continue;
            rows.Add(sr);
        }
        BuildMatrixColumns();
        _grid.SetRows(rows);
        FillStats(staff, inRange, types);
    }

    static void Add(Dictionary<DateOnly, List<Duty>> by, Duty d)
    {
        var k = DateUtil.ParseDate(d.Date)!.Value;
        if (!by.TryGetValue(k, out var l)) by[k] = l = new();
        l.Add(d);
    }

    // ------------------------------------------------------------ Matrix (Woche/Monat)
    void BuildMatrixColumns()
    {
        var (f, t) = Range;
        bool week = _view == "week";
        _grid.Columns.Clear();
        _grid.HeaderHeight = 44;
        _grid.RowHeight = week ? 40 : 30;
        _grid.Columns.Add(new SheetColumn
        {
            Key = "staff", Header = "Mitarbeiter", Width = week ? 220 : 170, Kind = CellKind.ReadOnly, CanHide = false, Sortable = false, Bold = true,
            Get = r => r is StaffRow s ? StaffName(s.S) : r is LineRow l ? l.T.Name : "",
            Icon = r => r is LineRow ? Icons.CalendarClock : null,
            IconColor = r => r is LineRow l ? Look.C(l.T.Color, Look.Blue) : null,
            Foreground = r => r is LineRow ? Look.Blue : Look.Navy,
            Tooltip = r => r is StaffRow s ? string.Join("\n", new[] { s.S.FullName, s.S.Function, s.S.ShortCode is { } sc ? "Kürzel: " + sc : null }.Where(x => !string.IsNullOrWhiteSpace(x)))
                : r is LineRow l ? $"Dienstlinie {l.T.Name}\nEingabe: Mitarbeiterkürzel bzw. Name" : null,
        });
        var typeOptions = Types().Select(x => $"{x.Display} – {x.Name}").ToList();
        var staffOptions = AppState.Md.Staff.Where(s => s.Active).OrderBy(s => s.SortOrder).Select(StaffName).ToList();
        int i = 0;
        for (var d = f; d <= t; d = d.AddDays(1), i++)
        {
            var date = d;
            var hol = DateUtil.Holiday(date);
            bool we = DateUtil.IsWeekend(date), tod = date == DateUtil.Today;
            _grid.Columns.Add(new SheetColumn
            {
                Key = "d" + i, Header = week ? DateUtil.WeekdayLong(date) : DateUtil.WeekdayShort(date), HeaderSub = week ? DateUtil.DeShort(date) : date.Day + ".",
                HeaderTip = DateUtil.De2(date) + (hol is { } hh ? " – " + hh.name : ""),
                Width = week ? 120 : 34, MinWidth = 30, Stretch = 1, CanHide = false, Sortable = false, Align = TextAlignment.Center, HeaderAlign = TextAlignment.Center, Wrap = week,
                Kind = CellKind.Multi, Separators = ",;+",
                Options = r => r is LineRow ? staffOptions : typeOptions,
                ColumnTint = hol is { legal: true } ? Color.FromArgb(60, 240, 150, 150) : we ? Color.FromArgb(150, 225, 230, 238) : tod ? Color.FromArgb(60, 120, 175, 240) : null,
                HeaderTint = tod ? Color.Parse("#CFE3FA") : hol is { legal: true } ? Color.Parse("#F8D7D7") : we ? Color.Parse("#E4E9F0") : null,
                Get = r => CellText(r, date, false),
                Display = r => CellText(r, date, true),
                CellBackground = r => CellColor(r, date),
                Foreground = r => CellFore(r, date),
                Bold = true,
                Tooltip = r => CellTip(r, date),
                Editable = _ => CanEdit,
                Set = (r, v) => SetCell(r, date, v),
            });
        }
        _grid.Columns.Add(new SheetColumn
        {
            Key = "count", Header = "Dienste", Width = 62, Kind = CellKind.ReadOnly, CanHide = false, Sortable = false, Align = TextAlignment.Center, HeaderAlign = TextAlignment.Center, Bold = true,
            Get = r => r is StaffRow s ? s.By.Values.SelectMany(x => x).Count(x => Type(x.DutyTypeId) is { } ty && !ty.Has(LookupFlags.Absence)).ToString() : r is LineRow l ? $"{l.By.Count}/{(t.DayNumber - f.DayNumber + 1)}" : null,
            Tooltip = r => r is StaffRow s ? Breakdown(s.By.Values.SelectMany(x => x)) : r is LineRow ? "Besetzte Tage / Tage im Zeitraum" : null,
            Foreground = _ => Look.Navy,
        });
        _grid.Columns.Add(new SheetColumn
        {
            Key = "abs", Header = "Abw.", Width = 50, Kind = CellKind.ReadOnly, CanHide = true, Visible = week, Sortable = false, Align = TextAlignment.Center, HeaderAlign = TextAlignment.Center,
            HeaderTip = "Abwesenheitstage (Urlaub, Krank, Fortbildung …)",
            Get = r => r is StaffRow s ? s.By.Values.SelectMany(x => x).Count(x => Type(x.DutyTypeId)?.Has(LookupFlags.Absence) == true) is var n and > 0 ? n.ToString() : "" : null,
            Foreground = _ => Look.TextMuted,
        });
        _grid.LoadPrefs();
    }

    static string Breakdown(IEnumerable<Duty> list) => string.Join("\n", list.GroupBy(x => x.DutyTypeId).Select(g => $"{Type(g.Key)?.Name ?? "?"}: {g.Count()}"));

    static List<Duty> At(object r, DateOnly d) => (r is StaffRow s ? s.By : ((LineRow)r).By).TryGetValue(d, out var l) ? l : new List<Duty>();

    string? CellText(object r, DateOnly d, bool display)
    {
        var l = At(r, d);
        if (l.Count == 0) return r is LineRow lr && _lineIssues.ContainsKey((lr.T.Id, d)) && display ? "!" : null;
        if (r is LineRow)
            return string.Join(", ", l.Select(x => AppState.Md.S(x.StaffId) is { } st ? (display && _view != "week" ? StaffShort(st) : StaffName(st)) : "?"));
        if (!display) return string.Join(", ", l.Select(x => Type(x.DutyTypeId) is { } ty ? $"{ty.Display} – {ty.Name}" : "?"));
        if (_view == "week")
            return string.Join("\n", l.Select(x => Type(x.DutyTypeId) is { } ty ? ty.Display + (TimeOf(x) is { Length: > 0 } tm && ty.Has(LookupFlags.Absence) == false ? " " + tm : "") : "?"));
        if (l.Count == 1) return Type(l[0].DutyTypeId)?.Display ?? "?";
        // Monatsansicht (34 px): bei mehreren Einträgen nur der Hauptdienst – vollständige Liste im Tooltip, Konflikt durch rote Zellfarbe und Hinweisleiste
        var main = l.Select(x => Type(x.DutyTypeId)).OrderBy(ty => ty?.Has(LookupFlags.Absence) == true ? 1 : 0).FirstOrDefault();
        return main?.Display ?? "?";
    }

    Color? CellColor(object r, DateOnly d)
    {
        if (r is LineRow lr && _lineIssues.ContainsKey((lr.T.Id, d))) return Color.Parse("#FAD4D4");
        if (r is StaffRow sr && _issues.ContainsKey((sr.S.Id, d))) return Color.Parse("#FAD4D4");
        var l = At(r, d);
        if (l.Count == 0) return null;
        if (r is LineRow ln) return Look.Lighten(Look.C(ln.T.Color, Look.Blue), 0.55);
        return Look.C(Type(l[0].DutyTypeId)?.Color, Color.Parse("#E5E8EC"));
    }

    Color? CellFore(object r, DateOnly d)
    {
        if (r is LineRow lr && _lineIssues.ContainsKey((lr.T.Id, d))) return Look.Danger;
        if (r is StaffRow sr && _issues.ContainsKey((sr.S.Id, d))) return Look.Danger;
        var l = At(r, d);
        if (l.Count == 0 || r is LineRow) return Look.Navy;
        return Look.C(Type(l[0].DutyTypeId)?.TextColor, Look.Text);
    }

    string? CellTip(object r, DateOnly d)
    {
        var parts = new List<string> { $"{DateUtil.WeekdayLong(d)}, {DateUtil.De2(d)}" + (DateUtil.Holiday(d) is { } h ? $" ({h.name})" : "") };
        foreach (var x in At(r, d))
        {
            var ty = Type(x.DutyTypeId);
            var who = r is LineRow ? (AppState.Md.S(x.StaffId) is { } s ? StaffName(s) : "?") + " – " : "";
            parts.Add($"{who}{ty?.Name}" + (TimeOf(x) is { Length: > 0 } tm && ty?.Has(LookupFlags.Absence) != true ? $" ({tm})" : "") + (x.Notes is { Length: > 0 } n ? $"\n   {n}" : ""));
        }
        if (r is LineRow lr && _lineIssues.TryGetValue((lr.T.Id, d), out var li)) parts.Add("⚠ " + li);
        if (r is StaffRow sr && _issues.TryGetValue((sr.S.Id, d), out var iss)) parts.AddRange(iss.Select(i => "⚠ " + i));
        if (CanEdit) parts.Add(r is LineRow ? "Eingabe: Mitarbeiterkürzel" : "Eingabe: Dienstkürzel, mehrere mit Komma");
        return string.Join("\n", parts);
    }

    async Task<bool> SetCell(object r, DateOnly d, string v)
    {
        var tokens = v.Split(new[] { ',', ';', '+' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(x => x.Split(" – ")[0].Trim()).Where(x => x.Length > 0).ToList();
        var date = DateUtil.Iso(d);
        if (r is StaffRow sr)
        {
            var ids = new List<long>();
            foreach (var tk in tokens)
            {
                var ty = AppState.Md.FindByName(Cat.DutyType, tk);
                if (ty == null) { Toasts.Show($"Unbekanntes Dienstkürzel „{tk}“. Zulässig: {string.Join(", ", Types().Select(x => x.Display))}", "error"); return false; }
                ids.Add(ty.Id);
            }
            // Bei aktivem Dienstlinienfilter nur diese Linie ändern, übrige Dienste behalten
            var keep = _typeFilter.Value is { } tf ? _duties.Where(x => x.StaffId == sr.S.Id && x.Date == date && x.DutyTypeId != tf).Select(x => x.DutyTypeId) : Enumerable.Empty<long>();
            var all = ids.Concat(keep).Distinct().ToList();
            var warn = ExclusiveWarning(all, d, sr.S.Id);
            if (warn != null && !await Dialogs.Confirm("Doppelbelegung", warn + "\n\nTrotzdem eintragen?", "Eintragen")) return false;
            var ok = await Ui.Save(() => Svc.SetDuties(date, sr.S.Id, all));
            if (ok) await Reload();
            return ok;
        }
        if (r is LineRow lr)
        {
            var staffIds = new List<long>();
            foreach (var tk in tokens)
            {
                var s = FindStaffLoose(tk);
                if (s == null) { Toasts.Show($"Unbekannter oder nicht eindeutiger Mitarbeiter „{tk}“.", "error"); return false; }
                staffIds.Add(s.Id);
            }
            if (lr.T.Has(LookupFlags.Exclusive) && staffIds.Distinct().Count() > 1 &&
                !await Dialogs.Confirm("Doppelbelegung", $"{lr.T.Name} ist als exklusive Dienstlinie konfiguriert (eine Person pro Tag).\n\nTrotzdem mehrere Personen eintragen?", "Eintragen")) return false;
            var current = _duties.Where(x => x.Date == date && x.DutyTypeId == lr.T.Id).Select(x => x.StaffId).ToList();
            var absent = staffIds.Where(s => _duties.Any(x => x.Date == date && x.StaffId == s && Type(x.DutyTypeId)?.Has(LookupFlags.Absence) == true)).ToList();
            if (absent.Count > 0 && !await Dialogs.Confirm("Abwesenheit", $"{string.Join(", ", absent.Select(a => AppState.Md.S(a)?.FullName))} ist an diesem Tag als abwesend eingetragen.\n\nTrotzdem eintragen?", "Eintragen")) return false;
            var ok = await Ui.Save(() =>
            {
                foreach (var s in current.Except(staffIds))
                    Svc.SetDuties(date, s, _duties.Where(x => x.Date == date && x.StaffId == s && x.DutyTypeId != lr.T.Id).Select(x => x.DutyTypeId).ToList());
                foreach (var s in staffIds.Except(current))
                    Svc.SetDuties(date, s, _duties.Where(x => x.Date == date && x.StaffId == s).Select(x => x.DutyTypeId).Append(lr.T.Id).Distinct().ToList());
            });
            if (ok) await Reload();
            return ok;
        }
        return false;
    }

    string? ExclusiveWarning(List<long> typeIds, DateOnly d, long staffId)
    {
        var date = DateUtil.Iso(d);
        var msgs = new List<string>();
        foreach (var tid in typeIds)
        {
            var ty = Type(tid);
            if (ty?.Has(LookupFlags.Exclusive) != true) continue;
            var other = _duties.Where(x => x.Date == date && x.DutyTypeId == tid && x.StaffId != staffId).ToList();
            if (other.Count > 0) msgs.Add($"{ty.Name} ist am {DateUtil.De2(d)} bereits mit {string.Join(", ", other.Select(o => AppState.Md.S(o.StaffId)?.FullName))} besetzt.");
        }
        var types = typeIds.Select(Type).Where(x => x != null).ToList();
        if (types.Any(x => x!.Has(LookupFlags.Absence)) && types.Any(x => !x!.Has(LookupFlags.Absence)))
            msgs.Add("Dienst und Abwesenheit am selben Tag.");
        return msgs.Count > 0 ? string.Join("\n", msgs) : null;
    }

    void MatrixMenu(SheetGrid.ContextMenuRequest req)
    {
        if (req.Row is not RowBase r || req.Column?.Key is not { } key || !key.StartsWith('d') || !int.TryParse(key[1..], out var idx)) return;
        var d = Range.from.AddDays(idx);
        if (CanEdit && r is StaffRow sr)
        {
            var sub = req.Sub("Dienst eintragen", Icons.Plus);
            foreach (var ty in Types())
            {
                var mi = new MenuItem { Header = $"{ty.Display} – {ty.Name}", Icon = Look.Dot(ty.Color) };
                var tid = ty.Id;
                mi.Click += async (_, _) =>
                {
                    var cur = At(r, d).Select(x => x.DutyTypeId).Append(tid).Distinct().ToList();
                    var warn = ExclusiveWarning(cur, d, sr.S.Id);
                    if (warn != null && !await Dialogs.Confirm("Doppelbelegung", warn + "\n\nTrotzdem eintragen?", "Eintragen")) return;
                    if (await Ui.Save(() => Svc.SetDuties(DateUtil.Iso(d), sr.S.Id, cur))) await Reload();
                };
                sub.Items.Add(mi);
            }
            req.Add("Dienste an diesem Tag entfernen", Icons.Delete, () => _ = Clear(sr, d), At(r, d).Count > 0);
            req.Add("Dienstzeiten/Bemerkung bearbeiten …", Icons.ClockOutline, () => { _date = d; _view = "day"; Prefs.Set("duty.view", "day"); _ = Reload(); }, At(r, d).Count > 0);
            req.Separator();
        }
        req.Add("Tagesansicht öffnen", Icons.CalendarToday, () => { _date = d; _view = "day"; Prefs.Set("duty.view", "day"); _ = Reload(); });
        req.Add("Wochenplan dieser Woche öffnen", Icons.CalendarWeek, () => _ = MainWindow.Instance!.Navigate("weekplan", d));
    }

    async Task Clear(StaffRow sr, DateOnly d)
    {
        if (await Ui.Save(() => Svc.SetDuties(DateUtil.Iso(d), sr.S.Id, new List<long>()))) await Reload();
    }

    // ------------------------------------------------------------ Tagesansicht
    void BuildDayColumns()
    {
        var c = _dayGrid.Columns;
        c.Add(new SheetColumn
        {
            Key = "type", Header = "Dienst", Width = 280, Kind = CellKind.ReadOnly, CanHide = false,
            Get = r => ((DayRow)r).T?.Name, Pill = r => ((DayRow)r).T is { } t ? (t.Color, t.TextColor) : null,
        });
        c.Add(new SheetColumn
        {
            Key = "staff", Header = "Mitarbeiter", Width = 230, Kind = CellKind.Choice, CanHide = false, Bold = true,
            Get = r => ((DayRow)r).S is { } s ? s.FullName : null,
            Display = r => ((DayRow)r).S is { } s ? s.FullName : "– unbesetzt –",
            Foreground = r => ((DayRow)r).S == null ? Look.Danger : Look.Navy,
            Options = _ => AppState.Md.Staff.Where(s => s.Active).OrderBy(s => s.SortOrder).Select(s => s.FullName).ToList(),
            OptionsOnly = true,
            Editable = _ => CanEdit,
            Set = (r, v) => SetDayStaff((DayRow)r, v),
        });
        c.Add(new SheetColumn
        {
            Key = "start", Header = "Beginn", Width = 80, Kind = CellKind.Time,
            Get = r => ((DayRow)r).D?.StartTime, Display = r => ((DayRow)r).D?.StartTime ?? Extra(((DayRow)r).T, "start"),
            Foreground = r => ((DayRow)r).D?.StartTime == null ? Look.TextMuted : null,
            Tooltip = r => ((DayRow)r).D?.StartTime == null ? "Standardzeit des Diensttyps" : "Abweichende Dienstzeit",
            Editable = r => CanEdit && ((DayRow)r).D != null, Set = (r, v) => PatchDuty((DayRow)r, "start_time", v),
        });
        c.Add(new SheetColumn
        {
            Key = "end", Header = "Ende", Width = 80, Kind = CellKind.Time,
            Get = r => ((DayRow)r).D?.EndTime, Display = r => ((DayRow)r).D?.EndTime ?? Extra(((DayRow)r).T, "end"),
            Foreground = r => ((DayRow)r).D?.EndTime == null ? Look.TextMuted : null,
            Editable = r => CanEdit && ((DayRow)r).D != null, Set = (r, v) => PatchDuty((DayRow)r, "end_time", v),
        });
        c.Add(new SheetColumn
        {
            Key = "notes", Header = "Bemerkung", Width = 260, Stretch = 1, Wrap = true,
            Get = r => ((DayRow)r).D?.Notes,
            Editable = r => CanEdit && ((DayRow)r).D != null, Set = (r, v) => PatchDuty((DayRow)r, "notes", v),
        });
        c.Add(new SheetColumn
        {
            Key = "issue", Header = "Hinweis", Width = 260, Kind = CellKind.ReadOnly,
            Get = r => ((DayRow)r).Issue, Foreground = _ => Look.Danger, Icon = r => ((DayRow)r).Issue != null ? Icons.Alert : null, IconColor = _ => Look.Danger,
        });
        _dayGrid.LoadPrefs();
    }

    void FillDay()
    {
        var date = DateUtil.Iso(_date);
        var rows = new List<object>();
        var day = Filtered(_duties.Where(d => d.Date == date)).ToList();
        if (_staffFilter.Value is { } sf) day = day.Where(d => d.StaffId == sf).ToList();
        var order = Types(true).Select((t, i) => (t.Id, i)).ToDictionary(x => x.Id, x => x.i);
        foreach (var d in day.OrderBy(d => order.TryGetValue(d.DutyTypeId, out var o) ? o : 999).ThenBy(d => AppState.Md.S(d.StaffId)?.SortOrder))
        {
            var issue = _issues.TryGetValue((d.StaffId, _date), out var l) ? string.Join("; ", l) : null;
            rows.Add(new DayRow { D = d, T = Type(d.DutyTypeId), S = AppState.Md.S(d.StaffId), Issue = issue });
        }
        if (_staffFilter.Value == null)
            foreach (var ty in Types().Where(t => t.Has(LookupFlags.RequiredDaily) && (_typeFilter.Value == null || _typeFilter.Value == t.Id)))
                if (!day.Any(d => d.DutyTypeId == ty.Id))
                    rows.Insert(0, new DayRow { T = ty, Issue = "Pflichtdienst unbesetzt" });
        _dayGrid.SetRows(rows);
    }

    async Task<bool> SetDayStaff(DayRow r, string v)
    {
        var s = AppState.Md.FindStaff(v) ?? AppState.Md.Staff.FirstOrDefault(x => x.FullName == v);
        if (s == null) { Toasts.Show("Mitarbeiter nicht gefunden.", "error"); return false; }
        if (r.T == null) return false;
        var date = DateUtil.Iso(_date);
        var warn = ExclusiveWarning(_duties.Where(x => x.Date == date && x.StaffId == s.Id).Select(x => x.DutyTypeId).Append(r.T.Id).Distinct().ToList(), _date, s.Id);
        if (r.D != null) warn = null; // Umbesetzung ersetzt den bisherigen Inhaber
        if (warn != null && !await Dialogs.Confirm("Hinweis", warn + "\n\nTrotzdem eintragen?", "Eintragen")) return false;
        var ok = await Ui.Save(() =>
        {
            if (r.D != null && r.D.StaffId != s.Id)
                Svc.SetDuties(date, r.D.StaffId, _duties.Where(x => x.Date == date && x.StaffId == r.D.StaffId && x.DutyTypeId != r.T.Id).Select(x => x.DutyTypeId).ToList());
            Svc.SetDuties(date, s.Id, _duties.Where(x => x.Date == date && x.StaffId == s.Id).Select(x => x.DutyTypeId).Append(r.T.Id).Distinct().ToList());
        });
        if (ok) await Reload();
        return ok;
    }

    async Task<bool> PatchDuty(DayRow r, string field, string v)
    {
        if (r.D == null) return false;
        string? val = string.IsNullOrWhiteSpace(v) ? null : v.Trim();
        if (field != "notes" && val != null)
        {
            if (DateUtil.ParseTime(val) is not { } tm) { Toasts.Show("Ungültige Uhrzeit (z. B. 07:30).", "error"); return false; }
            val = tm.ToString("HH:mm");
        }
        string? old = field switch { "start_time" => r.D.StartTime, "end_time" => r.D.EndTime, _ => r.D.Notes };
        var ok = await Ui.Save(() => Svc.Patch("duties", r.D.Id, new() { [field] = val }, new() { [field] = old }));
        if (ok) await Reload();
        return ok;
    }

    async Task DeleteDayRows(IReadOnlyList<object> rows)
    {
        var list = rows.OfType<DayRow>().Where(r => r.D != null).ToList();
        if (list.Count == 0) return;
        if (!await Dialogs.Confirm("Dienste entfernen", $"{list.Count} Dienst(e) am {DateUtil.De2(_date)} entfernen?", "Entfernen", true)) return;
        var date = DateUtil.Iso(_date);
        var ok = await Ui.Save(() =>
        {
            foreach (var g in list.GroupBy(r => r.D!.StaffId))
            {
                var remove = g.Select(r => r.D!.DutyTypeId).ToHashSet();
                Svc.SetDuties(date, g.Key, _duties.Where(x => x.Date == date && x.StaffId == g.Key && !remove.Contains(x.DutyTypeId)).Select(x => x.DutyTypeId).ToList());
            }
        }, "Dienste entfernt.");
        if (ok) await Reload();
    }

    // ------------------------------------------------------------ Dialoge
    async Task AddDutyDialog(DateOnly? date, long? staffId)
    {
        var from = new TextBox { Text = DateUtil.De2(date ?? (_view == "day" ? _date : Range.from)), Width = 130 };
        var to = new TextBox { Text = DateUtil.De2(date ?? (_view == "day" ? _date : Range.from)), Width = 130 };
        var types = Types();
        var type = new ComboBox { ItemsSource = types.Select(t => $"{t.Display} – {t.Name}").ToList(), SelectedIndex = 0, MinWidth = 320 };
        var staff = AppState.Md.Staff.Where(s => s.Active).OrderBy(s => s.SortOrder).ToList();
        var who = new ComboBox { ItemsSource = staff.Select(s => s.FullName).ToList(), SelectedIndex = staffId is { } sid ? staff.FindIndex(s => s.Id == sid) : 0, MinWidth = 320 };
        var weekdaysOnly = new CheckBox { Content = "nur Werktage (Mo–Fr)", IsChecked = false };
        var form = Look.V(10,
            Look.Labeled("Diensttyp / Abwesenheit", type),
            Look.Labeled("Mitarbeiter", who),
            Look.H(12, Look.Labeled("von", from), Look.Labeled("bis", to)),
            weekdaysOnly,
            new TextBlock { Text = "Für Zeiträume (z. B. Urlaub) wird der Eintrag für jeden Tag angelegt. Bestehende Dienste bleiben erhalten.", FontSize = 12, Foreground = Look.MutedBrush, TextWrapping = TextWrapping.Wrap });
        var res = await Dialogs.Show("Dienst eintragen", form, new[] { ("cancel", "Abbrechen", "secondary"), ("ok", "Eintragen", "primary") }, 480, Icons.CalendarPlus);
        if (res != "ok" || type.SelectedIndex < 0 || who.SelectedIndex < 0) return;
        var f = DateUtil.ParseDate(from.Text); var t = DateUtil.ParseDate(to.Text);
        if (f == null || t == null || t < f) { Toasts.Show("Bitte einen gültigen Zeitraum angeben.", "error"); return; }
        if (t.Value.DayNumber - f.Value.DayNumber > 366) { Toasts.Show("Zeitraum höchstens ein Jahr.", "error"); return; }
        var ty = types[type.SelectedIndex]; var s = staff[who.SelectedIndex];
        var existing = await Ui.Load(() => Svc.GetDuties(DateUtil.Iso(f.Value), DateUtil.Iso(t.Value)));
        if (existing == null) return;
        var days = new List<DateOnly>();
        for (var d = f.Value; d <= t.Value; d = d.AddDays(1))
            if (weekdaysOnly.IsChecked != true || !DateUtil.IsWeekend(d) && DateUtil.Holiday(d) is not { legal: true }) days.Add(d);
        if (ty.Has(LookupFlags.Exclusive))
        {
            var taken = days.Where(d => existing.Any(x => x.Date == DateUtil.Iso(d) && x.DutyTypeId == ty.Id && x.StaffId != s.Id)).ToList();
            if (taken.Count > 0 && !await Dialogs.Confirm("Doppelbelegung", $"{ty.Name} ist an {taken.Count} Tag(en) bereits besetzt ({string.Join(", ", taken.Take(6).Select(DateUtil.DeShort))}{(taken.Count > 6 ? " …" : "")}).\n\nTrotzdem zusätzlich eintragen?", "Eintragen")) return;
        }
        var ok = await Ui.Save(() =>
        {
            foreach (var d in days)
            {
                var iso = DateUtil.Iso(d);
                Svc.SetDuties(iso, s.Id, existing.Where(x => x.Date == iso && x.StaffId == s.Id).Select(x => x.DutyTypeId).Append(ty.Id).Distinct().ToList());
            }
        }, $"{days.Count} Eintrag/Einträge gespeichert.");
        if (ok) await Reload();
    }

    async Task CopyDialog()
    {
        var (f, t) = Range;
        DateOnly sf, st, df;
        if (_view == "month")
        {
            // Wochentagsgenau: gleiche Anzahl Wochen aus dem Vormonat
            df = DateUtil.MondayOf(f);
            var weeks = (DateUtil.MondayOf(t).DayNumber - df.DayNumber) / 7 + 1;
            sf = df.AddDays(-7 * weeks); st = df.AddDays(-1);
        }
        else if (_view == "week") { df = DateUtil.MondayOf(_date); sf = df.AddDays(-7); st = df.AddDays(-1); }
        else { df = _date; sf = _date.AddDays(-7); st = sf; }
        var srcFrom = new TextBox { Text = DateUtil.De2(sf), Width = 130 };
        var srcTo = new TextBox { Text = DateUtil.De2(st), Width = 130 };
        var dst = new TextBox { Text = DateUtil.De2(df), Width = 130 };
        var info = new TextBlock { FontSize = 12, Foreground = Look.MutedBrush, TextWrapping = TextWrapping.Wrap };
        void Upd()
        {
            var a = DateUtil.ParseDate(srcFrom.Text); var b = DateUtil.ParseDate(srcTo.Text); var c = DateUtil.ParseDate(dst.Text);
            info.Text = a != null && b != null && c != null && b >= a
                ? $"Ziel: {DateUtil.De2(c.Value)} – {DateUtil.De2(c.Value.AddDays(b.Value.DayNumber - a.Value.DayNumber))}" + (a.Value.DayOfWeek != c.Value.DayOfWeek ? "  ⚠ Wochentage verschieben sich" : "  (wochentagsgenau)")
                : "Bitte gültige Daten eingeben (TT.MM.JJJJ).";
        }
        srcFrom.TextChanged += (_, _) => Upd(); srcTo.TextChanged += (_, _) => Upd(); dst.TextChanged += (_, _) => Upd();
        Upd();
        var form = Look.V(10,
            new TextBlock { Text = "Quelle", FontWeight = FontWeight.SemiBold },
            Look.H(12, Look.Labeled("von", srcFrom), Look.Labeled("bis", srcTo)),
            new TextBlock { Text = "Ziel", FontWeight = FontWeight.SemiBold },
            Look.Labeled("ab", dst), info,
            new TextBlock { Text = "Vorhandene Dienste im Zielzeitraum werden erst nach ausdrücklicher Bestätigung ersetzt.", FontSize = 12, Foreground = Look.MutedBrush, TextWrapping = TextWrapping.Wrap });
        var res = await Dialogs.Show("Dienstplan kopieren", form, new[] { ("cancel", "Abbrechen", "secondary"), ("ok", "Kopieren", "primary") }, 460, Icons.ContentCopy);
        if (res != "ok") return;
        var a = DateUtil.ParseDate(srcFrom.Text); var b = DateUtil.ParseDate(srcTo.Text); var c = DateUtil.ParseDate(dst.Text);
        if (a == null || b == null || c == null || b < a) { Toasts.Show("Ungültiger Zeitraum.", "error"); return; }
        if (c <= b && c.Value.AddDays(b.Value.DayNumber - a.Value.DayNumber) >= a) { Toasts.Show("Quell- und Zielzeitraum dürfen sich nicht überschneiden.", "error"); return; }
        await DoCopy(a.Value, b.Value, c.Value, false);
    }

    async Task DoCopy(DateOnly a, DateOnly b, DateOnly c, bool overwrite)
    {
        try
        {
            var n = await Task.Run(() => Svc.CopyDuties(DateUtil.Iso(a), DateUtil.Iso(b), DateUtil.Iso(c), overwrite));
            Toasts.Show($"{n} Dienste kopiert.", "ok");
            await Reload();
        }
        catch (NeosException ex) when (ex.Code == "confirm")
        {
            if (await Dialogs.Confirm("Zielzeitraum überschreiben?", ex.Message + "\n\nDie vorhandenen Einträge im Zielzeitraum werden dabei ersetzt.", "Überschreiben", true))
                await DoCopy(a, b, c, true);
        }
        catch (Exception ex) { Ui.HandleError(ex, false); }
    }

    async Task TransferToWeekplan()
    {
        var (f, t) = Range;
        var weeks = new List<(int y, int w)>();
        for (var d = DateUtil.MondayOf(f); d <= t; d = d.AddDays(7)) weeks.Add((DateUtil.IsoWeekYear(d), DateUtil.IsoWeek(d)));
        if (!await Dialogs.Confirm("In Wochenplan übernehmen", $"Dienste mit Wochenplan-Zuordnung für {(weeks.Count == 1 ? $"KW {weeks[0].w}/{weeks[0].y}" : $"{weeks.Count} Wochen (KW {weeks[0].w} – {weeks[^1].w})")} in den Wochenplan übernehmen?\n\nManuell geänderte Wochenplaneinträge bleiben erhalten.", "Übernehmen")) return;
        var (ok, res) = await Ui.Save(() =>
        {
            var r = new DutyTransferResult();
            foreach (var (y, w) in weeks)
            {
                var id = Svc.EnsureWeek(y, w, null);
                var x = Svc.TransferDutiesToWeek(id, false);
                r.Written += x.Written;
                r.Skipped.AddRange(x.Skipped.Select(s => $"KW {w}: {s}"));
            }
            return r;
        });
        if (!ok || res == null) return;
        if (res.Skipped.Count > 0)
            await Dialogs.Message("Übernahme abgeschlossen", $"{res.Written} Einträge übernommen.\n\nNicht überschrieben (manuell geändert):\n" + string.Join("\n", res.Skipped.Take(30)) + (res.Skipped.Count > 30 ? "\n…" : ""), Icons.InformationOutline);
        else Toasts.Show($"{res.Written} Einträge in den Wochenplan übernommen.", "ok");
    }

    // ------------------------------------------------------------ Statistik
    void FillStats(List<Staff> staff, List<Duty> inRange, Dictionary<long, Lookup> types)
    {
        var workTypes = Types().Where(t => !t.Has(LookupFlags.Absence)).ToList();
        _stats.Columns.Clear();
        _stats.Columns.Add(new SheetColumn { Key = "staff", Header = "Mitarbeiter", Width = 200, Kind = CellKind.ReadOnly, Bold = true, CanHide = false, Get = r => StaffName(((StaffRow)r).S), Foreground = _ => Look.Navy });
        foreach (var ty in workTypes)
        {
            var tid = ty.Id;
            _stats.Columns.Add(new SheetColumn
            {
                Key = "t" + tid, Header = ty.Display, HeaderTip = ty.Name, Width = 70, Kind = CellKind.ReadOnly, Align = TextAlignment.Center, HeaderAlign = TextAlignment.Center,
                Get = r => ((StaffRow)r).By.Values.SelectMany(x => x).Count(x => x.DutyTypeId == tid) is var n and > 0 ? n.ToString() : "",
                SortKey = r => ((StaffRow)r).By.Values.SelectMany(x => x).Count(x => x.DutyTypeId == tid),
                Pill = r => ((StaffRow)r).By.Values.SelectMany(x => x).Any(x => x.DutyTypeId == tid) ? (ty.Color, ty.TextColor) : null,
            });
        }
        bool IsWork(Duty x) => types.TryGetValue(x.DutyTypeId, out var ty) && !ty.Has(LookupFlags.Absence);
        _stats.Columns.Add(new SheetColumn
        {
            Key = "we", Header = "davon WE/Feiertag", Width = 130, Kind = CellKind.ReadOnly, Align = TextAlignment.Center, HeaderAlign = TextAlignment.Center,
            Get = r => ((StaffRow)r).By.Where(kv => DateUtil.IsWeekend(kv.Key) || DateUtil.Holiday(kv.Key) is { legal: true }).SelectMany(kv => kv.Value).Count(IsWork).ToString(),
            SortKey = r => ((StaffRow)r).By.Where(kv => DateUtil.IsWeekend(kv.Key) || DateUtil.Holiday(kv.Key) is { legal: true }).SelectMany(kv => kv.Value).Count(IsWork),
        });
        _stats.Columns.Add(new SheetColumn
        {
            Key = "sum", Header = "Dienste gesamt", Width = 120, Kind = CellKind.ReadOnly, Align = TextAlignment.Center, HeaderAlign = TextAlignment.Center, Bold = true,
            Get = r => ((StaffRow)r).By.Values.SelectMany(x => x).Count(IsWork).ToString(),
            SortKey = r => ((StaffRow)r).By.Values.SelectMany(x => x).Count(IsWork),
        });
        _stats.Columns.Add(new SheetColumn
        {
            Key = "abs", Header = "Abwesenheitstage", Width = 130, Stretch = 1, Kind = CellKind.ReadOnly, Align = TextAlignment.Center, HeaderAlign = TextAlignment.Center,
            Get = r => ((StaffRow)r).By.Values.SelectMany(x => x).Count(x => !IsWork(x)).ToString(),
            SortKey = r => ((StaffRow)r).By.Values.SelectMany(x => x).Count(x => !IsWork(x)),
        });
        var rows = staff.Select(s =>
        {
            var sr = new StaffRow { S = s };
            foreach (var d in inRange.Where(d => d.StaffId == s.Id)) Add(sr.By, d);
            return sr;
        }).Where(r => r.By.Count > 0).Cast<object>().ToList();
        _stats.SetRows(rows);
    }

    // ------------------------------------------------------------ Druck / Export
    Sheet MatrixSheet()
    {
        var (f, t) = Range;
        var days = Enumerable.Range(0, t.DayNumber - f.DayNumber + 1).Select(i => f.AddDays(i)).ToList();
        var rows = _grid.Rows.OfType<RowBase>().ToList();
        var s = new Sheet
        {
            Name = _view == "week" ? $"KW {DateUtil.IsoWeek(f)}" : $"{DateUtil.MonthName(f.Month)} {f.Year}",
            Title = $"Dienstplan {_period.Text}", Subtitle = _periodSub.Text + (_typeFilter.Value is { } tf ? $" · Dienstlinie: {Type(tf)?.Name}" : "") + (_staffFilter.Value is { } sf ? $" · {AppState.Md.S(sf)?.FullName}" : ""),
            Landscape = true, WrapText = _view == "week",
            Headers = new List<string> { "Mitarbeiter" }.Concat(days.Select(d => _view == "week" ? $"{DateUtil.WeekdayShort(d)} {DateUtil.DeShort(d)}" : $"{DateUtil.WeekdayShort(d)}\n{d.Day}.")).Append("Dienste").ToList(),
            ColumnWidths = new List<double> { _view == "week" ? 30 : 26 }.Concat(days.Select(_ => _view == "week" ? 22.0 : 5.6)).Append(_view == "week" ? 12.0 : 9.0).ToList(),
        };
        foreach (var r in rows)
        {
            var line = new List<string?> { r is StaffRow sr ? StaffName(sr.S) : ((LineRow)r).T.Display + " (Linie)" };
            line.AddRange(days.Select(d => CellText(r, d, true) is { } x && x != "!" ? x : ""));
            line.Add(r is StaffRow sr2 ? sr2.By.Values.SelectMany(x => x).Count(x => Type(x.DutyTypeId)?.Has(LookupFlags.Absence) == false).ToString() : "");
            s.Rows.Add(line);
        }
        string? Hex(Color? c) => c is { } cc ? $"#{cc.R:X2}{cc.G:X2}{cc.B:X2}" : null;
        s.CellColor = (ri, ci) =>
        {
            if (ri < 0 || ri >= rows.Count) return null;
            if (ci == 0) return rows[ri] is LineRow ? "#EEF4FB" : null;
            if (ci > days.Count) return null;
            var d = days[ci - 1];
            return Hex(CellColor(rows[ri], d)) ?? (DateUtil.IsWeekend(d) || DateUtil.Holiday(d) is { legal: true } ? "#EEF1F5" : null);
        };
        s.CellTextColor = (ri, ci) => ri >= 0 && ri < rows.Count && ci >= 1 && ci <= days.Count ? Hex(CellFore(rows[ri], days[ci - 1])) : null;
        return s;
    }

    Sheet StatsSheet()
    {
        var cols = _stats.Columns;
        var s = new Sheet { Name = "Dienstanzahl", Title = $"Dienstanzahl pro Mitarbeiter – {_period.Text}", Headers = cols.Select(c => c.Header).ToList() };
        foreach (var r in _stats.Rows) s.Rows.Add(cols.Select(c => c.Get(r)).ToList());
        return s;
    }

    Sheet DaySheet()
    {
        var s = new Sheet { Name = DateUtil.De2(_date), Title = $"Dienste am {DateUtil.WeekdayLong(_date)}, {DateUtil.De2(_date)}", Headers = new() { "Dienst", "Mitarbeiter", "Beginn", "Ende", "Bemerkung", "Hinweis" }, WrapText = true, Landscape = false };
        foreach (DayRow r in _dayGrid.Rows)
            s.Rows.Add(new List<string?> { r.T?.Name, r.S?.FullName ?? "unbesetzt", r.D?.StartTime ?? Extra(r.T, "start"), r.D?.EndTime ?? Extra(r.T, "end"), r.D?.Notes, r.Issue });
        var rows = _dayGrid.Rows.OfType<DayRow>().ToList();
        s.CellColor = (ri, ci) => ci == 0 && ri >= 0 && ri < rows.Count ? rows[ri].T?.Color : null;
        s.CellTextColor = (ri, ci) => ci == 0 && ri >= 0 && ri < rows.Count ? rows[ri].T?.TextColor : null;
        return s;
    }

    List<(string?, Sheet)> PrintSections() => _view == "day"
        ? new() { (null, DaySheet()) }
        : new() { (null, MatrixSheet()), ("Dienstanzahl pro Mitarbeiter", StatsSheet()) };

    public override void OnPrint()
    {
        var secs = PrintSections();
        var pmeta = Exporter.Meta($"Dienstplan – {_period.Text}", _periodSub.Text, _view != "day");
        _ = Exporter.PrintWith($"Dienstplan {_period.Text}", path => PdfSections.Write(path, secs, pmeta));
        var pt = _period.Text; _ = Ui.Save(() => Svc.LogExport("Dienstplan", $"Druck {pt}", false));
    }

    void ExportMenu(Control anchor)
    {
        var name = "Dienstplan_" + (_period.Text ?? "").Replace(" ", "_").Replace("/", "-").Replace(",", "");
        var pt2 = _period.Text;
        var m = new ContextMenu();
        var pdf = new MenuItem { Header = "PDF speichern …", Icon = Look.Icon(Icons.FilePdfBox) };
        pdf.Click += async (_, _) =>
        {
            var path = await Exporter.SaveFile(name, "pdf");
            if (path == null) return;
            var secs = PrintSections();
            try { var meta = Exporter.Meta($"Dienstplan – {_period.Text}", _periodSub.Text, _view != "day"); await Task.Run(() => PdfSections.Write(path, secs, meta)); Toasts.Show("PDF gespeichert.", "ok"); _ = Ui.Save(() => Svc.LogExport("Dienstplan", $"{pt2} PDF", false)); }
            catch (Exception ex) { ErrorLog.Write("Dienstplan PDF", ex); Toasts.Show("PDF konnte nicht erstellt werden: " + ex.Message, "error"); }
        };
        var xl = new MenuItem { Header = "Excel-Arbeitsmappe speichern …", Icon = Look.Icon(Icons.FileExcel) };
        xl.Click += async (_, _) =>
        {
            var path = await Exporter.SaveFile(name, "xlsx");
            if (path == null) return;
            var sheets = PrintSections().Select(x => x.Item2).ToList();
            try { await Task.Run(() => Tabular.WriteXlsx(path, sheets)); Toasts.Show("Excel-Datei gespeichert.", "ok"); _ = Ui.Save(() => Svc.LogExport("Dienstplan", $"{pt2} XLSX", false)); }
            catch (Exception ex) { ErrorLog.Write("Dienstplan XLSX", ex); Toasts.Show("Export fehlgeschlagen: " + ex.Message, "error"); }
        };
        var csv = new MenuItem { Header = "CSV speichern …", Icon = Look.Icon(Icons.FileDelimited) };
        csv.Click += async (_, _) =>
        {
            var path = await Exporter.SaveFile(name, "csv");
            if (path == null) return;
            var sheet = PrintSections()[0].Item2;
            try { await Task.Run(() => Tabular.WriteCsv(path, sheet)); Toasts.Show("CSV gespeichert.", "ok"); _ = Ui.Save(() => Svc.LogExport("Dienstplan", $"{pt2} CSV", false)); }
            catch (Exception ex) { ErrorLog.Write("Dienstplan CSV", ex); Toasts.Show("Export fehlgeschlagen: " + ex.Message, "error"); }
        };
        m.ItemsSource = new[] { pdf, xl, csv };
        m.Open(anchor);
    }
}
