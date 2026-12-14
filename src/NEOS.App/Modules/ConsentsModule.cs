using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using NEOS.App.Shell;
using NEOS.App.UI;
using NEOS.Core.Models;
using NEOS.Core.Services;
using NEOS.Core.Util;

namespace NEOS.App.Modules;

/// <summary>Gemeinsame Tabellenlogik für Aufklärungen (Modul Aufklärungen und Karte in der Übersicht).</summary>
public static class ConsentGrid
{
    static INeosService Svc => AppState.Svc;
    static MasterData Md => AppState.Md;
    public const string DragFormat = "application/x-neos-consents";
    public static bool CanEdit => AppState.Can(Perm.Plan);
    static Consent C(object r) => (Consent)r;

    public static Task<bool> Patch(Consent c, string field, object? value, object? original) =>
        Ui.Save(() => Svc.Patch("consents", c.Id, new() { [field] = value }, new() { [field] = original }));

    static IReadOnlyList<string> RoomOpts() => Md.Of(Cat.Workarea).Concat(Md.Of(Cat.Room)).Select(l => l.Display).Distinct().ToList();

    static Lookup? ResolveRoom(string text) => Planning.ResolveLookup(Cat.Workarea, text) ?? Planning.ResolveLookup(Cat.Room, text);

    public static bool IsDone(Consent c) => Md.L(c.StatusId)?.Has(LookupFlags.Done) == true;

