using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using NEOS.App.Shell;
using NEOS.App.UI;
using NEOS.Core.Models;
using NEOS.Core.Util;

namespace NEOS.App.Modules;

/// <summary>Filter- und Datumszustand der Planungsmodule (Datum, Ansicht, Station, Status, Intervention, Personal, Arbeitsbereich, Suche).</summary>
public sealed class PlanFilter
{
    public DateOnly Date { get; set; } = DateUtil.Today;
    public string Mode { get; set; } = "day"; // day|week|month
    public long? StationId { get; set; }
    public long? StatusId { get; set; }
    public long? TypeId { get; set; }
    public long? StaffId { get; set; }
    public long? WorkareaId { get; set; }
    public string Search { get; set; } = "";

    public bool AnyFilter => StationId != null || StatusId != null || TypeId != null || StaffId != null || WorkareaId != null || Search.Trim().Length > 0;

    public void ClearFilters() { StationId = StatusId = TypeId = StaffId = WorkareaId = null; Search = ""; }

    public (DateOnly from, DateOnly to) Range => Mode switch
    {
        "week" => (DateUtil.MondayOf(Date), DateUtil.MondayOf(Date).AddDays(6)),
        "month" => (new DateOnly(Date.Year, Date.Month, 1), new DateOnly(Date.Year, Date.Month, DateTime.DaysInMonth(Date.Year, Date.Month))),
        _ => (Date, Date),
    };

    public DateOnly Step(int dir) => Mode switch
    {
        "week" => Date.AddDays(7 * dir),
        "month" => Date.AddMonths(dir),
        _ => Date.AddDays(dir),
    };

    public string RangeText => Mode switch
    {
        "week" => $"KW {DateUtil.IsoWeek(Date)} · {DateUtil.DeShort(Range.from)} – {DateUtil.De2(Range.to)}",
        "month" => $"{DateUtil.MonthName(Date.Month)} {Date.Year}",
        _ => $"{DateUtil.WeekdayShort(Date)}, {DateUtil.De2(Date)}",
    };

