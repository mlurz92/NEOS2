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

/// <summary>Wochenplan: feste farbige Zeilen, ISO-Kalenderwochen, Mo–Fr mit Datum, mehrzeilige Zellen, Kopieren, Vorlagen, wiederkehrende Einträge (nur aktiviert), Dienstübernahme ohne stilles Überschreiben, Druck A4 quer.</summary>
public sealed class WeekplanModule : ModuleView, IDateNavigable
{
    public override string Key => "weekplan";
    public override string Title => "Wochenplan";
    static INeosService Svc => AppState.Svc;
    static bool CanEdit => AppState.Can(Perm.WeekplanEdit);

    int _year, _week;
    string _view = "week";
    WeekPlan? _plan;
    SheetGrid _grid = null!;
    TextBlock _kw = null!, _kwSub = null!, _cardKw = null!, _cardSub = null!, _status = null!;
    Border _host = null!;
    Action<string>? _setView;
    Control _weekBody = null!;

    sealed class WRow
    {
        public WpRow Row = null!;
        public WpCell?[] Cells = new WpCell?[7];
    }

    public static string RowIcon(string? icon) => icon switch
    {
        "scanner" => Icons.ChartDonut,
        "catheter" => Icons.Needle,
        "supervision" => Icons.AccountMultiple,
        "calendar" => Icons.CalendarBlank,
        "chat" => Icons.ChatOutline,
        "board" => Icons.AccountGroup,
        "conference" => Icons.AccountMultipleOutline,
        "stethoscope" => Icons.Stethoscope,
        "bell" => Icons.BellOutline,
        "phone" => Icons.Phone,
        "note" => Icons.FileDocumentOutline,
        "brain" => Icons.Brain,
        "school" => Icons.School,
        "wrench" => Icons.Wrench,
        _ => Icons.Circle,
    };

    public static readonly (string key, string label)[] RowIcons =
    {
        ("scanner", "CT/MRT"), ("catheter", "Katheter/DSA"), ("supervision", "Supervision"), ("calendar", "Kalender"), ("chat", "Gespräch"), ("board", "Board"),
        ("conference", "Konferenz"), ("stethoscope", "Sprechstunde"), ("bell", "Dienst"), ("phone", "Telefon"), ("note", "Notiz"), ("brain", "Gehirn"), ("school", "Fortbildung"), ("wrench", "Technik"),
    };