    public static List<SheetColumn> Columns(bool withDate, bool overview)
    {
        bool Ed(object r) => CanEdit;
        var cols = new List<SheetColumn>();
        if (withDate)
            cols.Add(new SheetColumn
            {
                Key = "date", Header = "Datum", Width = 76, Kind = CellKind.Date, Bold = true, CanHide = false, Editable = Ed,
                Get = r => DateUtil.ParseDate(C(r).Date) is { } d ? DateUtil.DeShort(d) : C(r).Date,
                SortKey = r => C(r).Date + (C(r).Time ?? "99"),
                Tooltip = r => DateUtil.ParseDate(C(r).Date) is { } d ? $"{DateUtil.WeekdayLong(d)}, {DateUtil.De2(d)}" : null,
                Set = async (r, v) =>
                {
                    var d = DateUtil.ParseDate(v);
                    if (d is null) { Toasts.Show("Ungültiges Datum (TT.MM.JJJJ).", "warn"); return false; }
                    return await Patch(C(r), "date", DateUtil.Iso(d.Value), C(r).Date);
                },
            });
        cols.Add(new SheetColumn
        {
            Key = "time", Header = "Zeit", Width = 58, Kind = CellKind.Time, CanHide = false, Editable = Ed, Get = r => C(r).Time,
            SortKey = r => C(r).Date + (C(r).Time ?? "99"),
            Set = async (r, v) =>
            {
                string? t = null;
                if (v.Length > 0)
                {
                    var p = DateUtil.ParseTime(v);
                    if (p is null) { Toasts.Show("Ungültige Uhrzeit (z. B. 8, 830, 8:30).", "warn"); return false; }
                    t = p.Value.ToString("HH:mm");
                }
                return await Patch(C(r), "time", t, C(r).Time);
            }
        });
        cols.Add(new SheetColumn
        {
            Key = "patient", Header = "Patient", Width = overview ? 160 : 200, CanHide = false, Editable = Ed,
            Get = r => C(r).PatientName.Length > 0 ? C(r).PatientName : null,
            Display = r => C(r).PatientName.Length == 0 ? null : C(r).PatientName + (C(r).BirthShort.Length > 0 ? $" ({C(r).BirthShort})" : ""),
            Tooltip = r => C(r).PatientName.Length == 0 ? "Eingabe: Nachname, Vorname (Geburtsdatum)" : C(r).PatientName + (C(r).BirthDate is { Length: 10 } b ? $"\nGeb.: {b[8..10]}.{b[5..7]}.{b[..4]}" : ""),
            Set = async (r, v) =>
            {
                if (v.Length == 0 && C(r).PatientId != null && !await Dialogs.Confirm("Patient entfernen", "Patientenzuordnung dieser Aufklärung aufheben?", "Aufheben")) return false;
                return await Ui.Save(() => Svc.SetConsentPatientByText(C(r).Id, v));
            },
        });
        cols.Add(new SheetColumn
        {
            Key = "station", Header = "Station", Width = 84, Kind = CellKind.Choice, OptionsOnly = true, Editable = Ed,
            Get = r => Planning.LookupText(C(r).StationId), Pill = r => Planning.PillOf(C(r).StationId), Options = _ => Planning.Opts(Cat.Station),
            Set = (r, v) => SetLookup(C(r), "station_id", Cat.Station, v, C(r).StationId),
        });
        cols.Add(new SheetColumn
        {
            Key = "planned", Header = "Geplante Intervention", Width = overview ? 170 : 200, Kind = CellKind.Multi, Separators = "+;", Editable = Ed,
            Get = r => C(r).PlannedIntervention, Options = Planning.ActivityOpts,
            Tooltip = r => C(r).AppointmentDate is { } ad && DateUtil.ParseDate(ad) is { } d ? $"Verknüpfter Termin: {DateUtil.WeekdayShort(d)}, {DateUtil.De2(d)} {C(r).AppointmentTime}" : null,
            Icon = r => C(r).AppointmentId != null ? Icons.Link : null,
            Set = (r, v) => Patch(C(r), "planned_intervention", v.Length == 0 ? null : v, C(r).PlannedIntervention),
        });
        cols.Add(new SheetColumn
        {
            Key = "room", Header = "Raum / Bereich", Width = 104, Kind = CellKind.Choice, OptionsOnly = true, Editable = Ed,
            Get = r => Planning.LookupText(C(r).WorkareaId), Options = _ => RoomOpts(),
            Set = async (r, v) =>
            {
                long? id = null;
                if (v.Length > 0) { var l = ResolveRoom(v); if (l == null) { Toasts.Show("Bitte Raum/Bereich aus der Liste wählen.", "warn"); return false; } id = l.Id; }
                return id == C(r).WorkareaId || await Patch(C(r), "workarea_id", id, C(r).WorkareaId);
            },
        });
        cols.Add(new SheetColumn
        {
            Key = "staff", Header = "Aufklärender Arzt", Width = 120, Kind = CellKind.Choice, OptionsOnly = true, Editable = Ed,
            Get = r => Md.S(C(r).StaffId)?.Display, Options = _ => Planning.StaffOpts(),
            Tooltip = r => Md.S(C(r).StaffId)?.FullName,
            Set = async (r, v) =>
            {
                long? id = null;
                if (v.Length > 0) { var s = Md.FindStaff(v); if (s == null) { Toasts.Show("Unbekannter Mitarbeiter.", "warn"); return false; } id = s.Id; }
                return id == C(r).StaffId || await Patch(C(r), "staff_id", id, C(r).StaffId);
            },
        });
        cols.Add(new SheetColumn
        {
            Key = "status", Header = "Status", Width = 96, Kind = CellKind.Choice, OptionsOnly = true, Editable = Ed, Align = TextAlignment.Center,
            Get = r => Planning.LookupText(C(r).StatusId), Pill = r => Planning.PillOf(C(r).StatusId), Options = _ => Planning.Opts(Cat.ConsentStatus),
            Set = (r, v) => SetLookup(C(r), "status_id", Cat.ConsentStatus, v, C(r).StatusId),
        });
        cols.Add(new SheetColumn
        {
            Key = "category", Header = "Kategorie", Width = 140, Kind = CellKind.Choice, OptionsOnly = true, Editable = Ed, Visible = false,
            Get = r => Planning.LookupText(C(r).CategoryId), Options = _ => Planning.Opts(Cat.ConsentCategory),
            Set = (r, v) => SetLookup(C(r), "category_id", Cat.ConsentCategory, v, C(r).CategoryId),
        });
        cols.Add(new SheetColumn
        {
            Key = "notes", Header = "Bemerkungen", Width = 170, Stretch = 1, Editable = Ed, Get = r => C(r).Notes,
            Set = (r, v) => Patch(C(r), "notes", v.Length == 0 ? null : v, C(r).Notes),
        });
        cols.Add(new SheetColumn { Key = "more", Header = "", Width = 30, MinWidth = 30, Kind = CellKind.Action, ActionIcon = Icons.DotsHorizontal, CanHide = false, Sortable = false });
        return cols;
    }

