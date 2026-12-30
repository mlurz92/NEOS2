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

/// <summary>Monatsplanung: Kalender mit Tages-, Wochen- und Monatsansicht, Feiertage/Wochenenden, Anzahl je Tag, Drag-and-drop (Verschieben, mit Strg kopieren), Legende.</summary>
public sealed class MonthModule : ModuleView, IDateNavigable
{
    public override string Key => "month";
    public override string Title => "Monatsplanung";
    readonly PlanFilter _f = new() { Mode = "month" };
    PlanBar _bar = null!;
    Border _host = null!;
    TextBlock _sum = null!;
    List<Appointment> _apps = new();
    List<Consent> _consents = new();
    SheetGrid? _dayGrid;
    CheckBox _showPatients = null!;
    CheckBox _showConsents = null!;

    // Kategorien der Legende (Vorlage): Farbe hell (Hintergrund) / kräftig (Balken)
    static readonly (string key, string label, string bg, string bar)[] Categories =
    {
        ("diag", "Diagnostik", "#E3EEFC", "#4A8BDB"),
        ("int", "Intervention", "#E2F4E3", "#3FA34D"),
        ("consent", "Aufklärung", "#FFEFD9", "#F0A030"),
        ("ctrl", "Kontrolle", "#EEE7FA", "#9473D4"),
        ("emerg", "Notfall", "#FCE1E1", "#D94848"),
        ("other", "Sonstiges / abgesagt", "#ECEFF3", "#9AA7B8"),
    };

    static string CategoryOf(Appointment a)
    {
        if (Planning.IsCancelled(a)) return "other";
        if (AppState.Md.L(a.UrgencyId)?.Has(LookupFlags.Emergency) == true) return "emerg";
        if (a.IsIntervention) return "int";
        var l = Text.Fold(a.Label);
        if (l.Contains("kontroll") || l.Contains("verlauf") || l.Contains("follow")) return "ctrl";
        return a.Label.Length > 0 ? "diag" : "other";
    }

    protected override void Build()
    {
        _showPatients = new CheckBox { Content = "Patienten anzeigen", IsChecked = Prefs.Get("month.patients") != "0", VerticalAlignment = VerticalAlignment.Center };
        _showPatients.IsCheckedChanged += (_, _) => { Prefs.Set("month.patients", _showPatients.IsChecked == true ? "1" : "0"); Render(); };
        _showConsents = new CheckBox { Content = "Aufklärungen", IsChecked = Prefs.Get("month.consents") != "0", VerticalAlignment = VerticalAlignment.Center };
        _showConsents.IsCheckedChanged += (_, _) => { Prefs.Set("month.consents", _showConsents.IsChecked == true ? "1" : "0"); Render(); };
        _bar = new PlanBar(_f, new[] { "day", "week", "month" }, new[] { "workarea", "station", "status", "type" }, true, Look.H(14, _showPatients, _showConsents));
        _bar.Changed += () => _ = Reload();
        _sum = new TextBlock { Foreground = Brushes.White, FontSize = 12.5, Opacity = 0.92, VerticalAlignment = VerticalAlignment.Center };
        var newBtn = Look.Btn("Neuer Termin", Icons.Plus, "header", () => _ = NewAt(_f.Mode == "day" ? _f.Date : DateUtil.Today >= _f.Range.from && DateUtil.Today <= _f.Range.to ? DateUtil.Today : _f.Range.from));
        newBtn.IsVisible = Planning.CanPlan;
        var exportBtn = Look.Btn("Export", Icons.Export, "header");
        exportBtn.Click += (_, _) =>
        {
            var m = new ContextMenu();
            var pdf = new MenuItem { Header = "Drucken / PDF-Vorschau", Icon = Look.Icon(Icons.Printer) }; pdf.Click += (_, _) => OnPrint();
            var xl = new MenuItem { Header = "Termine als Excel/CSV …", Icon = Look.Icon(Icons.FileExcel) }; xl.Click += (_, _) => _ = ExportList();
            m.ItemsSource = new[] { pdf, xl };
            m.Open(exportBtn);
        };
        var head = Look.H(8, newBtn, Look.Btn("Heute", Icons.CalendarToday, "header", () => _bar.SetDate(DateUtil.Today)), exportBtn);
        _host = new Border();
        var legend = Legend();
        var body = new DockPanel { Margin = new Thickness(12, 10, 12, 10) };
        DockPanel.SetDock(legend, Dock.Bottom); body.Children.Add(legend);
        body.Children.Add(_host);
        var card = Look.Card(body, "Monatsplanung", Icons.CalendarMonth, head, true, _sum);
        var root = new DockPanel { Margin = new Thickness(18, 14, 14, 10) };
        DockPanel.SetDock(_bar, Dock.Top); root.Children.Add(_bar);
        root.Children.Add(card);
        Content = root;
    }