    protected override void Build()
    {
        var t = DateUtil.Today;
        _year = DateUtil.IsoWeekYear(t); _week = DateUtil.IsoWeek(t);

        // Obere Leiste (Vorlage)
        _kw = new TextBlock { FontSize = 15, FontWeight = FontWeight.Bold, Foreground = Look.NavyBrush };
        _kwSub = new TextBlock { FontSize = 12, Foreground = Look.MutedBrush };
        var kwBox = new Border
        {
            Background = Brushes.White, BorderBrush = Look.LineStrongBrush, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7), Padding = new Thickness(14, 4), MinWidth = 170,
            Child = new StackPanel { Children = { _kw, _kwSub } }, Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand),
        };
        ToolTip.SetTip(kwBox, "Kalenderwoche über Datum wählen");
        kwBox.PointerPressed += async (_, _) =>
        {
            var d = await Dialogs.PickDate("Kalenderwoche wählen", DateUtil.MondayOfIsoWeek(_year, _week), "Es wird die Kalenderwoche des gewählten Datums angezeigt.");
            if (d != null) Go(d.Value);
        };
        var prev = Look.IconBtn(Icons.ChevronLeft, "Vorherige Woche (Alt+←)", () => Step(-1));
        var next = Look.IconBtn(Icons.ChevronRight, "Nächste Woche (Alt+→)", () => Step(1));
        var seg = Look.Segmented(new[] { ("week", "Woche"), ("month", "Monat") }, _view, v => { _view = v; _ = Reload(); }, out _setView);
        var current = Look.Btn("Aktuelle Woche", Icons.CalendarToday, "secondary", () => Go(DateUtil.Today));
        var copyPrev = Look.Btn("Vorwoche kopieren", Icons.ContentCopy, "secondary", () => _ = CopyPrevious());
        copyPrev.IsVisible = CanEdit;
        var tplBtn = Look.Btn("Vorlage", Icons.LayersOutline, "secondary");
        tplBtn.Click += (_, _) => TemplateMenu(tplBtn);
        tplBtn.IsVisible = CanEdit;
        var print = Look.Btn("Drucken", Icons.Printer, "secondary", OnPrint, "Druckvorschau A4 quer (Strg+P)");
        var export = Look.Btn("Export", Icons.Export, "secondary");
        export.Click += (_, _) => ExportMenu(export);
        var bar = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
        foreach (var c in new Control[] { prev, kwBox, next, seg, current, copyPrev, tplBtn, print, export })
        {
            c.Margin = new Thickness(0, 0, c == prev ? 6 : 12, 6);
            c.VerticalAlignment = VerticalAlignment.Center;
            bar.Children.Add(c);
        }

        _grid = new SheetGrid { GridId = "wp.main", ShrinkToFit = true, AutoHeight = false, RowKey = r => ((WRow)r).Row.RowKey ?? ((WRow)r).Row.Id.ToString(), AllowSort = false, RowHeight = 34, HeaderHeight = 46, FontSize = 13, EmptyText = "Keine Zeilen – bitte eine Wochenplanvorlage anlegen (Einstellungen › Wochenplanvorlagen)." };
        _grid.RowBackground = r => Look.Lighten(Look.C(((WRow)r).Row.Color, Look.Page), 0.15);
        _grid.RowMinHeight = r => ((WRow)r).Row.MinHeight ?? 34;
        _grid.BuildContextMenu = Menu;
        _cardKw = new TextBlock { FontSize = 15, FontWeight = FontWeight.Bold, Foreground = Look.NavyBrush };
        _cardSub = new TextBlock { FontSize = 12, Foreground = Look.MutedBrush };
        _status = new TextBlock { FontSize = 12, Foreground = Look.MutedBrush, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        var kwHead = new Border
        {
            BorderBrush = Look.LineStrongBrush, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7), Padding = new Thickness(12, 5),
            Child = Look.H(10, Look.Icon(Icons.CalendarWeek, 20, Look.BlueBrush), new StackPanel { Children = { _cardKw, _cardSub } }),
        };
        var headRow = new DockPanel { Margin = new Thickness(12, 10, 12, 8) };
        DockPanel.SetDock(kwHead, Dock.Left); headRow.Children.Add(kwHead);
        _status.Margin = new Thickness(16, 0, 0, 0);
        headRow.Children.Add(_status);
        var body = new DockPanel();
        DockPanel.SetDock(headRow, Dock.Top); body.Children.Add(headRow);
        body.Children.Add(new Border { Margin = new Thickness(10, 0, 10, 10), Child = _grid });
        _weekBody = body;
        var headRight = Look.H(8);
        if (CanEdit)
        {
            headRight.Children.Add(Look.Btn("Dienste übernehmen", Icons.AccountClock, "header", () => _ = TransferDuties()));
            headRight.Children.Add(Look.Btn("Wiederkehrende Einträge", Icons.Repeat, "header", () => _ = Recurring()));
        }
        if (AppState.Can(Perm.MasterData))
            headRight.Children.Add(Look.Btn("Vorlagen verwalten", Icons.Cog, "header", async () =>
            {
                await MainWindow.Instance!.Navigate("settings");
                MainWindow.Instance.GetModule<SettingsModule>()?.OpenSection("weekplan");
            }));
        _host = new Border();
        var card = Look.Card(_host, "Wochenplan", Icons.CalendarWeek, headRight);
        var root = new DockPanel { Margin = new Thickness(18, 14, 14, 10) };
        DockPanel.SetDock(bar, Dock.Top); root.Children.Add(bar);
        root.Children.Add(card);
        Content = root;
    }

    void Go(DateOnly d)
    {
        _year = DateUtil.IsoWeekYear(d); _week = DateUtil.IsoWeek(d);
        _ = Reload();
    }

    public void Step(int dir)
    {
        if (_view == "month")
        {
            var m = DateUtil.MondayOfIsoWeek(_year, _week).AddDays(3).AddMonths(dir);
            Go(new DateOnly(m.Year, m.Month, 1).AddDays(3));
            return;
        }
        (_year, _week) = DateUtil.AddWeeks(_year, _week, dir);
        _ = Reload();
    }

    DateOnly Monday => DateUtil.MondayOfIsoWeek(_year, _week);

    void UpdateHeader()
    {
        _kw.Text = $"KW {_week} / {_year}";
        _kwSub.Text = $"{DateUtil.DeShort(Monday)} – {DateUtil.De2(Monday.AddDays(4))}";
        _cardKw.Text = _kw.Text;
        _cardSub.Text = $"{Monday.Day}. {DateUtil.MonthName(Monday.Month)} – {Monday.AddDays(4).Day}. {DateUtil.MonthName(Monday.AddDays(4).Month)} {Monday.AddDays(4).Year}";
    }

    public override async Task Reload()
    {
        UpdateHeader();
        if (_view == "month") { await ShowMonth(); return; }
        var y = _year; var w = _week;
        var plan = await Ui.Load(() => Svc.GetWeek(y, w));
        if (plan == null || y != _year || w != _week) return;
        _plan = plan;
        BuildColumns();
        var rows = plan.Rows.Select(r =>
        {
            var wr = new WRow { Row = r };
            foreach (var c in plan.Cells.Where(c => c.RowId == r.Id && c.Day is >= 0 and < 7)) wr.Cells[c.Day] = c;
            return wr;
        }).ToList();
        _grid.SetRows(rows);
        var filled = plan.Cells.Count(c => !string.IsNullOrWhiteSpace(c.Text));
        _status.Text = plan.Exists
            ? $"Vorlage „{plan.TemplateName}“ · {filled} Einträge" + (plan.Cells.Where(c => c.ModifiedAt != null).OrderByDescending(c => c.ModifiedAt).FirstOrDefault() is { } last ? $" · zuletzt geändert {Fmt(last.ModifiedAt)} von {last.ModifiedBy}" : "")
            : $"Woche noch nicht angelegt – Vorschau aus Vorlage „{plan.TemplateName}“" + (filled > 0 ? $" mit {filled} wiederkehrenden Einträgen" : "") + ". Die Woche wird mit dem ersten Eintrag angelegt.";
        if (_host.Child != _weekBody) _host.Child = _weekBody;
    }

    static string Fmt(string? ts) => ts is { Length: >= 16 } ? $"{ts[8..10]}.{ts[5..7]}. {ts[11..16]}" : ts ?? "";

    void BuildColumns()
    {
        _grid.Columns.Clear();
        bool groups = _plan?.Rows.Any(r => !string.IsNullOrWhiteSpace(r.GroupLabel)) == true;
        _grid.Columns.Add(new SheetColumn
        {
            Key = "group", Header = "", Width = groups ? 124 : 44, Kind = CellKind.ReadOnly, CanHide = false, Bold = true, Sortable = false, Align = TextAlignment.Center,
            Get = r => ((WRow)r).Row.GroupLabel,
            MergeKey = r => ((WRow)r).Row.GroupLabel is { Length: > 0 } g ? "g:" + g : "r:" + ((WRow)r).Row.Id,
            Icon = r => ((WRow)r).Row.GroupLabel is { Length: > 0 } ? Icons.FileDocumentOutline : RowIcon(((WRow)r).Row.Icon),
            IconColor = _ => Look.Navy,
            Foreground = _ => Look.Navy,
        });
        _grid.Columns.Add(new SheetColumn
        {
            Key = "label", Header = "Bereich / Tätigkeit", HeaderAlign = TextAlignment.Center, Width = groups ? 220 : 270, Kind = CellKind.ReadOnly, CanHide = false, Bold = true, Wrap = true, Sortable = false,
            Get = r => ((WRow)r).Row.Label + (((WRow)r).Row.TimeText is { Length: > 0 } tt ? "\n" + tt : ""),
            Foreground = _ => Look.Navy,
        });
        for (int d = 0; d < 5; d++)
        {
            int day = d;
            var date = Monday.AddDays(d);
            var hol = DateUtil.Holiday(date);
            bool today = date == DateUtil.Today;
            _grid.Columns.Add(new SheetColumn
            {
                Key = "d" + d, Header = DateUtil.WeekdayLong(date), HeaderSub = DateUtil.DeShort(date) + (hol is { } h ? " · " + h.name : ""),
                Width = 170, Stretch = 1, Wrap = true, CanHide = false, Sortable = false, Align = TextAlignment.Left, HeaderAlign = TextAlignment.Center,
                ColumnTint = today ? Color.FromArgb(70, 120, 175, 240) : hol is { legal: true } ? Color.FromArgb(80, 240, 150, 150) : null,
                HeaderTint = today ? Color.Parse("#CFE3FA") : hol is { legal: true } ? Color.Parse("#F8D7D7") : null,
                Get = r => ((WRow)r).Cells[day]?.Text,
                Display = r => ((WRow)r).Cells[day]?.Text is { Length: > 0 } tx ? tx : "—",
                Muted = false,
                Foreground = r => ((WRow)r).Cells[day]?.Text is { Length: > 0 } ? null : Look.LineStrong,
                Icon = r => ((WRow)r).Cells[day]?.Source switch { "duty" => Icons.AccountClock, "recurring" => Icons.Repeat, _ => null },
                IconColor = _ => Look.TextMuted,
                Tooltip = r => ((WRow)r).Cells[day] is { } c ? (c.Source switch { "duty" => "Aus Dienstplan übernommen", "recurring" => "Wiederkehrender Eintrag", _ => "Manueller Eintrag" }) + (c.ModifiedBy != null ? $"\n{Fmt(c.ModifiedAt)} · {c.ModifiedBy}" : "") : "Alt+Enter: neue Zeile in der Zelle",
                Editable = _ => CanEdit,
                Set = (r, v) => SetCell((WRow)r, day, v),
            });
        }
        _grid.LoadPrefs();
    }

    async Task<long?> EnsureWeek()
    {
        if (_plan is { Exists: true }) return _plan.Id;
        var y = _year; var w = _week;
        var (ok, id) = await Ui.Save(() => Svc.EnsureWeek(y, w, null));
        if (!ok) return null;
        var plan = await Ui.Load(() => Svc.GetWeek(y, w));
        if (plan == null) return null;
        _plan = plan;
        return id;
    }

    async Task<bool> SetCell(WRow r, int day, string text)
    {
        var key = r.Row.RowKey;
        var label = r.Row.Label;
        var sort = r.Row.SortOrder;
        var weekId = await EnsureWeek();
        if (weekId == null) return false;
        // Nach Neuanlage der Woche: Zeile über Schlüssel/Position der Momentaufnahme finden
        var row = _plan!.Rows.FirstOrDefault(x => x.Id == r.Row.Id) ?? _plan.Rows.FirstOrDefault(x => x.RowKey != null && x.RowKey == key && x.SortOrder == sort) ?? _plan.Rows.FirstOrDefault(x => x.Label == label && x.SortOrder == sort);
        if (row == null) { Toasts.Show("Zeile nicht gefunden – Ansicht wird aktualisiert.", "warn"); await Reload(); return false; }
        var cur = _plan.Cells.FirstOrDefault(c => c.RowId == row.Id && c.Day == day);
        var cell = new WpCell { RowId = row.Id, Day = day, Text = text, Version = cur?.Version ?? 0, Source = "manual" };
        var ok = await Ui.Save(() => Svc.SetWeekCells(weekId.Value, new List<WpCell> { cell }, false));
        if (!ok) { await Reload(); return false; }
        if (r.Row.Id != row.Id) await Reload();
        return true;
    }

    void Menu(SheetGrid.ContextMenuRequest req)
    {
        if (!CanEdit || req.Row is not WRow) return;
        var dayCol = req.Column?.Key is { Length: 2 } k && k[0] == 'd' ? k[1] - '0' : -1;
        if (dayCol >= 0)
        {
            var date = Monday.AddDays(dayCol);
            req.Add($"{DateUtil.WeekdayLong(date)} kopieren nach …", Icons.ContentCopy, () => _ = CopyDay(dayCol));
            req.Add($"{DateUtil.WeekdayLong(date)} leeren …", Icons.Delete, () => _ = ClearDay(dayCol));
            req.Separator();
        }
        req.Add("Woche kopieren nach …", Icons.CalendarSync, () => _ = CopyWeekTo());
    }

    async Task CopyDay(int day)
    {
        if (_plan == null) return;
        var src = Monday.AddDays(day);
        var d = await Dialogs.PickDate($"{DateUtil.WeekdayLong(src)}, {DateUtil.De2(src)} kopieren", src.AddDays(7), "Alle Einträge dieses Tages werden auf den Zieltag übertragen (gleiche Zeilen). Vorhandene Einträge im Ziel werden nur nach Bestätigung überschrieben.");
        if (d == null) return;
        if (DateUtil.IsWeekend(d.Value)) { Toasts.Show("Der Wochenplan umfasst Montag bis Freitag.", "warn"); return; }
        var srcCells = _plan.Rows.Select(r => (r, c: _plan.Cells.FirstOrDefault(c => c.RowId == r.Id && c.Day == day))).Where(x => !string.IsNullOrWhiteSpace(x.c?.Text)).ToList();
        if (srcCells.Count == 0) { Toasts.Show("Der Tag enthält keine Einträge.", "info"); return; }
        int y = DateUtil.IsoWeekYear(d.Value), w = DateUtil.IsoWeek(d.Value), td = (int)d.Value.DayOfWeek - 1;
        var (ok, wid) = await Ui.Save(() => Svc.EnsureWeek(y, w, null));
        if (!ok) return;
        var target = await Ui.Load(() => Svc.GetWeek(y, w));
        if (target == null) return;
        var cells = new List<WpCell>();
        int conflicts = 0;
        foreach (var (r, c) in srcCells)
        {
            var tr = target.Rows.FirstOrDefault(x => x.RowKey != null && x.RowKey == r.RowKey) ?? target.Rows.FirstOrDefault(x => x.Label == r.Label);
            if (tr == null) continue;
            var cur = target.Cells.FirstOrDefault(x => x.RowId == tr.Id && x.Day == td);
            if (!string.IsNullOrWhiteSpace(cur?.Text) && cur.Text != c!.Text) conflicts++;
            cells.Add(new WpCell { RowId = tr.Id, Day = td, Text = c!.Text, Version = cur?.Version ?? 0 });
        }
        if (conflicts > 0 && !await Dialogs.Confirm("Einträge überschreiben?", $"Am Zieltag sind bereits {conflicts} abweichende Einträge vorhanden. Überschreiben?", "Überschreiben", true))
            cells = cells.Where(x => string.IsNullOrWhiteSpace(target.Cells.FirstOrDefault(t => t.RowId == x.RowId && t.Day == td)?.Text)).ToList();
        if (await Ui.Save(() => Svc.SetWeekCells(wid, cells, false))) Toasts.Show($"{cells.Count} Einträge nach {DateUtil.WeekdayShort(d.Value)}, {DateUtil.De2(d.Value)} kopiert.", "ok");
    }

    async Task ClearDay(int day)
    {
        if (_plan is not { Exists: true }) return;
        var cells = _plan.Cells.Where(c => c.Day == day && !string.IsNullOrWhiteSpace(c.Text)).Select(c => new WpCell { RowId = c.RowId, Day = day, Text = null, Version = c.Version }).ToList();
        if (cells.Count == 0) return;
        if (!await Dialogs.Confirm("Tag leeren", $"{cells.Count} Einträge am {DateUtil.WeekdayLong(Monday.AddDays(day))} löschen?", "Leeren", true)) return;
        await Ui.Save(() => Svc.SetWeekCells(_plan.Id, cells, false));
    }

    async Task CopyPrevious()
    {
        var (py, pw) = DateUtil.AddWeeks(_year, _week, -1);
        await DoCopy(py, pw, _year, _week);
    }

    async Task CopyWeekTo()
    {
        var d = await Dialogs.PickDate($"KW {_week}/{_year} kopieren nach", Monday.AddDays(7), "Zielwoche über ein Datum wählen.");
        if (d == null) return;
        await DoCopy(_year, _week, DateUtil.IsoWeekYear(d.Value), DateUtil.IsoWeek(d.Value));
    }

    async Task DoCopy(int sy, int sw, int dy, int dw)
    {
        try
        {
            var n = await Task.Run(() => Svc.CopyWeek(sy, sw, dy, dw, false));
            Toasts.Show($"KW {sw}/{sy} → KW {dw}/{dy}: {n} Einträge kopiert.", "ok");
        }
        catch (NeosException ex) when (ex.Code == "confirm")
        {
            if (!await Dialogs.Confirm("Zielwoche enthält Einträge", ex.Message.Replace(" Überschreiben bestätigen?", "") + "\n\nSollen die vorhandenen Einträge der Zielwoche überschrieben werden?", "Überschreiben", true)) return;
            var (ok, n) = await Ui.Save(() => Svc.CopyWeek(sy, sw, dy, dw, true));
            if (ok) Toasts.Show($"{n} Einträge kopiert (Zielwoche überschrieben).", "ok");
        }
        catch (Exception ex) { Ui.HandleError(ex, false); }
        await Reload();
    }

    async Task TransferDuties()
    {
        var wid = await EnsureWeek();
        if (wid == null) return;
        var (ok, res) = await Ui.Save(() => Svc.TransferDutiesToWeek(wid.Value, false));
        if (!ok || res == null) return;
        if (res.Skipped.Count > 0)
        {
            var list = new TextBlock { Text = string.Join("\n", res.Skipped), TextWrapping = TextWrapping.Wrap, FontSize = 12.5 };
            var r = await Dialogs.Show("Abweichende manuelle Einträge", Look.V(10,
                Look.T($"{res.Written} Einträge aus dem Dienstplan übernommen. Folgende manuelle Einträge weichen vom Dienstplan ab und wurden NICHT überschrieben:", 13),
                new ScrollViewer { Content = list, MaxHeight = 300 }),
                new[] { ("keep", "Manuelle Einträge behalten", "secondary"), ("overwrite", "Mit Dienstplan überschreiben", "danger") }, 680, Icons.AccountClock, "keep");
            if (r == "overwrite")
            {
                var (ok2, res2) = await Ui.Save(() => Svc.TransferDutiesToWeek(wid.Value, true));
                if (ok2) Toasts.Show($"{res2?.Written} Einträge aus dem Dienstplan übernommen.", "ok");
            }
        }
        else Toasts.Show(res.Written > 0 ? $"{res.Written} Einträge aus dem Dienstplan übernommen." : "Wochenplan entspricht bereits dem Dienstplan.", "ok");
        await Reload();
    }

    void TemplateMenu(Control anchor)
    {
        var m = new ContextMenu();
        var items = new List<MenuItem>();
        foreach (var t in AppState.Md.Templates)
        {
            var mi = new MenuItem { Header = $"Zeilen aus „{t.Name}“ übernehmen …" + (t.IsDefault ? " (Standard)" : ""), Icon = Look.Icon(Icons.LayersOutline) };
            var tpl = t;
            mi.Click += async (_, _) =>
            {
                if (!await Dialogs.Confirm("Vorlage anwenden", $"Zeilenstruktur der KW {_week}/{_year} durch die Vorlage „{tpl.Name}“ ersetzen?\n\nEinträge in Zeilen mit gleichem Schlüssel bleiben erhalten; Einträge in entfallenden Zeilen werden gelöscht.", "Anwenden", true)) return;
                var wid = await EnsureWeek();
                if (wid != null && await Ui.Save(() => Svc.ReplaceWeekRows(wid.Value, tpl.Id))) { Toasts.Show("Vorlage angewendet.", "ok"); await Reload(); }
            };
            items.Add(mi);
        }
        if (items.Count == 0) items.Add(new MenuItem { Header = "Keine Vorlagen vorhanden", IsEnabled = false });
        m.ItemsSource = items;
        m.Open(anchor);
    }

    void ExportMenu(Control anchor)
    {
        var m = new ContextMenu();
        var pdf = new MenuItem { Header = "PDF (A4 quer) speichern …", Icon = Look.Icon(Icons.FilePdfBox) };
        pdf.Click += async (_, _) =>
        {
            var path = await Exporter.SaveFile($"Wochenplan_KW{_week:00}_{_year}", "pdf");
            if (path == null) return;
            try { await Task.Run(() => WritePdf(path)); Toasts.Show("PDF gespeichert.", "ok"); _ = Ui.Save(() => Svc.LogExport("Wochenplan", $"KW {_week}/{_year} PDF", false)); }
            catch (Exception ex) { ErrorLog.Write("Wochenplan PDF", ex); Toasts.Show("PDF konnte nicht erstellt werden: " + ex.Message, "error"); }
        };
        var xl = new MenuItem { Header = "Excel-Arbeitsmappe speichern …", Icon = Look.Icon(Icons.FileExcel) };
        xl.Click += async (_, _) =>
        {
            var path = await Exporter.SaveFile($"Wochenplan_KW{_week:00}_{_year}", "xlsx");
            if (path == null) return;
            try { var s = BuildSheet(); await Task.Run(() => Tabular.WriteXlsx(path, new[] { s })); Toasts.Show("Excel-Datei gespeichert.", "ok"); _ = Ui.Save(() => Svc.LogExport("Wochenplan", $"KW {_week}/{_year} XLSX", false)); }
            catch (Exception ex) { ErrorLog.Write("Wochenplan XLSX", ex); Toasts.Show("Export fehlgeschlagen: " + ex.Message, "error"); }
        };
        m.ItemsSource = new[] { pdf, xl };
        m.Open(anchor);
    }

    Sheet BuildSheet()
    {
        var rows = _grid.Rows.OfType<WRow>().ToList();
        var s = new Sheet
        {
            Name = $"KW {_week} {_year}", Title = $"Wochenplan KW {_week} / {_year} ({DateUtil.De2(Monday)} – {DateUtil.De2(Monday.AddDays(4))})", WrapText = true, Landscape = true,
            Headers = new List<string> { "Bereich / Tätigkeit" }.Concat(Enumerable.Range(0, 5).Select(d => $"{DateUtil.WeekdayLong(Monday.AddDays(d))} {DateUtil.DeShort(Monday.AddDays(d))}" + (DateUtil.Holiday(Monday.AddDays(d)) is { } h ? $" ({h.name})" : ""))).ToList(),
            ColumnWidths = new List<double> { 34, 28, 28, 28, 28, 28 },
        };
        foreach (var r in rows)
            s.Rows.Add(new List<string?> { (r.Row.GroupLabel is { Length: > 0 } g ? g + " – " : "") + r.Row.Label + (r.Row.TimeText is { Length: > 0 } t ? "\n" + t : "") }
                .Concat(Enumerable.Range(0, 5).Select(d => r.Cells[d]?.Text)).ToList());
        s.CellColor = (ri, ci) => ri < rows.Count ? rows[ri].Row.Color : null;
        return s;
    }

    void WritePdf(string path)
    {
        var meta = Exporter.Meta($"Wochenplan KW {_week} / {_year}", $"{DateUtil.WeekdayLong(Monday)}, {DateUtil.De2(Monday)} – {DateUtil.WeekdayLong(Monday.AddDays(4))}, {DateUtil.De2(Monday.AddDays(4))}");
        WeekPdf.Write(path, BuildSheet(), meta, Enumerable.Range(0, 5).Select(d => Monday.AddDays(d) == DateUtil.Today).ToArray());
    }

    public override void OnPrint() => _ = Exporter.PrintWith($"Wochenplan KW{_week:00} {_year}", WritePdf);

    async Task Recurring()
    {
        var list = await Ui.Load(() => Svc.GetRecurring());
        if (list == null) return;
        var rows = (_plan?.Rows ?? new()).Where(r => r.RowKey != null).GroupBy(r => r.RowKey!).Select(g => g.First()).ToList();
        string RowName(string key) => rows.FirstOrDefault(r => r.RowKey == key) is { } r ? (r.GroupLabel is { Length: > 0 } g ? g + " – " : "") + r.Label : key;
        string[] days = { "Montag", "Dienstag", "Mittwoch", "Donnerstag", "Freitag" };
        bool canRec = AppState.Can(Perm.WeekplanEdit) || AppState.Can(Perm.MasterData);
        WpRecurring R(object o) => (WpRecurring)o;
        Task<bool> P(WpRecurring x, string f, object? v, object? o) => Ui.Save(() => Svc.Patch("wp_recurring", x.Id, new() { [f] = v }, new() { [f] = o }));
        var g = new SheetGrid { GridId = "wp.rec", Height = 380, RowKey = r => R(r).Id, EmptyText = "Keine wiederkehrenden Einträge", NewRowHint = "Neuer Eintrag – Zeile wählen …" };
        g.Columns.Add(new SheetColumn
        {
            Key = "active", Header = "Aktiv", Width = 54, Kind = CellKind.Bool, Editable = _ => canRec, Get = r => R(r).Active ? "ja" : "nein",
            Set = (r, v) => P(R(r), "active", v is "ja" or "1" or "true" ? 1L : 0L, R(r).Active ? 1L : 0L), HeaderTip = "Nur aktive Einträge werden in neu angelegte Wochen übernommen",
        });
        g.Columns.Add(new SheetColumn
        {
            Key = "row", Header = "Zeile", Width = 230, Kind = CellKind.Choice, OptionsOnly = true, Editable = _ => canRec, Options = _ => rows.Select(r => RowName(r.RowKey!)).ToList(),
            Get = r => RowName(R(r).RowKey),
            Set = (r, v) => { var k = rows.FirstOrDefault(x => RowName(x.RowKey!) == v)?.RowKey; return k == null ? Task.FromResult(false) : P(R(r), "row_key", k, R(r).RowKey); },
        });
        g.Columns.Add(new SheetColumn
        {
            Key = "wd", Header = "Wochentag", Width = 100, Kind = CellKind.Choice, OptionsOnly = true, Editable = _ => canRec, Options = _ => days,
            Get = r => R(r).Weekday is >= 0 and < 5 ? days[R(r).Weekday] : null,
            Set = (r, v) => { var i = Array.IndexOf(days, v); return i < 0 ? Task.FromResult(false) : P(R(r), "weekday", (long)i, (long)R(r).Weekday); },
        });
        g.Columns.Add(new SheetColumn { Key = "text", Header = "Text", Width = 240, Stretch = 1, Wrap = true, Editable = _ => canRec, Get = r => R(r).Text, Set = (r, v) => v.Length == 0 ? Task.FromResult(false) : P(R(r), "text", v, R(r).Text) });
        g.Columns.Add(new SheetColumn
        {
            Key = "int", Header = "Alle n Wochen", Width = 90, Kind = CellKind.Number, Editable = _ => canRec, Get = r => R(r).IntervalWeeks.ToString(),
            Set = (r, v) => int.TryParse(v, out var n) && n is >= 1 and <= 52 ? P(R(r), "interval_weeks", (long)n, (long)R(r).IntervalWeeks) : Task.FromResult(false),
        });
        string? De(string? iso) => DateUtil.ParseDate(iso) is { } d ? DateUtil.De2(d) : null;
        Task<bool> SetD(WpRecurring x, string f, string v, string? cur)
        {
            if (v.Length == 0) return P(x, f, null, cur);
            return DateUtil.ParseDate(v) is { } d ? P(x, f, DateUtil.Iso(d), cur) : Task.FromResult(false);
        }
        g.Columns.Add(new SheetColumn { Key = "start", Header = "Ab", Width = 90, Kind = CellKind.Date, Editable = _ => canRec, Get = r => De(R(r).StartDate), Set = (r, v) => SetD(R(r), "start_date", v, R(r).StartDate) });
        g.Columns.Add(new SheetColumn { Key = "end", Header = "Bis", Width = 90, Kind = CellKind.Date, Editable = _ => canRec, Get = r => De(R(r).EndDate), Set = (r, v) => SetD(R(r), "end_date", v, R(r).EndDate) });
        async Task Refresh() { var l = await Ui.Load(() => Svc.GetRecurring()); if (l != null) g.SetRows(l); }
        if (canRec)
        {
            g.NewRow = async (col, text) =>
            {
                var key = col == "row" ? rows.FirstOrDefault(x => RowName(x.RowKey!) == text)?.RowKey : rows.FirstOrDefault()?.RowKey;
                if (key == null) return null;
                var (ok, id) = await Ui.Save(() => Svc.Insert("wp_recurring", new() { ["row_key"] = key, ["weekday"] = 0L, ["text"] = col == "text" ? text : "(Text eingeben)", ["interval_weeks"] = 1L, ["active"] = 0L }));
                if (!ok) return null;
                var l = await Ui.Load(() => Svc.GetRecurring());
                return l?.FirstOrDefault(x => x.Id == id);
            };
            g.DeleteRows = async rs =>
            {
                if (!await Dialogs.Confirm("Löschen", $"{rs.Count} wiederkehrende(n) Eintrag/Einträge löschen?", "Löschen", true)) return;
                foreach (var r in rs) await Ui.Save(() => Svc.Delete("wp_recurring", R(r).Id));
                await Refresh();
            };
        }
        g.SetRows(list);
        var info = Look.T("Wiederkehrende Einträge werden ausschließlich übernommen, wenn sie aktiv sind – und zwar beim Anlegen einer neuen Woche. Bereits angelegte Wochen bleiben unverändert.", 12.5, FontWeight.Normal, Look.MutedBrush);
        info.TextWrapping = TextWrapping.Wrap;
        await Dialogs.Show("Wiederkehrende Einträge", Look.V(10, info, g), new[] { ("ok", "Schließen", "primary") }, 980, Icons.Repeat);
        await Reload();
    }

    async Task ShowMonth()
    {
        var anchor = DateUtil.MondayOfIsoWeek(_year, _week).AddDays(3);
        var first = new DateOnly(anchor.Year, anchor.Month, 1);
        var last = first.AddMonths(1).AddDays(-1);
        var weeks = new List<(int y, int w)>();
        for (var d = DateUtil.MondayOf(first); d <= last; d = d.AddDays(7)) weeks.Add((DateUtil.IsoWeekYear(d), DateUtil.IsoWeek(d)));
        var plans = new List<WeekPlan>();
        foreach (var (y, w) in weeks)
        {
            var p = await Ui.Load(() => Svc.GetWeek(y, w), true);
            if (p != null) plans.Add(p);
        }
        _status.Text = "";
        var stack = new StackPanel { Spacing = 12, Margin = new Thickness(12) };
        stack.Children.Add(Look.T($"{DateUtil.MonthName(first.Month)} {first.Year}", 17, FontWeight.Bold, Look.NavyBrush));
        foreach (var p in plans)
        {
            var mon = DateUtil.MondayOfIsoWeek(p.IsoYear, p.IsoWeek);
            var g = new SheetGrid { AutoHeight = true, AllowSort = false, FontSize = 11.5, RowHeight = 24, EmptyText = "–" };
            g.Columns.Add(new SheetColumn { Key = "l", Header = "Bereich", Width = 200, Bold = true, Get = r => ((WpRow)r).Label, Foreground = _ => Look.Navy });
            for (int d = 0; d < 5; d++)
            {
                int day = d;
                var date = mon.AddDays(d);
                g.Columns.Add(new SheetColumn
                {
                    Key = "d" + d, Header = $"{DateUtil.WeekdayShort(date)} {DateUtil.DeShort(date)}", Width = 150, Stretch = 1, Wrap = true,
                    ColumnTint = date == DateUtil.Today ? Color.FromArgb(70, 120, 175, 240) : DateUtil.Holiday(date) is { legal: true } ? Color.FromArgb(80, 240, 150, 150) : null,
                    Get = r => p.Cells.FirstOrDefault(c => c.RowId == ((WpRow)r).Id && c.Day == day)?.Text,
                });
            }
            g.RowBackground = r => Look.Lighten(Look.C(((WpRow)r).Color, Look.Page), 0.2);
            g.SetRows(p.Rows.Where(r => p.Cells.Any(c => c.RowId == r.Id && !string.IsNullOrWhiteSpace(c.Text))));
            g.EmptyText = p.Exists ? "Keine Einträge" : "Woche noch nicht angelegt";
            var open = Look.Btn($"KW {p.IsoWeek} öffnen", Icons.CalendarWeek, "ghost", () => { _year = p.IsoYear; _week = p.IsoWeek; _view = "week"; _setView?.Invoke("week"); _ = Reload(); });
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
            DockPanel.SetDock(open, Dock.Right); head.Children.Add(open);
            head.Children.Add(Look.T($"KW {p.IsoWeek} · {DateUtil.DeShort(mon)} – {DateUtil.De2(mon.AddDays(4))}", 14, FontWeight.Bold, Look.BlueBrush));
            stack.Children.Add(new Border { BorderBrush = Look.LineStrongBrush, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(10), Child = Look.V(4, head, g) });
        }
        _host.Child = new ScrollViewer { Content = stack };
    }

    public override void OnNavigateDate(DateOnly date) { _year = DateUtil.IsoWeekYear(date); _week = DateUtil.IsoWeek(date); if (IsBuilt) _ = Reload(); }
    public override void FocusSearch() { }
}