    static async Task<bool> SetLookup(Consent c, string field, string cat, string text, long? current)
    {
        long? id = null;
        if (text.Length > 0)
        {
            var l = Planning.ResolveLookup(cat, text);
            if (l == null) { Toasts.Show($"„{text}“ ist kein gültiger Eintrag. Bitte aus der Liste wählen (Alt+↓).", "warn"); return false; }
            id = l.Id;
        }
        return id == current || await Patch(c, field, id, current);
    }

    public static SheetGrid Create(string id, bool withDate, bool overview, Func<string> newDate, Func<Task> reload)
    {
        var g = new SheetGrid { GridId = id, AutoHeight = overview, RowKey = r => C(r).Id, EmptyText = "Keine Aufklärungen geplant", NewRowHint = "Neue Aufklärung – hier direkt eintippen …" };
        g.Columns.AddRange(Columns(withDate, overview));
        g.LoadPrefs();
        g.RowMuted = r => IsDone(C(r)) && overview;
        g.RowAccent = r => Planning.Hex(Md.L(C(r).StationId)?.TextColor ?? Md.L(C(r).StationId)?.Color);
        g.RowOpen = r => _ = Details(C(r));
        g.BuildContextMenu = req => Menu(req, reload);
        foreach (var c in g.Columns.Where(c => c.Key == "more")) c.Click = (r, ctl) => _ = Details(C(r));
        if (CanEdit)
        {
            g.DeleteRows = DeleteRows;
            g.DeleteRowsLabel = "Aufklärung(en) löschen …";
            g.NewRow = async (colKey, text) =>
            {
                var co = new Consent { Date = newDate() };
                if (colKey == "time") { var t = DateUtil.ParseTime(text); if (t is null) { Toasts.Show("Ungültige Uhrzeit.", "warn"); return null; } co.Time = t.Value.ToString("HH:mm"); }
                if (colKey == "date") { var d = DateUtil.ParseDate(text); if (d is null) { Toasts.Show("Ungültiges Datum.", "warn"); return null; } co.Date = DateUtil.Iso(d.Value); }
                var (ok, nid) = await Ui.Save(() => Svc.CreateConsent(co));
                if (!ok) return null;
                var created = (await Ui.Load(() => Svc.GetConsents(co.Date, co.Date, false)))?.FirstOrDefault(x => x.Id == nid);
                if (created == null) return null;
                if (colKey is not ("time" or "date") && g.Columns.FirstOrDefault(c => c.Key == colKey) is { Set: { } set } col)
                {
                    if (!await set(created, text)) Toasts.Show($"Aufklärung angelegt, Eingabe im Feld „{col.Header}“ jedoch nicht übernommen.", "warn");
                    created = (await Ui.Load(() => Svc.GetConsents(co.Date, co.Date, false)))?.FirstOrDefault(x => x.Id == nid) ?? created;
                }
                return created;
            };
            g.DragFormat = DragFormat;
            g.DragPayload = rows => Payload(rows.OfType<Consent>());
            g.DropPayload = async (payload, _, copy) => await Drop(payload, newDate());
        }
        return g;
    }

    /// <summary>Ablage per Drag-and-drop. Nutzlast: „id:datum“ je Aufklärung (Datum als Originalwert für die Konfliktprüfung).</summary>
    public static async Task Drop(string payload, string date)
    {
        if (!CanEdit) return;
        int n = 0;
        foreach (var part in payload.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = part.Split(':');
            if (kv.Length != 2 || !long.TryParse(kv[0], out var id) || kv[1] == date) continue;
            if (await Ui.Save(() => Svc.Patch("consents", id, new() { ["date"] = date }, new() { ["date"] = kv[1] }))) n++;
        }
        if (n > 0) Toasts.Show($"{n} Aufklärung(en) auf {DateUtil.De2(DateOnly.ParseExact(date, "yyyy-MM-dd"))} verschoben.", "ok");
    }

    public static string Payload(IEnumerable<Consent> rows) => string.Join(",", rows.Select(c => $"{c.Id}:{c.Date}"));