    Control Legend()
    {
        var p = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        p.Children.Add(new TextBlock { Text = "Legende:", FontWeight = FontWeight.Bold, Margin = new Thickness(4, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center, Foreground = Look.TextBrush });
        foreach (var (_, label, bg, bar) in Categories)
            p.Children.Add(new Border
            {
                Background = Look.B(bg), BorderBrush = Look.B(bar), BorderThickness = new Thickness(3, 0, 0, 0), CornerRadius = new CornerRadius(4), Padding = new Thickness(10, 3), Margin = new Thickness(0, 2, 8, 2),
                Child = new TextBlock { Text = label, FontSize = 12 },
            });
        p.Children.Add(new Border { Background = Look.B(Look.Holiday), CornerRadius = new CornerRadius(4), Padding = new Thickness(10, 3), Margin = new Thickness(8, 2, 8, 2), Child = new TextBlock { Text = "Feiertag", FontSize = 12, Foreground = Look.B("#B3261E") } });
        p.Children.Add(new Border { Background = Look.B(Look.Weekend), CornerRadius = new CornerRadius(4), Padding = new Thickness(10, 3), Margin = new Thickness(0, 2, 8, 2), Child = new TextBlock { Text = "Wochenende", FontSize = 12 } });
        var hint = new TextBlock { Text = "Ziehen = verschieben · Strg+Ziehen = kopieren · Doppelklick auf Tag = Tagesplanung", FontSize = 11.5, Foreground = Look.MutedBrush, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
        p.Children.Add(hint);
        return p;
    }

    public void SetMode(string mode)
    {
        if (!IsBuilt) { _f.Mode = mode; return; }
        _bar.SetMode(mode);
        _ = Reload();
    }

    (DateOnly from, DateOnly to) VisibleRange()
    {
        if (_f.Mode != "month") return _f.Range;
        var first = new DateOnly(_f.Date.Year, _f.Date.Month, 1);
        var start = DateUtil.MondayOf(first);
        var last = first.AddMonths(1).AddDays(-1);
        var end = DateUtil.MondayOf(last).AddDays(6);
        return (start, end);
    }

    public override async Task Reload()
    {
        var (from, to) = VisibleRange();
        var f = DateUtil.Iso(from); var t = DateUtil.Iso(to);
        var appsT = Ui.Load(() => AppState.Svc.GetAppointments(f, t));
        var consT = Ui.Load(() => AppState.Svc.GetConsents(f, t, false), true);
        var apps = await appsT;
        if (apps == null) return;
        _apps = apps.Where(a => _f.Matches(a)).OrderBy(a => a.Date).ThenBy(a => a.Time ?? "99").ToList();
        _consents = (await consT ?? new()).Where(_f.MatchesConsent).Where(c => _f.WorkareaId == null || c.WorkareaId == _f.WorkareaId).OrderBy(c => c.Date).ThenBy(c => c.Time ?? "99").ToList();
        Render();
    }

    void Render()
    {
        var (rf, rt) = _f.Range;
        var inRange = _apps.Where(a => a.DateValue >= rf && a.DateValue <= rt && !Planning.IsCancelled(a)).ToList();
        _sum.Text = $"{inRange.Count} Termine · {inRange.Count(a => a.IsIntervention)} Interventionen · {_consents.Count(c => DateUtil.ParseDate(c.Date) is { } d && d >= rf && d <= rt)} Aufklärungen";
        _host.Child = _f.Mode switch
        {
            "day" => DayView(),
            "week" => WeekView(),
            _ => MonthView(),
        };
    }

    // ------------------------------------------------------------ Monatsansicht
    Control MonthView()
    {
        var (start, end) = VisibleRange();
        int weeks = (end.DayNumber - start.DayNumber + 1) / 7;
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("54," + string.Join(",", Enumerable.Repeat("*", 7))) };
        g.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        for (int i = 0; i < weeks; i++) g.RowDefinitions.Add(new RowDefinition(new GridLength(1, GridUnitType.Star)) { MinHeight = 96 });
        string[] names = { "Mo", "Di", "Mi", "Do", "Fr", "Sa", "So" };
        for (int d = 0; d < 7; d++)
        {
            var h = new Border
            {
                Background = Look.B(d >= 5 ? "#E4EAF2" : "#EEF3F9"), Margin = new Thickness(1), CornerRadius = new CornerRadius(5, 5, 0, 0), Padding = new Thickness(4, 6),
                Child = new TextBlock { Text = names[d], FontWeight = FontWeight.Bold, FontSize = 14, HorizontalAlignment = HorizontalAlignment.Center, Foreground = Look.NavyBrush },
            };
            Grid.SetColumn(h, d + 1); g.Children.Add(h);
        }
        var today = DateUtil.Today;
        var byDay = _apps.GroupBy(a => a.Date).ToDictionary(x => x.Key, x => x.ToList());
        var consByDay = _consents.GroupBy(c => c.Date).ToDictionary(x => x.Key, x => x.ToList());
        for (int w = 0; w < weeks; w++)
        {
            var monday = start.AddDays(7 * w);
            bool curWeek = today >= monday && today <= monday.AddDays(6);
            var kw = new Border
            {
                Background = curWeek ? Look.NavyBrush : Look.B("#EEF3F9"), Margin = new Thickness(1), CornerRadius = new CornerRadius(5),
                Child = new TextBlock { Text = $"KW {DateUtil.IsoWeek(monday)}", FontWeight = FontWeight.Bold, FontSize = 12, Foreground = curWeek ? Brushes.White : Look.NavyBrush, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
                Cursor = new Cursor(StandardCursorType.Hand),
            };
            ToolTip.SetTip(kw, "Wochenansicht öffnen");
            kw.PointerPressed += (_, _) => { _bar.SetMode("week"); _bar.SetDate(monday); };
            Grid.SetRow(kw, w + 1); g.Children.Add(kw);
            for (int d = 0; d < 7; d++)
            {
                var day = monday.AddDays(d);
                var key = DateUtil.Iso(day);
                var cell = DayCell(day, byDay.GetValueOrDefault(key) ?? new(), consByDay.GetValueOrDefault(key) ?? new(), compact: true, curWeek);
                Grid.SetRow(cell, w + 1); Grid.SetColumn(cell, d + 1);
                g.Children.Add(cell);
            }
        }
        return g;
    }

    // ------------------------------------------------------------ Wochenansicht
    Control WeekView()
    {
        var monday = DateUtil.MondayOf(_f.Date);
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions(string.Join(",", Enumerable.Repeat("*", 7))), RowDefinitions = new RowDefinitions("*") };
        var byDay = _apps.GroupBy(a => a.Date).ToDictionary(x => x.Key, x => x.ToList());
        var consByDay = _consents.GroupBy(c => c.Date).ToDictionary(x => x.Key, x => x.ToList());
        for (int d = 0; d < 7; d++)
        {
            var day = monday.AddDays(d);
            var cell = DayCell(day, byDay.GetValueOrDefault(DateUtil.Iso(day)) ?? new(), consByDay.GetValueOrDefault(DateUtil.Iso(day)) ?? new(), compact: false, true);
            Grid.SetColumn(cell, d);
            g.Children.Add(cell);
        }
        return g;
    }

    // ------------------------------------------------------------ Tagesansicht (Tabelle)
    Control DayView()
    {
        if (_dayGrid == null)
        {
            _dayGrid = Planning.CreateGrid("month.day", Planning.Columns(withWorkarea: true), () => DateUtil.Iso(_f.Date), () => _f.WorkareaId, Reload, false);
            _dayGrid.RowAccent = r => Look.C(Categories.First(c => c.key == CategoryOf((Appointment)r)).bar, Look.TextMuted);
        }
        _dayGrid.SetRows(_apps.Where(a => a.DateValue == _f.Date));
        var hol = DateUtil.Holiday(_f.Date);
        var title = new TextBlock { Text = $"{DateUtil.WeekdayLong(_f.Date)}, {DateUtil.De2(_f.Date)}" + (hol is { } h ? $" – {h.name}" : ""), FontSize = 15, FontWeight = FontWeight.Bold, Foreground = hol != null ? Look.B("#B3261E") : Look.NavyBrush, Margin = new Thickness(2, 0, 0, 8) };
        var dp = new DockPanel();
        DockPanel.SetDock(title, Dock.Top); dp.Children.Add(title);
        var cons = _consents.Where(c => c.Date == DateUtil.Iso(_f.Date)).ToList();
        if (cons.Count > 0 && _showConsents.IsChecked == true)
        {
            var list = Look.V(4, cons.Select(c => (Control)Chip(null, c, false)).ToArray());
            var exp = new Expander { Header = $"Aufklärungen ({cons.Count})", Content = list, IsExpanded = true, Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Stretch };
            DockPanel.SetDock(exp, Dock.Bottom); dp.Children.Add(exp);
        }
        (_dayGrid.Parent as Panel)?.Children.Remove(_dayGrid);
        dp.Children.Add(_dayGrid);
        return dp;
    }

    Control DayCell(DateOnly day, List<Appointment> apps, List<Consent> cons, bool compact, bool highlightWeek)
    {
        var today = DateUtil.Today;
        bool inMonth = _f.Mode != "month" || day.Month == _f.Date.Month;
        var hol = DateUtil.Holiday(day);
        bool weekend = DateUtil.IsWeekend(day);
        IBrush bg = hol is { legal: true } ? Look.B(Look.Holiday) : weekend ? Look.B(Look.Weekend) : Brushes.White;
        if (hol is { legal: false }) bg = Look.B("#FDF0F0");
        var active = apps.Where(a => !Planning.IsCancelled(a)).ToList();
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
        var dateText = new TextBlock
        {
            Text = compact ? DateUtil.DeShort(day) : $"{DateUtil.WeekdayLong(day)}\n{DateUtil.DeShort(day)}",
            FontWeight = FontWeight.Bold, FontSize = compact ? 13 : 14, Foreground = day == today ? Look.BlueBrush : inMonth ? Look.TextBrush : Look.MutedBrush,
        };
        if (active.Count > 0)
        {
            var badge = new Border
            {
                Background = Look.B(Look.BlueLight), CornerRadius = new CornerRadius(9), Padding = new Thickness(7, 1), VerticalAlignment = VerticalAlignment.Top,
                Child = new TextBlock { Text = active.Count.ToString(), FontSize = 11, FontWeight = FontWeight.Bold, Foreground = Look.BlueBrush },
            };
            var byArea = active.GroupBy(a => AppState.Md.L(a.WorkareaId)?.Display ?? "ohne Bereich").Select(g => $"{g.Key}: {g.Count()}");
            ToolTip.SetTip(badge, $"{active.Count} Termine ({active.Count(a => a.IsIntervention)} Interventionen)\n" + string.Join("\n", byArea));
            DockPanel.SetDock(badge, Dock.Right); header.Children.Add(badge);
        }
        header.Children.Add(dateText);
        var list = new StackPanel { Spacing = 2 };
        if (hol is { } h)
            list.Children.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 5, Margin = new Thickness(0, 0, 0, 2),
                Children = { Look.Icon(Icons.CalendarStar, 13, Look.B("#B3261E")), new TextBlock { Text = h.name, FontSize = 12, FontWeight = FontWeight.SemiBold, Foreground = Look.B("#B3261E"), TextTrimming = TextTrimming.CharacterEllipsis } },
            });
        var entries = new List<Control>();
        foreach (var a in apps) entries.Add(Chip(a, null, compact));
        if (_showConsents.IsChecked == true) foreach (var c in cons) entries.Add(Chip(null, c, compact));
        // Sortierung nach Uhrzeit über Termine und Aufklärungen
        entries = entries.OrderBy(e => (e.Tag as string) ?? "99").ToList();
        int max = compact ? 4 : int.MaxValue;
        foreach (var e in entries.Take(max)) list.Children.Add(e);
        if (entries.Count > max)
        {
            var more = new TextBlock { Text = $"+ {entries.Count - max} weitere", FontSize = 11.5, Foreground = Look.BlueBrush, FontWeight = FontWeight.SemiBold, Cursor = new Cursor(StandardCursorType.Hand), Margin = new Thickness(4, 1, 0, 0) };
            more.PointerPressed += (_, e) => { e.Handled = true; _bar.SetMode("day"); _bar.SetDate(day); };
            list.Children.Add(more);
        }
        var content = new DockPanel();
        DockPanel.SetDock(header, Dock.Top); content.Children.Add(header);
        content.Children.Add(compact ? list : new ScrollViewer { Content = list, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled });
        var cell = new Border
        {
            Background = bg, Margin = new Thickness(1), CornerRadius = new CornerRadius(4), Padding = new Thickness(6, 5),
            BorderBrush = day == today ? Look.BlueBrush : Look.LineStrongBrush, BorderThickness = new Thickness(day == today ? 2 : 1),
            Opacity = inMonth ? 1 : 0.55, Child = content, ClipToBounds = true,
        };
        if (highlightWeek && compact && !weekend && hol == null) cell.Background = Look.B("#F4F9FF");
        DragDrop.SetAllowDrop(cell, true);
        cell.AddHandler(DragDrop.DragOverEvent, (_, e) =>
        {
            bool ok = Planning.CanPlan && (e.DataTransfer.Contains(SheetGrid.Fmt(Planning.DragFormat)) || e.DataTransfer.Contains(SheetGrid.Fmt(ConsentGrid.DragFormat)));
            e.DragEffects = !ok ? DragDropEffects.None : (e.KeyModifiers & KeyModifiers.Control) != 0 ? DragDropEffects.Copy : DragDropEffects.Move;
            cell.BorderBrush = ok ? Look.B(Look.Accent) : cell.BorderBrush;
            e.Handled = true;
        });
        cell.AddHandler(DragDrop.DragLeaveEvent, (_, _) => cell.BorderBrush = day == today ? Look.BlueBrush : Look.LineStrongBrush);
        cell.AddHandler(DragDrop.DropEvent, async (_, e) =>
        {
            e.Handled = true;
            cell.BorderBrush = day == today ? Look.BlueBrush : Look.LineStrongBrush;
            if (e.DataTransfer.TryGetValue(SheetGrid.Fmt(Planning.DragFormat)) is string p) await Planning.Drop(p, DateUtil.Iso(day), null, (e.KeyModifiers & KeyModifiers.Control) != 0);
            else if (e.DataTransfer.TryGetValue(SheetGrid.Fmt(ConsentGrid.DragFormat)) is string pc) await ConsentGrid.Drop(pc, DateUtil.Iso(day));
        });
        cell.DoubleTapped += async (_, e) =>
        {
            if (e.Handled) return;
            await MainWindow.Instance!.Navigate("day", day);
        };
        cell.ContextRequested += (_, e) =>
        {
            var m = new ContextMenu();
            var items = new List<MenuItem>();
            var open = new MenuItem { Header = "Tagesplanung öffnen", Icon = Look.Icon(Icons.CalendarToday) }; open.Click += async (_, _) => await MainWindow.Instance!.Navigate("day", day);
            items.Add(open);
            if (Planning.CanPlan)
            {
                var add = new MenuItem { Header = $"Neuer Termin am {DateUtil.De2(day)} …", Icon = Look.Icon(Icons.Plus) }; add.Click += (_, _) => _ = NewAt(day);
                items.Add(add);
            }
            var dv = new MenuItem { Header = "Tagesansicht", Icon = Look.Icon(Icons.FormatListBulleted) }; dv.Click += (_, _) => { _bar.SetMode("day"); _bar.SetDate(day); };
            items.Add(dv);
            m.ItemsSource = items;
            m.Open(cell);
            e.Handled = true;
        };
        if (!compact) cell.MinHeight = 360;
        return cell;
    }

    Control Chip(Appointment? a, Consent? c, bool compact)
    {
        string cat = a != null ? CategoryOf(a) : "consent";
        var (_, catLabel, bg, bar) = Categories.First(x => x.key == cat);
        string time = (a?.Time ?? c?.Time) ?? "";
        bool pat = _showPatients.IsChecked == true;
        string label = a != null
            ? (pat && a.PatientShort.Length > 0 ? (compact ? a.LastName : a.PatientShort) + " · " : "") + (a.Label.Length > 0 ? a.Label : "(ohne Angabe)") + (!compact && a.WorkareaId != null ? " – " + AppState.Md.L(a.WorkareaId)?.Display : "")
            : (pat && c!.PatientName.Length > 0 ? c.LastName + " · " : "") + "Aufklärung" + (c!.PlannedIntervention is { Length: > 0 } pi ? " " + pi : "");
        var tb = new TextBlock
        {
            FontSize = compact ? 11.5 : 12, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = compact ? TextWrapping.NoWrap : TextWrapping.Wrap,
            Inlines = new Avalonia.Controls.Documents.InlineCollection
            {
                new Avalonia.Controls.Documents.Run(time.Length > 0 ? time + "  " : "") { FontWeight = FontWeight.SemiBold },
                new Avalonia.Controls.Documents.Run(label),
            },
        };
        if (a != null && Planning.IsCancelled(a)) tb.TextDecorations = TextDecorations.Strikethrough;
        var chip = new Border
        {
            Background = Look.B(bg), BorderBrush = Look.B(bar), BorderThickness = new Thickness(3, 0, 0, 0), CornerRadius = new CornerRadius(3),
            Padding = new Thickness(5, 2, 4, 2), Child = tb, Cursor = new Cursor(StandardCursorType.Hand), Tag = time.Length > 0 ? time : "99",
        };
        string tip;
        if (a != null)
        {
            tip = $"{catLabel}: {a.Label}\n{DateUtil.WeekdayShort(a.DateValue)}, {DateUtil.De2(a.DateValue)} {a.Time}" +
                  (a.PatientName.Length > 0 ? $"\nPatient: {a.PatientName}" + (a.BirthDisplay.Length > 0 ? $" ({a.BirthDisplay})" : "") : "") +
                  (AppState.Md.L(a.WorkareaId) is { } wa ? $"\nRaum: {wa.Name}" : "") + (AppState.Md.L(a.StationId) is { } st ? $"\nStation: {st.Name}" : "") +
                  (AppState.Md.L(a.StatusId) is { } ss ? $"\nStatus: {ss.Name}" : "") + (a.StaffText is { Length: > 0 } sf ? $"\nPersonal: {sf}" : "") +
                  "\n\nKlick: Details · Ziehen: verschieben (Strg: kopieren)";
        }
        else
            tip = $"Aufklärung {c!.Time}\nPatient: {c.PatientName}\nGeplant: {c.PlannedIntervention}\nStatus: {AppState.Md.L(c.StatusId)?.Name}\nAufklärender Arzt: {AppState.Md.S(c.StaffId)?.FullName}";
        ToolTip.SetTip(chip, tip);
        Point? down = null;
        bool dragging = false;
        chip.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(chip).Properties.IsLeftButtonPressed) return;
            down = e.GetPosition(chip); dragging = false; e.Handled = true;
        };
        chip.PointerMoved += async (_, e) =>
        {
            if (down is not { } p0 || dragging || !Planning.CanPlan) return;
            var p = e.GetPosition(chip);
            if (Math.Abs(p.X - p0.X) + Math.Abs(p.Y - p0.Y) < 6) return;
            dragging = true;
            var data = new DataTransfer();
            data.Add(a != null ? DataTransferItem.Create(SheetGrid.Fmt(Planning.DragFormat), a.Id.ToString())
                               : DataTransferItem.Create(SheetGrid.Fmt(ConsentGrid.DragFormat), ConsentGrid.Payload(new[] { c! })));
            try { await DragDrop.DoDragDropAsync(e, data, DragDropEffects.Move | DragDropEffects.Copy); }
            catch (Exception ex) { ErrorLog.Write("Drag&Drop Kalender", ex); }
            down = null;
        };
        chip.PointerReleased += (_, e) =>
        {
            if (down != null && !dragging)
            {
                if (a != null) _ = AppointmentDetail.Open(a.Id);
                else _ = ConsentGrid.Details(c!);
            }
            down = null; e.Handled = true;
        };
        chip.DoubleTapped += (_, e) => e.Handled = true;
        return chip;
    }

    async Task NewAt(DateOnly day)
    {
        await MainWindow.Instance!.Navigate("day", day);
        MainWindow.Instance.GetModule<DayModule>()?.OnNew();
    }

    async Task ExportList()
    {
        var (rf, rt) = _f.Range;
        var g = Planning.CreateGrid("month.export", Planning.Columns(withDate: true, withWorkarea: true), () => DateUtil.Iso(_f.Date), () => null, Reload, false);
        g.SetRows(_apps.Where(a => a.DateValue >= rf && a.DateValue <= rt));
        await Exporter.ExportGrid(g, "Monatsplanung", $"Termine {_f.RangeText}", true);
    }

    public override void OnPrint()
    {
        var range = VisibleRange(); var cons = _showConsents.IsChecked == true ? _consents : new(); var pats = _showPatients.IsChecked == true; var meta = Exporter.Meta($"Monatsplanung {_f.RangeText}");
        _ = Exporter.PrintWith($"Monatsplanung {_f.RangeText}", path => CalendarPdf.Write(path, _f, range, _apps, cons, pats, meta));
    }

    public void Step(int dir) => _bar.Step(dir);
    public override void OnNavigateDate(DateOnly date) { _f.Date = date; if (IsBuilt) _bar.SetDate(date); }
    public override void OnNew() => _ = NewAt(_f.Mode == "day" ? _f.Date : DateUtil.Today);
    public override void FocusSearch() => _bar.FocusSearch();

    /// <summary>Kalenderdruck (A4 quer) – Monats-/Wochenraster mit Einträgen; Tagesansicht als Tabelle.</summary>
    static class CalendarPdf
    {
        public static void Write(string path, PlanFilter f, (DateOnly from, DateOnly to) range, List<Appointment> apps, List<Consent> cons, bool patients, NEOS.Core.Export.PdfMeta meta)
        {
            using var pdf = new NEOS.Core.Export.PdfWriter(path, meta) { TotalPages = 1 };
            var c = pdf.Canvas;
            var b = pdf.Body;
            int days = range.to.DayNumber - range.from.DayNumber + 1;
            int cols = 7, rows = Math.Max(1, days / 7);
            if (f.Mode == "day") { cols = 1; rows = 1; }
            float hdr = 14;
            float cw = b.Width / cols, ch = (b.Height - hdr) / rows;
            using var line = new SkiaSharp.SKPaint { Color = SkiaSharp.SKColor.Parse("#CFDAE7"), Style = SkiaSharp.SKPaintStyle.Stroke, StrokeWidth = 0.6f };
            using var hp = NEOS.Core.Export.PdfWriter.TextPaint(8.5f, true, "#13396E");
            using var dp = NEOS.Core.Export.PdfWriter.TextPaint(8f, true, "#1B2B44");
            using var tp = NEOS.Core.Export.PdfWriter.TextPaint(6.6f, false, "#1B2B44");
            using var hol = NEOS.Core.Export.PdfWriter.TextPaint(6.8f, true, "#B3261E");
            string[] names = { "Montag", "Dienstag", "Mittwoch", "Donnerstag", "Freitag", "Samstag", "Sonntag" };
            for (int i = 0; i < cols; i++)
            {
                var n = f.Mode == "day" ? $"{DateUtil.WeekdayLong(range.from)}, {DateUtil.De2(range.from)}" : names[i];
                c.DrawText(n, b.Left + i * cw + 3, b.Top + 10, hp);
            }
            var byDay = apps.GroupBy(a => a.DateValue).ToDictionary(x => x.Key, x => x.ToList());
            var cByDay = cons.Where(x => DateUtil.ParseDate(x.Date) != null).GroupBy(x => DateUtil.ParseDate(x.Date)!.Value).ToDictionary(x => x.Key, x => x.ToList());
            for (int r = 0; r < rows; r++)
                for (int i = 0; i < cols; i++)
                {
                    var day = range.from.AddDays(r * 7 + i);
                    var rect = new SkiaSharp.SKRect(b.Left + i * cw, b.Top + hdr + r * ch, b.Left + (i + 1) * cw, b.Top + hdr + (r + 1) * ch);
                    var h = DateUtil.Holiday(day);
                    if (h != null || DateUtil.IsWeekend(day))
                        using (var bg = new SkiaSharp.SKPaint { Color = SkiaSharp.SKColor.Parse(h is { legal: true } ? "#FBE3E3" : "#F3F5F8") }) c.DrawRect(rect, bg);
                    c.DrawRect(rect, line);
                    bool other = f.Mode == "month" && day.Month != f.Date.Month;
                    if (f.Mode != "day") c.DrawText(DateUtil.DeShort(day) + (i == 0 ? $"  KW {DateUtil.IsoWeek(day)}" : ""), rect.Left + 3, rect.Top + 9, other ? tp : dp);
                    float y = rect.Top + (f.Mode == "day" ? 4 : 18);
                    if (h is { } hh) { c.DrawText(hh.name, rect.Left + 3, y, hol); y += 8.5f; }
                    var lines = new List<(string time, string text, string color)>();
                    foreach (var a in byDay.GetValueOrDefault(day) ?? new())
                        lines.Add((a.Time ?? "", (patients && a.PatientShort.Length > 0 ? a.PatientShort + " · " : "") + a.Label + (AppState.Md.L(a.WorkareaId) is { } wa ? " – " + wa.Display : ""),
                            Categories.First(x => x.key == CategoryOf(a)).bar));
                    foreach (var co in cByDay.GetValueOrDefault(day) ?? new())
                        lines.Add((co.Time ?? "", (patients && co.PatientName.Length > 0 ? co.LastName + " · " : "") + "Aufklärung " + co.PlannedIntervention, "#F0A030"));
                    int shown = 0;
                    foreach (var (time, text, color) in lines.OrderBy(x => x.time.Length == 0 ? "99" : x.time))
                    {
                        if (y + 8 > rect.Bottom - 7) { c.DrawText($"+ {lines.Count - shown} weitere", rect.Left + 4, rect.Bottom - 3, tp); break; }
                        using (var bp = new SkiaSharp.SKPaint { Color = SkiaSharp.SKColor.Parse(color) }) c.DrawRect(new SkiaSharp.SKRect(rect.Left + 3, y - 5.6f, rect.Left + 4.6f, y + 1.4f), bp);
                        c.DrawText(NEOS.Core.Export.PdfWriter.Fit($"{time} {text}".Trim(), tp, cw - 10), rect.Left + 7, y, tp);
                        y += 8.2f; shown++;
                    }
                }
        }
    }
}