    public bool Matches(Appointment a, bool ignoreWorkarea = false)
    {
        var md = AppState.Md;
        if (StationId is { } st && a.StationId != st) return false;
        if (StatusId is { } ss && a.StatusId != ss) return false;
        if (!ignoreWorkarea && WorkareaId is { } wa && a.WorkareaId != wa) return false;
        if (TypeId is { } ty && !(a.ProcedureIds ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Contains(ty.ToString())) return false;
        if (StaffId is { } sid)
        {
            var s = md.S(sid);
            if (s == null) return false;
            bool hit = a.ResponsibleStaffId == sid || ContainsToken(a.StaffText, s) || ContainsToken(a.ParticipantText, s);
            if (!hit) return false;
        }
        var q = Text.Fold(Search.Trim());
        if (q.Length > 0)
        {
            var hay = Text.Fold(string.Join(" ", a.LastName, a.FirstName, a.PatientNo, a.CaseNo, a.Label, a.Diagnosis, a.Indication, a.Notes, a.StaffText, a.BirthDisplay));
            foreach (var part in q.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                if (!hay.Contains(part, StringComparison.Ordinal)) return false;
        }
        return true;
    }

    public bool MatchesConsent(Consent c)
    {
        if (StationId is { } st && c.StationId != st) return false;
        if (StaffId is { } sid && c.StaffId != sid) return false;
        var q = Text.Fold(Search.Trim());
        if (q.Length > 0)
        {
            var hay = Text.Fold(string.Join(" ", c.LastName, c.FirstName, c.PlannedIntervention, c.Notes));
            foreach (var part in q.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                if (!hay.Contains(part, StringComparison.Ordinal)) return false;
        }
        return true;
    }

    static bool ContainsToken(string? text, Staff s)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        var f = Text.Fold(text);
        foreach (var t in new[] { s.ShortCode, s.Name, s.FullName })
            if (!string.IsNullOrWhiteSpace(t) && f.Contains(Text.Fold(t), StringComparison.Ordinal)) return true;
        return false;
    }
}

/// <summary>Obere Leiste der Planungsmodule: Datum mit Kalender, vor/zurück, Heute, Tag/Woche/Monat, Filter, Suche, Filter zurücksetzen.</summary>
public sealed class PlanBar : Border
{
    public PlanFilter F { get; }
    public event Action? Changed;
    /// <summary>Ansichtswechsel, den das Modul selbst nicht darstellt (z. B. Monat in der Übersicht) – Rückgabe true = behandelt.</summary>
    public Func<string, bool>? ModeRequested { get; set; }

    readonly Button _dateBtn;
    readonly TextBlock _dateText;
    readonly Action<string>? _setMode;
    readonly List<(ComboBox box, Func<long?> get, Action<long?> set, List<long?> ids, Func<List<(long? id, string label)>> items)> _combos = new();
    readonly TextBox? _search;
    readonly Button _reset;
    bool _suspend;

    public PlanBar(PlanFilter f, string[] modes, string[] filters, bool search = true, Control? extraRight = null)
    {
        F = f;
        Background = Brushes.Transparent;
        Padding = new Thickness(0, 0, 0, 10);
        var wrap = new WrapPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        Child = new DockPanel { LastChildFill = true };
        var dock = (DockPanel)Child;
        dock.Children.Add(wrap);

        // Datum
        _dateText = new TextBlock { FontSize = 13.5, FontWeight = FontWeight.SemiBold, Foreground = Look.TextBrush, VerticalAlignment = VerticalAlignment.Center, MinWidth = 120 };
        _dateBtn = new Button
        {
            Content = Look.H(10, _dateText, Look.Icon(Icons.CalendarMonth, 16, Look.BlueBrush)),
            Padding = new Thickness(12, 6), MinHeight = 36,
        };
        _dateBtn.Classes.Add("neos"); _dateBtn.Classes.Add("secondary");
        ToolTip.SetTip(_dateBtn, "Datum im Kalender wählen");
        _dateBtn.Click += async (_, _) =>
        {
            var d = await Dialogs.PickDate("Datum wählen", F.Date);
            if (d != null) SetDate(d.Value);
        };
        var prev = Look.IconBtn(Icons.ChevronLeft, "Zurück (Alt+←)", () => Step(-1));
        var next = Look.IconBtn(Icons.ChevronRight, "Weiter (Alt+→)", () => Step(1));
        var nav = new Border
        {
            CornerRadius = new CornerRadius(7), BorderBrush = Look.LineStrongBrush, BorderThickness = new Thickness(1), Background = Brushes.White, ClipToBounds = true,
            Child = Look.H(0, prev, new Border { Width = 1, Background = Look.LineBrush }, next),
        };
        prev.BorderThickness = next.BorderThickness = new Thickness(0);
        wrap.Children.Add(Spaced(_dateBtn));
        wrap.Children.Add(Spaced(nav));

        var today = Look.Btn("Heute", Icons.CalendarToday, "primary", () => SetDate(DateUtil.Today), "Zum heutigen Tag springen");
        wrap.Children.Add(Spaced(today));
        if (modes.Length > 1)
        {
            var labels = new Dictionary<string, string> { ["day"] = "Tag", ["week"] = "Woche", ["month"] = "Monat" };
            var seg = Look.Segmented(modes.Select(m => (m, labels[m])).ToList(), F.Mode, m =>
            {
                if (ModeRequested?.Invoke(m) == true) { _setMode?.Invoke(F.Mode); return; }
                F.Mode = m; UpdateDate(); Raise();
            }, out var setMode);
            _setMode = setMode;
            wrap.Children.Add(Spaced(seg, 14));
        }

        var md = AppState.Md;
        foreach (var key in filters)
        {
            switch (key)
            {
                case "workarea": AddCombo(wrap, "Arbeitsbereich", () => F.WorkareaId, v => F.WorkareaId = v, () => md.Of(Cat.Workarea).Select(l => ((long?)l.Id, l.Name)).ToList()); break;
                case "station": AddCombo(wrap, "Station", () => F.StationId, v => F.StationId = v, () => md.Of(Cat.Station).Select(l => ((long?)l.Id, l.Name)).ToList()); break;
                case "status": AddCombo(wrap, "Status", () => F.StatusId, v => F.StatusId = v, () => md.Of(Cat.Status).Select(l => ((long?)l.Id, l.Name)).ToList()); break;
                case "type": AddCombo(wrap, "Intervention", () => F.TypeId, v => F.TypeId = v, () => md.Of(Cat.InterventionType).Select(l => ((long?)l.Id, l.Name)).ToList()); break;
                case "staff": AddCombo(wrap, "Personal", () => F.StaffId, v => F.StaffId = v, () => md.Staff.Where(s => s.Active).OrderBy(s => s.SortOrder).ThenBy(s => s.Name).Select(s => ((long?)s.Id, s.FullName + (s.ShortCode is { Length: > 0 } sc ? $" ({sc})" : ""))).ToList()); break;
            }
        }
        if (search)
        {
            _search = Look.SearchBox("Patient / Fallnr. / PID suchen …", t => { if (_suspend) return; F.Search = t; Raise(); }, 230);
            _search.Text = F.Search;
            wrap.Children.Add(Spaced(_search));
        }
        _reset = Look.IconBtn(Icons.FilterRemove, "Alle Filter zurücksetzen", () =>
        {
            F.ClearFilters();
            SyncControls();
            Raise();
        });
        wrap.Children.Add(Spaced(_reset));
        // Zusatzoptionen (z. B. „Nur offene Aufklärungen“) fließen mit in die Filterzeile, statt die Zeile rechts zu verengen
        if (extraRight != null) { extraRight.VerticalAlignment = VerticalAlignment.Center; wrap.Children.Add(Spaced(extraRight, 4)); }
        UpdateDate();
        SyncControls();
        AppState.MasterDataChanged += () => Ui.Post(RefreshOptions);
    }

    static Control Spaced(Control c, double right = 8) { c.Margin = new Thickness(0, 0, right, 6); c.VerticalAlignment = VerticalAlignment.Center; return c; }

    void AddCombo(Panel host, string label, Func<long?> get, Action<long?> set, Func<List<(long? id, string label)>> items)
    {
        var box = new ComboBox { MinWidth = 120, MaxWidth = 200, BorderThickness = new Thickness(0), Background = Brushes.Transparent, Padding = new Thickness(0, 0, 4, 0), MinHeight = 20, FontSize = 12.5 };
        var ids = new List<long?>();
        var b = new Border
        {
            Background = Brushes.White, BorderBrush = Look.LineStrongBrush, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7),
            Padding = new Thickness(10, 3, 4, 2),
            Child = new StackPanel { Spacing = 0, Children = { new TextBlock { Text = label, FontSize = 10.5, FontWeight = FontWeight.SemiBold, Foreground = Look.MutedBrush }, box } },
        };
        ToolTip.SetTip(b, $"Filter {label}");
        var entry = (box, get, set, ids, items);
        _combos.Add(entry);
        box.SelectionChanged += (_, _) =>
        {
            if (_suspend || box.SelectedIndex < 0) return;
            set(box.SelectedIndex < ids.Count ? ids[box.SelectedIndex] : null);
            UpdateReset();
            Raise();
        };
        Fill(entry);
        host.Children.Add(Spaced(b));
    }

    void Fill((ComboBox box, Func<long?> get, Action<long?> set, List<long?> ids, Func<List<(long? id, string label)>> items) c)
    {
        _suspend = true;
        try
        {
            var list = c.items();
            c.ids.Clear(); c.ids.Add(null); c.ids.AddRange(list.Select(x => x.id));
            c.box.ItemsSource = new[] { "Alle" }.Concat(list.Select(x => x.label)).ToList();
            var cur = c.get();
            var idx = c.ids.IndexOf(cur);
            if (idx < 0) { c.set(null); idx = 0; }
            c.box.SelectedIndex = idx;
        }
        finally { _suspend = false; }
    }

    void RefreshOptions() { foreach (var c in _combos) Fill(c); }

    void SyncControls()
    {
        _suspend = true;
        try
        {
            foreach (var c in _combos) { var i = c.ids.IndexOf(c.get()); c.box.SelectedIndex = i < 0 ? 0 : i; }
            if (_search != null && (_search.Text ?? "") != F.Search) _search.Text = F.Search;
        }
        finally { _suspend = false; }
        UpdateReset();
    }

    void UpdateReset() { _reset.IsEnabled = F.AnyFilter; _reset.Opacity = F.AnyFilter ? 1 : 0.45; }

    void UpdateDate()
    {
        _dateText.Text = F.RangeText;
        var isToday = F.Mode == "day" ? F.Date == DateUtil.Today : DateUtil.Today >= F.Range.from && DateUtil.Today <= F.Range.to;
        _dateText.Foreground = isToday ? Look.BlueBrush : Look.TextBrush;
        var hol = F.Mode == "day" ? DateUtil.Holiday(F.Date) : null;
        ToolTip.SetTip(_dateBtn, hol is { } h ? $"Feiertag: {h.name}" : "Datum im Kalender wählen");
    }

    public void Step(int dir) => SetDate(F.Step(dir));

    public void SetDate(DateOnly d)
    {
        F.Date = d;
        UpdateDate();
        Raise();
    }

    public void SetMode(string mode)
    {
        F.Mode = mode;
        _setMode?.Invoke(mode);
        UpdateDate();
    }

    public void FocusSearch() { _search?.Focus(); _search?.SelectAll(); }

    void Raise() { UpdateReset(); Changed?.Invoke(); }
}