    static void Menu(SheetGrid.ContextMenuRequest req, Func<Task> reload)
    {
        if (req.Row is not Consent c) return;
        var sel = req.SelectedRows.OfType<Consent>().ToList();
        if (sel.Count == 0) sel.Add(c);
        if (CanEdit)
        {
            var st = req.Sub("Status setzen", Icons.Flag);
            st.ItemsSource = Md.Of(Cat.ConsentStatus).Select(l =>
            {
                var mi = new MenuItem { Header = l.Name, Icon = Look.Dot(l.Color) };
                mi.Click += async (_, _) => { foreach (var x in sel) await Patch(x, "status_id", l.Id, x.StatusId); };
                return mi;
            }).ToList();
            req.Add("Auf Datum verschieben …", Icons.CalendarRange, async () =>
            {
                var d = await Dialogs.PickDate("Aufklärung verschieben", DateOnly.ParseExact(c.Date, "yyyy-MM-dd"));
                if (d == null) return;
                foreach (var x in sel) await Patch(x, "date", DateUtil.Iso(d.Value), x.Date);
            });
            req.Separator();
        }
        if (c.AppointmentId is { } aid)
            req.Add("Verknüpften Termin öffnen …", Icons.Link, () => _ = AppointmentDetail.Open(aid));
        if (c.PatientId is { } pid && AppState.Can(Perm.PatientsView))
            req.Add("Patient öffnen", Icons.Account, async () =>
            {
                await MainWindow.Instance!.Navigate("patients");
                MainWindow.Instance.GetModule<PatientsModule>()?.SelectPatient(pid);
            });
        req.Add("Änderungsverlauf …", Icons.History, () => _ = Planning.ShowHistory("consents", c.Id, $"Aufklärung {c.PatientName} ({c.Date})"));
    }

    static async Task DeleteRows(IReadOnlyList<object> rows)
    {
        var list = rows.OfType<Consent>().ToList();
        if (list.Count == 0) return;
        var t = list.Count == 1 ? $"Aufklärung „{list[0].PatientName} – {list[0].PlannedIntervention}“ löschen?" : $"{list.Count} Aufklärungen löschen?";
        if (!await Dialogs.Confirm("Aufklärung löschen", t + "\n\nDer Vorgang wird im Änderungsprotokoll festgehalten.", "Löschen", true)) return;
        int n = 0;
        foreach (var c in list) if (await Ui.Save(() => Svc.Delete("consents", c.Id))) n++;
        if (n > 0) Toasts.Show($"{n} Aufklärung(en) gelöscht.", "ok");
    }

    /// <summary>Detailansicht/Bearbeitung einer Aufklärung als Formular.</summary>
    public static async Task Details(Consent c)
    {
        var cols = Columns(true, false).Where(x => x.Kind != CellKind.Action).ToList();
        var panel = new Grid { ColumnDefinitions = new ColumnDefinitions("150,*"), RowSpacing = 8, ColumnSpacing = 10 };
        int row = 0;
        foreach (var col in cols)
        {
            panel.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var lbl = new TextBlock { Text = col.Header, Foreground = Look.MutedBrush, FontWeight = FontWeight.SemiBold, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetRow(lbl, row); panel.Children.Add(lbl);
            Control input;
            var editable = col.IsEditable(c);
            if (col.Kind == CellKind.Choice && col.OptionsOnly)
            {
                var opts = new[] { "" }.Concat(col.Options?.Invoke(c) ?? Array.Empty<string>()).ToList();
                var cb = new ComboBox { ItemsSource = opts, SelectedItem = col.Get(c) ?? "", IsEnabled = editable, HorizontalAlignment = HorizontalAlignment.Stretch };
                var colRef = col;
                cb.SelectionChanged += async (_, _) => { if (cb.SelectedItem is string s && s != (colRef.Get(c) ?? "") && colRef.Set != null) await colRef.Set(c, s); };
                input = cb;
            }
            else
            {
                var tb = new TextBox { Text = col.Get(c) ?? "", IsReadOnly = !editable, AcceptsReturn = col.Key == "notes", TextWrapping = TextWrapping.Wrap, MinHeight = col.Key == "notes" ? 70 : 0 };
                var colRef = col;
                tb.LostFocus += async (_, _) => { var v = (tb.Text ?? "").Trim(); if (v != (colRef.Get(c) ?? "") && colRef.Set != null) await colRef.Set(c, v); };
                input = tb;
            }
            Grid.SetRow(input, row); Grid.SetColumn(input, 1); panel.Children.Add(input);
            row++;
        }
        await Dialogs.Show("Aufklärung – " + (c.PatientName.Length > 0 ? c.PatientName : "ohne Patient"), panel, new[] { ("ok", "Schließen", "primary") }, 620, Icons.ShieldCheckOutline);
    }
}

/// <summary>Modul Aufklärungen: Tages-/Wochen-/Monatsliste, offene Aufklärungen, fehlende Aufklärungen zu geplanten Interventionen.</summary>
public sealed class ConsentsModule : ModuleView, IDateNavigable
{
    public override string Key => "consents";
    public override string Title => "Aufklärungen";
    readonly PlanFilter _f = new() { Mode = "week" };
    PlanBar _bar = null!;
    SheetGrid _grid = null!;
    SheetGrid _missing = null!;
    CheckBox _onlyPending = null!;
    TextBlock _missingTitle = null!;
    StackPanel _summary = null!;
    Border _missingCard = null!;