/// <summary>Druckbild Wochenplan: A4 quer, farbige Zeilen, heutiger Tag hervorgehoben, automatische Zeilenhöhe.</summary>
public static class WeekPdf
{
    public static void Write(string path, Sheet s, PdfMeta meta, bool[] todayCols)
    {
        meta.Landscape = true;
        using var pdf = new PdfWriter(path, meta) { TotalPages = 1 };
        var c = pdf.Canvas;
        var b = pdf.Body;
        float firstW = b.Width * 0.2f, dayW = (b.Width - firstW) / 5f;
        using var hp = PdfWriter.TextPaint(9, true, "#FFFFFF");
        using var lp = PdfWriter.TextPaint(8.2f, true, "#13396E");
        using var tp = PdfWriter.TextPaint(8.2f, false, "#1B2B44");
        using var grid = new SkiaSharp.SKPaint { Color = SkiaSharp.SKColor.Parse("#C4D0DE"), Style = SkiaSharp.SKPaintStyle.Stroke, StrokeWidth = 0.6f };
        using var hdr = new SkiaSharp.SKPaint { Color = SkiaSharp.SKColor.Parse("#1F5FA8") };
        float lineH = 10.5f, pad = 3.5f, y = b.Top, hh = 26;
        c.DrawRect(new SkiaSharp.SKRect(b.Left, y, b.Right, y + hh), hdr);
        for (int i = 0; i < s.Headers.Count; i++)
        {
            float x = i == 0 ? b.Left : b.Left + firstW + (i - 1) * dayW;
            float w = i == 0 ? firstW : dayW;
            if (i > 0 && todayCols.Length >= i && todayCols[i - 1]) using (var tpaint = new SkiaSharp.SKPaint { Color = SkiaSharp.SKColor.Parse("#2F6FC0") }) c.DrawRect(new SkiaSharp.SKRect(x, y, x + w, y + hh), tpaint);
            var lines = PdfWriter.Wrap(s.Headers[i], hp, w - 2 * pad);
            for (int l = 0; l < Math.Min(2, lines.Count); l++) c.DrawText(lines[l], x + pad, y + 10 + l * 10, hp);
        }
        y += hh;
        // Zeilenhöhen berechnen; bei Platzmangel Schrift verkleinern
        float scale = 1f;
        List<float> heights;
        while (true)
        {
            tp.TextSize = 8.2f * scale; lp.TextSize = 8.2f * scale;
            float lh = lineH * scale;
            heights = s.Rows.Select(r => Math.Max(14 * scale, r.Select((v, i) => PdfWriter.Wrap(v, i == 0 ? lp : tp, (i == 0 ? firstW : dayW) - 2 * pad).Count).Max() * lh + 2 * pad)).ToList();
            if (heights.Sum() <= b.Bottom - y || scale < 0.62f) break;
            scale -= 0.06f;
        }
        for (int r = 0; r < s.Rows.Count; r++)
        {
            float h = heights[r];
            var col = s.CellColor?.Invoke(r, 0);
            if (col != null && SkiaSharp.SKColor.TryParse(col, out var rc)) using (var bp = new SkiaSharp.SKPaint { Color = rc }) c.DrawRect(new SkiaSharp.SKRect(b.Left, y, b.Right, y + h), bp);
            for (int i = 0; i < s.Rows[r].Count; i++)
            {
                float x = i == 0 ? b.Left : b.Left + firstW + (i - 1) * dayW;
                float w = i == 0 ? firstW : dayW;
                if (i > 0 && todayCols.Length >= i && todayCols[i - 1]) using (var tpaint = new SkiaSharp.SKPaint { Color = new SkiaSharp.SKColor(47, 111, 192, 28) }) c.DrawRect(new SkiaSharp.SKRect(x, y, x + w, y + h), tpaint);
                var lines = PdfWriter.Wrap(s.Rows[r][i] ?? (i == 0 ? "" : "—"), i == 0 ? lp : tp, w - 2 * pad);
                for (int l = 0; l < lines.Count; l++) c.DrawText(lines[l], x + pad, y + pad + 7.5f * scale + l * lineH * scale, i == 0 ? lp : tp);
                c.DrawRect(new SkiaSharp.SKRect(x, y, x + w, y + h), grid);
            }
            y += h;
            if (y > b.Bottom) break;
        }
    }
}