    protected override void Build()
    {
        _onlyPending = new CheckBox { Content = "Nur offene Aufklärungen", IsChecked = Prefs.Get("consents.pending") == "1", VerticalAlignment = VerticalAlignment.Center };
        _onlyPending.IsCheckedChanged += (_, _) => { Prefs.Set("consents.pending", _onlyPending.IsChecked == true ? "1" : "0"); _ = Reload(); };
        _bar = new PlanBar(_f, new[] { "day", "week", "month" }, new[] { "station", "staff" }, true, _onlyPending);
        _bar.Changed += () => _ = Reload();
        _grid = ConsentGrid.Create("consents.main", true, false, () => DateUtil.Iso(_f.Mode == "day" ? _f.Date : _f.Range.from <= DateUtil.Today && DateUtil.Today <= _f.Range.to ? DateUtil.Today : _f.Range.from), Reload);
        _summary = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        var newBtn = Look.Btn("Neue Aufklärung", Icons.Plus, "header", () => _grid.FocusNewRow("patient"));
        newBtn.IsVisible = ConsentGrid.CanEdit;
        var main = Look.Card(_grid, "Aufklärungen", Icons.ShieldCheckOutline, Look.H(8, Look.IconBtn(Icons.FileExcel, "Als Excel exportieren", () => _ = Export(), "onblue"), newBtn), true, _summary);

        // Interventionen ohne erledigte Aufklärung
        _missing = new SheetGrid { GridId = "consents.missing", AutoHeight = true, RowKey = r => ((Appointment)r).Id, EmptyText = "Alle geplanten Interventionen der nächsten 14 Tage haben eine Aufklärung." };
        _missing.Columns.Add(new SheetColumn { Key = "date", Header = "Datum", Width = 90, Bold = true, Get = r => DateUtil.WeekdayShort(((Appointment)r).DateValue) + " " + DateUtil.DeShort(((Appointment)r).DateValue), SortKey = r => ((Appointment)r).Date + ((Appointment)r).Time });
        _missing.Columns.Add(new SheetColumn { Key = "time", Header = "Zeit", Width = 56, Get = r => ((Appointment)r).Time });
        _missing.Columns.Add(new SheetColumn { Key = "patient", Header = "Patient", Width = 190, Get = r => ((Appointment)r).PatientShort });
        _missing.Columns.Add(new SheetColumn { Key = "station", Header = "Station", Width = 84, Get = r => Planning.LookupText(((Appointment)r).StationId), Pill = r => Planning.PillOf(((Appointment)r).StationId) });
        _missing.Columns.Add(new SheetColumn { Key = "label", Header = "Intervention", Width = 220, Get = r => ((Appointment)r).Label });
        _missing.Columns.Add(new SheetColumn { Key = "workarea", Header = "Raum", Width = 70, Get = r => Planning.LookupText(((Appointment)r).WorkareaId) });
        _missing.Columns.Add(new SheetColumn { Key = "consent", Header = "Aufklärungsstatus", Width = 120, Get = r => Planning.LookupText(((Appointment)r).ConsentStatusId) ?? "nicht erfasst", Pill = r => Planning.PillOf(((Appointment)r).ConsentStatusId) });
        _missing.Columns.Add(new SheetColumn
        {
            Key = "action", Header = "", Width = 36, Kind = CellKind.Action, ActionIcon = Icons.CalendarPlus, Sortable = false, HeaderTip = "Aufklärung anlegen",
            Click = async (r, ctl) =>
            {
                if (!ConsentGrid.CanEdit) { Toasts.Show("Keine Planungsberechtigung.", "warn"); return; }
                var (ok, _) = await Ui.Save(() => AppState.Svc.CreateConsentForAppointment(((Appointment)r).Id));
                if (ok) Toasts.Show("Aufklärung angelegt (Vortag der Intervention).", "ok");
            }
        });
        _missing.LoadPrefs();
        _missing.RowOpen = r => _ = AppointmentDetail.Open(((Appointment)r).Id);
        _missing.RowAccent = r => Planning.StationAccent((Appointment)r);
        _missingTitle = new TextBlock();
        _missingCard = Look.Card(_missing, "Interventionen ohne Aufklärung (nächste 14 Tage)", Icons.AlertCircle, null, false);

        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), Margin = new Thickness(18, 14, 18, 14) };
        layout.Children.Add(_bar);
        Grid.SetRow(main, 1); layout.Children.Add(main);
        _missingCard.Margin = new Thickness(0, 12, 0, 0);
        _missingCard.MaxHeight = 300;
        Grid.SetRow(_missingCard, 2); layout.Children.Add(_missingCard);
        Content = layout;
    }

    public override async Task Reload()
    {
        var (from, to) = _f.Range;
        var pending = _onlyPending.IsChecked == true;
        var data = await Ui.Load(() => AppState.Svc.GetConsents(DateUtil.Iso(from), DateUtil.Iso(to), pending));
        if (data == null) return;
        var rows = data.Where(_f.MatchesConsent).OrderBy(c => c.Date).ThenBy(c => c.Time ?? "99").ToList();
        _grid.SetRows(rows);
        _summary.Children.Clear();
        foreach (var g in rows.GroupBy(c => c.StatusId).OrderBy(g => AppState.Md.L(g.Key)?.SortOrder ?? 99))
        {
            var l = AppState.Md.L(g.Key);
            _summary.Children.Add(Look.Pill($"{l?.Name ?? "ohne Status"}: {g.Count()}", l?.Color, l?.TextColor));
        }
        if (AppState.Can(Perm.PatientsView))
        {
            var t0 = DateUtil.Today;
            var ints = await Ui.Load(() => AppState.Svc.GetInterventions(DateUtil.Iso(t0), DateUtil.Iso(t0.AddDays(14))), true) ?? new();
            var missing = ints.Where(a => !Planning.IsCancelled(a) && a.ConsentId == null && AppState.Md.L(a.ConsentStatusId)?.Has(LookupFlags.Done) != true)
                .OrderBy(a => a.Date).ThenBy(a => a.Time ?? "99").ToList();
            _missing.SetRows(missing);
            _missingCard.IsVisible = true;
        }
    }

    async Task Export()
    {
        var rows = _grid.Rows.OfType<Consent>().ToList();
        await Exporter.ExportGrid(_grid, "Aufklärungen", $"Aufklärungen {_f.RangeText}", true);
        AppState.Svc.LogExport("Aufklärungen", $"{rows.Count} Zeilen, {_f.RangeText}", true);
    }

    public void Step(int dir) => _bar.Step(dir);
    public override void OnNavigateDate(DateOnly date) { _f.Date = date; if (IsBuilt) _bar.SetDate(date); }
    public override void OnNew() => _grid.FocusNewRow("patient");
    public override void FocusSearch() => _bar.FocusSearch();
    public override void OnPrint() => _ = Exporter.PrintGrid(_grid, $"Aufklärungen {_f.RangeText}");
}
