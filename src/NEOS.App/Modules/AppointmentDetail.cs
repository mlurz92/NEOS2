using System.Globalization;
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

/// <summary>
/// Detailansicht eines Termins bzw. einer Intervention: strukturierte Stammdaten, Teilprozeduren, Beteiligte mit Rollen,
/// Material/Devices (beliebig viele, geplant vs. verwendet vs. implantiert), individuelle Datenfelder, Änderungsverlauf.
/// Jede Eingabe wird unmittelbar gespeichert.
/// </summary>
public sealed class AppointmentDetail : UserControl
{
    static INeosService Svc => AppState.Svc;
    static MasterData Md => AppState.Md;
    private readonly long _id;
    private Appointment _a = null!;
    private readonly ContentControl _body = new();
    private readonly StackPanel _tabs = new() { Orientation = Orientation.Horizontal, Spacing = 6 };
    private readonly TextBlock _headline = new() { FontSize = 15, FontWeight = FontWeight.Bold, Foreground = Look.TextBrush, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _subline = new() { FontSize = 12.5, Foreground = Look.MutedBrush, TextWrapping = TextWrapping.Wrap };
    private string _tab = "main";
    private bool CanEdit => Planning.CanPlan;
    private bool CanMat => AppState.Can(Perm.Interventions);

    public static async Task Open(long id, string tab = "main")
    {
        var d = new AppointmentDetail(id) { _tab = tab };
        if (!await d.Load()) return;
        await Dialogs.Show("Termin- und Interventionsdetails", d, new[] { ("ok", "Schließen", "primary") }, 1180, Icons.TextBoxOutline);
        _ = AppState.PollOnce();
    }

    private AppointmentDetail(long id)
    {
        _id = id;
        var top = Look.V(2, _headline, _subline);
        var dock = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(_tabs, Dock.Top);
        _tabs.Margin = new Thickness(0, 10, 0, 10);
        dock.Children.Add(top);
        dock.Children.Add(_tabs);
        dock.Children.Add(_body);
        Content = dock;
        MinHeight = 560;
    }

    private async Task<bool> Load()
    {
        var a = await Ui.Load(() => Svc.GetAppointment(_id));
        if (a == null) { Toasts.Show("Der Termin existiert nicht mehr.", "warn"); return false; }
        _a = a;
        var age = DateUtil.AgeAt(DateUtil.ParseDate(a.BirthDate), a.BirthYear, a.DateValue);
        _headline.Text = (a.PatientName.Length > 0 ? a.PatientName : "(kein Patient)") + (a.BirthDisplay.Length > 0 ? $"  ·  geb. {a.BirthDisplay}" : "") + (age is { } ag ? $"  ·  {ag} J. am Termin" : "");
        _subline.Text = $"{DateUtil.WeekdayLong(a.DateValue)}, {DateUtil.De2(a.DateValue)} {a.Time} · {Md.L(a.WorkareaId)?.Name ?? "ohne Bereich"} · {(a.IsIntervention ? "Intervention: " + a.ProcedureText : "Untersuchung: " + a.ExamLabel)}" +
                        $" · Status: {Md.L(a.StatusId)?.Name ?? "–"} · angelegt {Labels.Ts(a.CreatedAt, false)} von {a.CreatedBy}" + (a.ModifiedAt != null ? $", zuletzt geändert {Labels.Ts(a.ModifiedAt, false)} von {a.ModifiedBy}" : "");
        BuildTabs();
        await ShowTab(_tab);
        return true;
    }

    private void BuildTabs()
    {
        _tabs.Children.Clear();
        foreach (var (k, l, i) in new[] { ("main", "Termin & Intervention", Icons.TextBoxOutline), ("staff", "Prozeduren & Beteiligte", Icons.AccountGroup), ("material", "Material & Devices", Icons.PackageVariant), ("fields", "Zusatzfelder", Icons.FormTextbox), ("history", "Änderungsverlauf", Icons.History) })
        {
            var b = new Button { Content = Look.H(6, new PathIcon { Data = Look.Geo(i), Width = 14, Height = 14 }, new TextBlock { Text = l, FontWeight = FontWeight.SemiBold, FontSize = 12.5 }) };
            b.Classes.Add("tab");
            b.Classes.Set("selected", k == _tab);
            var key = k;
            b.Click += async (_, _) => { _tab = key; foreach (var x in _tabs.Children.OfType<Button>()) x.Classes.Set("selected", x == b); await ShowTab(key); };
            _tabs.Children.Add(b);
        }
    }

    private async Task Refresh()
    {
        var a = await Ui.Load(() => Svc.GetAppointment(_id), true);
        if (a != null) _a = a;
    }

    private async Task ShowTab(string key)
    {
        switch (key)
        {
            case "main": _body.Content = MainForm(); break;
            case "staff": _body.Content = await StaffPanel(); break;
            case "material": _body.Content = await MaterialPanel(); break;
            case "fields": _body.Content = await FieldsPanel(_a.Id, "intervention", _a); break;
            case "history":
                {
                    var h = await Ui.Load(() => Svc.GetHistory("appointments", _id)) ?? new();
                    var g = new SheetGrid { Height = 440, EmptyText = "Keine Einträge." };
                    g.Columns.Add(new SheetColumn { Key = "ts", Header = "Zeitpunkt", Width = 140, Get = r => Labels.Ts(((AuditEntry)r).Ts), SortKey = r => ((AuditEntry)r).Ts });
                    g.Columns.Add(new SheetColumn { Key = "u", Header = "Benutzer", Width = 100, Get = r => ((AuditEntry)r).UserName });
                    g.Columns.Add(new SheetColumn { Key = "a", Header = "Aktion", Width = 90, Get = r => Planning.AuditAction(((AuditEntry)r).Action) });
                    g.Columns.Add(new SheetColumn { Key = "f", Header = "Feld", Width = 150, Get = r => ((AuditEntry)r).Field });
                    g.Columns.Add(new SheetColumn { Key = "o", Header = "Vorher", Width = 220, Get = r => ((AuditEntry)r).OldValue });
                    g.Columns.Add(new SheetColumn { Key = "n", Header = "Nachher", Width = 220, Stretch = 1, Get = r => ((AuditEntry)r).NewValue ?? ((AuditEntry)r).Info });
                    g.SetRows(h);
                    _body.Content = g;
                    break;
                }
        }
    }

    // ================================================================ Stammdaten
    private Control MainForm()
    {
        var a = _a;
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,16,*,16,*"), RowDefinitions = new RowDefinitions(string.Join(",", Enumerable.Repeat("Auto", 12))) };
        int row = 0, col = 0;
        void Add(Control c, int span = 1)
        {
            Grid.SetRow(c, row); Grid.SetColumn(c, col * 2); Grid.SetColumnSpan(c, span * 2 - 1);
            c.Margin = new Thickness(0, 0, 0, 10);
            g.Children.Add(c);
            col += span;
            if (col >= 3) { col = 0; row++; }
        }
        Add(Look.Labeled("Datum", Text(DateUtil.De2(a.DateValue), async v =>
        {
            var d = DateUtil.ParseDate(v); if (d == null) { Toasts.Show("Ungültiges Datum.", "warn"); return false; }
            return await Ui.Save(() => Svc.MoveAppointment(a.Id, DateUtil.Iso(d.Value), null, null));
        })));
        Add(Look.Labeled("Uhrzeit", Text(a.Time, async v =>
        {
            string? t = null;
            if (v.Length > 0) { var p = DateUtil.ParseTime(v); if (p == null) { Toasts.Show("Ungültige Uhrzeit.", "warn"); return false; } t = p.Value.ToString("HH:mm"); }
            return await P("time", t, a.Time);
        })));
        Add(Look.Labeled("Arbeitsbereich / Raum", Combo(Cat.Workarea, a.WorkareaId, id => P("workarea_id", id, a.WorkareaId))));
        Add(Look.Labeled("Status", Combo(Cat.Status, a.StatusId, id => P("status_id", id, a.StatusId))));
        Add(Look.Labeled("Dringlichkeit", Combo(Cat.Urgency, a.UrgencyId, id => P("urgency_id", id, a.UrgencyId))));
        Add(Look.Labeled("Station", Combo(Cat.Station, a.StationId, id => P("station_id", id, a.StationId))));
        Add(Look.Labeled("Untersuchung / Intervention (Text)", Text(a.Label, v => Ui.Save(() => Svc.SetActivityText(a.Id, v)), suggestions: Planning.ActivityOpts(null))));
        Add(Look.Labeled("ITN geplant/erforderlich", ComboFixed(new[] { "", "ja", "nein" }, a.Itn switch { 1 => "ja", 0 => "nein", _ => "" }, v => P("itn", v == "" ? null : v == "ja" ? 1L : 0L, a.Itn))));
        Add(Look.Labeled("Aufklärungsstatus", Combo(Cat.ConsentStatus, a.ConsentStatusId, id => P("consent_status_id", id, a.ConsentStatusId))));
        Add(Look.Labeled("Anästhesie geplant", Combo(Cat.Anesthesia, a.AnesthesiaPlannedId, id => P("anesthesia_planned_id", id, a.AnesthesiaPlannedId))));
        Add(Look.Labeled("Anästhesie tatsächlich", Combo(Cat.Anesthesia, a.AnesthesiaActualId, id => P("anesthesia_actual_id", id, a.AnesthesiaActualId))));
        Add(Look.Labeled("Verantwortlicher Arzt", StaffCombo(a.ResponsibleStaffId, id => P("responsible_staff_id", id, a.ResponsibleStaffId))));
        Add(Look.Labeled("Geplante Dauer (min)", Text(a.DurationPlanned?.ToString(), v => Int("duration_planned", v, a.DurationPlanned))));
        Add(Look.Labeled("Beginn tatsächlich", Text(a.StartActual, v => TimeField("start_actual", v, a.StartActual))));
        Add(Look.Labeled("Ende tatsächlich", Text(a.EndActual, async v =>
        {
            if (!await TimeField("end_actual", v, a.EndActual)) return false;
            // tatsächliche Dauer automatisch berechnen, sofern Beginn bekannt und Dauer noch leer
            if (DateUtil.ParseTime(a.StartActual) is { } s && DateUtil.ParseTime(v) is { } e && a.DurationActual is null)
            {
                var mins = (int)Math.Round((e.ToTimeSpan() - s.ToTimeSpan()).TotalMinutes);
                if (mins < 0) mins += 1440;
                if (mins > 0) await P("duration_actual", (long)mins, null);
            }
            return true;
        })));
        Add(Look.Labeled("Tatsächliche Dauer (min)", Text(a.DurationActual?.ToString(), v => Int("duration_actual", v, a.DurationActual))));
        Add(Look.Labeled("Personal (Kürzel, Komma-getrennt)", Text(a.StaffText, v => Ui.Save(() => Svc.SetStaffText(a.Id, v)), suggestions: Planning.StaffOpts())));
        Add(Look.Labeled("Materialbedarf (Planung)", Text(a.MaterialNeed, v => P("material_need", N(v), a.MaterialNeed))));
        Add(Look.Labeled("Diagnose", Text(a.Diagnosis, v => P("diagnosis", N(v), a.Diagnosis), true)), 3);
        Add(Look.Labeled("Indikation", Text(a.Indication, v => P("indication", N(v), a.Indication), true)), 3);
        Add(Look.Labeled("Besonderheiten", Text(a.Specifics, v => P("specifics", N(v), a.Specifics), true)), 3);
        Add(Look.Labeled("Bemerkungen", Text(a.Notes, v => P("notes", N(v), a.Notes), true)), 3);
        return new ScrollViewer { Content = g, MaxHeight = 640, Padding = new Thickness(0, 0, 10, 0) };
    }

    private static string? N(string v) => v.Length == 0 ? null : v;

    private async Task<bool> P(string field, object? value, object? original)
    {
        var ok = await Ui.Save(() => Svc.Patch("appointments", _a.Id, new() { [field] = value }, new() { [field] = original }));
        await Refresh();
        return ok;
    }

    private Task<bool> Int(string field, string v, int? cur)
    {
        if (v.Length == 0) return P(field, null, cur);
        if (!int.TryParse(v.Replace("min", "").Trim(), out var n) || n < 0 || n > 1440) { Toasts.Show("Bitte Minuten als ganze Zahl (0–1440) eingeben.", "warn"); return Task.FromResult(false); }
        return P(field, (long)n, cur);
    }

    private Task<bool> TimeField(string field, string v, string? cur)
    {
        if (v.Length == 0) return P(field, null, cur);
        var t = DateUtil.ParseTime(v);
        if (t == null) { Toasts.Show("Ungültige Uhrzeit.", "warn"); return Task.FromResult(false); }
        return P(field, t.Value.ToString("HH:mm"), cur);
    }

    /// <summary>Textfeld mit Speicherung bei Verlassen des Feldes bzw. Enter.</summary>
    public Control Text(string? value, Func<string, Task<bool>> commit, bool multiline = false, IReadOnlyList<string>? suggestions = null)
    {
        var tb = suggestions != null
            ? (TextBox)new TextBox { Text = value ?? "" }
            : new TextBox { Text = value ?? "", AcceptsReturn = multiline, TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap, MinHeight = multiline ? 56 : 32 };
        tb.IsReadOnly = !CanEdit;
        var last = value ?? "";
        async Task Commit()
        {
            var v = (tb.Text ?? "").Trim();
            if (v == last.Trim()) return;
            if (await commit(v)) last = v; else tb.Text = last;
        }
        tb.LostFocus += async (_, _) => await Commit();
        tb.KeyDown += async (_, e) => { if (e.Key == Avalonia.Input.Key.Enter && !multiline) { e.Handled = true; await Commit(); } };
        if (suggestions != null)
        {
            var ac = new AutoCompleteBox { Text = value ?? "", ItemsSource = suggestions, FilterMode = AutoCompleteFilterMode.ContainsOrdinal, MinimumPrefixLength = 1, IsEnabled = CanEdit };
            ac.LostFocus += async (_, _) =>
            {
                var v = (ac.Text ?? "").Trim();
                if (v == last.Trim()) return;
                if (await commit(v)) last = v; else ac.Text = last;
            };
            return ac;
        }
        return tb;
    }

    private Control Combo(string cat, long? current, Func<long?, Task<bool>> commit)
    {
        var items = new List<Lookup?> { null };
        items.AddRange(Md.Of(cat, true).Where(l => l.Active || l.Id == current));
        var cb = new ComboBox { ItemsSource = items.Select(l => l?.Name ?? "–").ToList(), SelectedIndex = Math.Max(0, items.FindIndex(l => l?.Id == current)), IsEnabled = CanEdit, HorizontalAlignment = HorizontalAlignment.Stretch };
        var cur = current;
        cb.SelectionChanged += async (_, _) =>
        {
            var id = items[Math.Max(0, cb.SelectedIndex)]?.Id;
            if (id == cur) return;
            if (await commit(id)) cur = id; else cb.SelectedIndex = Math.Max(0, items.FindIndex(l => l?.Id == cur));
        };
        return cb;
    }

    private Control StaffCombo(long? current, Func<long?, Task<bool>> commit)
    {
        var items = new List<Staff?> { null };
        items.AddRange(Md.Staff.Where(s => s.Active || s.Id == current).OrderBy(s => s.SortOrder));
        var cb = new ComboBox { ItemsSource = items.Select(s => s is null ? "–" : $"{s.Display} – {s.FullName}").ToList(), SelectedIndex = Math.Max(0, items.FindIndex(s => s?.Id == current)), IsEnabled = CanEdit, HorizontalAlignment = HorizontalAlignment.Stretch };
        var cur = current;
        cb.SelectionChanged += async (_, _) =>
        {
            var id = items[Math.Max(0, cb.SelectedIndex)]?.Id;
            if (id == cur) return;
            if (await commit(id)) cur = id; else cb.SelectedIndex = Math.Max(0, items.FindIndex(s => s?.Id == cur));
        };
        return cb;
    }

    private Control ComboFixed(string[] opts, string current, Func<string, Task<bool>> commit)
    {
        var cb = new ComboBox { ItemsSource = opts.Select(o => o.Length == 0 ? "–" : o).ToList(), SelectedIndex = Math.Max(0, Array.IndexOf(opts, current)), IsEnabled = CanEdit, HorizontalAlignment = HorizontalAlignment.Stretch };
        var cur = current;
        cb.SelectionChanged += async (_, _) =>
        {
            var v = opts[Math.Max(0, cb.SelectedIndex)];
            if (v == cur) return;
            if (await commit(v)) cur = v; else cb.SelectedIndex = Array.IndexOf(opts, cur);
        };
        return cb;
    }

    // ================================================================ Prozeduren & Beteiligte
    private async Task<Control> StaffPanel()
    {
        var procs = await Ui.Load(() => Svc.GetProcedures(_id)) ?? new();
        var parts = await Ui.Load(() => Svc.GetParticipants(_id)) ?? new();
        var selected = procs.Select(p => p.TypeId).ToList();
        var wrap = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var t in Md.Of(Cat.InterventionType, true).Where(t => t.Active || selected.Contains(t.Id)))
        {
            var cb = new CheckBox { Content = t.Name, IsChecked = selected.Contains(t.Id), Margin = new Thickness(0, 0, 18, 4), IsEnabled = CanEdit };
            var tid = t.Id;
            cb.IsCheckedChanged += async (_, _) =>
            {
                var list = new List<long>(selected);
                if (cb.IsChecked == true) { if (!list.Contains(tid)) list.Add(tid); } else list.Remove(tid);
                if (await Ui.Save(() => Svc.SetProcedures(_id, list))) { selected = list; await Refresh(); }
                else cb.IsChecked = selected.Contains(tid);
            };
            wrap.Children.Add(cb);
        }
        var procCard = Look.Card(new Border { Padding = new Thickness(14, 10), Child = Look.V(6, new TextBlock { Text = "Einer Intervention können mehrere Interventionsarten/Teilprozeduren zugeordnet werden. Ohne Auswahl gilt der Termin als Untersuchung.", Foreground = Look.MutedBrush, FontSize = 12, TextWrapping = TextWrapping.Wrap }, wrap) }, "Interventionsarten / Teilprozeduren", Icons.Needle, blueHeader: false);

        var grid = new SheetGrid { AutoHeight = true, GridId = "participants", RowKey = r => ((Participant)r).Id, EmptyText = "Keine Beteiligten erfasst." };
        static Participant Pt(object r) => (Participant)r;
        grid.Columns.Add(new SheetColumn
        {
            Key = "staff", Header = "Mitarbeiter", Width = 220, Kind = CellKind.Choice, Options = _ => Planning.StaffOpts(), OptionsOnly = true,
            Get = r => Md.S(Pt(r).StaffId)?.Display, Tooltip = r => Md.S(Pt(r).StaffId)?.FullName, Editable = _ => CanEdit,
            Set = async (r, v) =>
            {
                var s = Md.FindStaff(v); if (s == null) { Toasts.Show("Unbekannter Mitarbeiter.", "warn"); return false; }
                return await Ui.Save(() => Svc.Patch("participants", Pt(r).Id, new() { ["staff_id"] = s.Id }, new() { ["staff_id"] = Pt(r).StaffId }));
            }
        });
        grid.Columns.Add(new SheetColumn
        {
            Key = "role", Header = "Beteiligungsrolle", Width = 240, Kind = CellKind.Choice, Options = _ => Md.Of(Cat.Role).Select(l => l.Name).ToList(), OptionsOnly = true,
            Get = r => Md.L(Pt(r).RoleId)?.Name, Editable = _ => CanEdit,
            Set = async (r, v) =>
            {
                long? id = v.Length == 0 ? null : Planning.ResolveLookup(Cat.Role, v)?.Id;
                if (v.Length > 0 && id == null) return false;
                return await Ui.Save(() => Svc.Patch("participants", Pt(r).Id, new() { ["role_id"] = id }, new() { ["role_id"] = Pt(r).RoleId }));
            }
        });
        grid.Columns.Add(new SheetColumn { Key = "name", Header = "Name", Width = 200, Stretch = 1, Kind = CellKind.ReadOnly, Muted = true, Get = r => Md.S(Pt(r).StaffId)?.FullName });
        async Task ReloadParts() => grid.SetRows((await Ui.Load(() => Svc.GetParticipants(_id)) ?? new()).Cast<object>());
        if (CanEdit)
        {
            grid.NewRowHint = "Mitarbeiter hinzufügen – Kürzel eintippen …";
            grid.NewRow = async (col, text) =>
            {
                if (col == "staff")
                {
                    var s = Md.FindStaff(text) ?? Md.Staff.FirstOrDefault(x => Core.Util.Text.Fold(x.Display).StartsWith(Core.Util.Text.Fold(text), StringComparison.Ordinal));
                    if (s == null) { Toasts.Show("Unbekannter Mitarbeiter – bitte in Einstellungen → Stammdaten anlegen.", "warn"); return null; }
                    var (ok, id) = await Ui.Save(() => Svc.Insert("participants", new() { ["appointment_id"] = _id, ["staff_id"] = s.Id, ["sort_order"] = (long)(grid.Rows.Count + 1) }));
                    if (!ok) return null;
                    await ReloadParts();
                    return grid.Rows.FirstOrDefault(x => ((Participant)x).Id == id);
                }
                Toasts.Show("Bitte zuerst den Mitarbeiter eintragen.", "info"); return null;
            };
            grid.DeleteRows = async rows =>
            {
                if (!await Dialogs.Confirm("Beteiligung entfernen", $"{rows.Count} Beteiligung(en) entfernen?", "Entfernen", true)) return;
                foreach (var r in rows) await Ui.Save(() => Svc.Delete("participants", Pt(r).Id));
                await ReloadParts();
            };
        }
        grid.SetRows(parts.Cast<object>());
        var hint = new TextBlock { Text = "Hinweis: Mitarbeiter aus der Personalspalte werden ohne Rolle übernommen. Für Leistungsstatistiken zählt nur die ausdrücklich gesetzte Rolle (z. B. Hauptinterventionalist) – es erfolgt keine automatische Zuordnung.", TextWrapping = TextWrapping.Wrap, Foreground = Look.MutedBrush, FontSize = 12, Margin = new Thickness(14, 8) };
        var partCard = Look.Card(Look.V(0, grid, hint), "Beteiligte Mitarbeiter und Rollen", Icons.AccountGroup, blueHeader: false);
        return new ScrollViewer { Content = Look.V(12, procCard, partCard), MaxHeight = 640 };
    }

    // ================================================================ Material & Devices
    private async Task<Control> MaterialPanel()
    {
        var mats = await Ui.Load(() => Svc.GetMaterials(_id)) ?? new();
        var matFields = Md.CustomFields.Where(f => f.Module == "material" && f.Active && f.Visible).OrderBy(f => f.SortOrder).ToList();
        var values = new Dictionary<long, Dictionary<long, string?>>();
        async Task LoadValues(List<Material> list)
        {
            values.Clear();
            if (matFields.Count == 0) return;
            var r = await Ui.Load(() => list.ToDictionary(m => m.Id, m => Svc.GetCustomValues(m.Id)), true);
            if (r != null) foreach (var kv in r) values[kv.Key] = kv.Value;
        }
        await LoadValues(mats);
        var grid = new SheetGrid { GridId = "materials", Height = 360, RowKey = r => ((Material)r).Id, EmptyText = "Noch keine Materialien/Devices erfasst." };
        static Material M(object r) => (Material)r;
        bool Ed(object r) => CanMat;
        async Task<bool> PM(object r, string field, object? v, object? orig) => await Ui.Save(() => Svc.Patch("materials", M(r).Id, new() { [field] = v }, new() { [field] = orig }));
        IReadOnlyList<string> ProductOpts(object? _) => Md.Products.Where(p => p.Active).OrderByDescending(p => p.Favorite).ThenBy(p => p.Name).Select(p => p.Name).ToList();
        SheetColumn T(string key, string header, double w, Func<Material, string?> get, string field, bool vis = true, IReadOnlyList<string>? opts = null) => new()
        {
            Key = key, Header = header, Width = w, Get = r => get(M(r)), Editable = Ed, Visible = vis,
            Kind = opts != null ? CellKind.Choice : CellKind.Text, Options = opts == null ? null : _ => opts,
            Set = (r, v) => PM(r, field, v.Length == 0 ? null : v, get(M(r))),
        };
        SheetColumn Num(string key, string header, double w, Func<Material, double?> get, string field, bool vis = true) => new()
        {
            Key = key, Header = header, Width = w, Kind = CellKind.Number, Align = TextAlignment.Right, Visible = vis, Editable = Ed,
            Get = r => get(M(r))?.ToString("0.###", CultureInfo.GetCultureInfo("de-DE")),
            Set = async (r, v) =>
            {
                double? d = null;
                if (v.Length > 0) { d = Core.Util.Text.ParseNum(v); if (d == null || d < 0) { Toasts.Show("Bitte eine Zahl eingeben (z. B. 4,5).", "warn"); return false; } }
                return await PM(r, field, d, get(M(r)));
            }
        };
        grid.Columns.Add(new SheetColumn
        {
            Key = "product", Header = "Produkt / Device", Width = 200, Kind = CellKind.Multi, Separators = "", Bold = true, Options = ProductOpts, CanHide = false,
            Get = r => M(r).ProductName, Editable = Ed, Tooltip = r => M(r).ProductId == null ? "Freitext (nicht in den Materialstammdaten hinterlegt)" : $"{M(r).Manufacturer} · {M(r).Category}",
            Set = (r, v) => PM(r, "product_name", v.Length == 0 ? null : v, M(r).ProductName),
        });
        grid.Columns.Add(T("size", "Größe", 84, m => m.SizeText, "size_text"));
        grid.Columns.Add(Num("dia", "Ø (mm)", 64, m => m.Diameter, "diameter"));
        grid.Columns.Add(Num("len", "Länge (mm)", 74, m => m.Length, "length"));
        grid.Columns.Add(Num("id", "ID (inch/mm)", 80, m => m.InnerDiameter, "inner_diameter", false));
        grid.Columns.Add(Num("od", "AD (F/mm)", 72, m => m.OuterDiameter, "outer_diameter", false));
        grid.Columns.Add(new SheetColumn
        {
            Key = "qty", Header = "Anzahl", Width = 58, Kind = CellKind.Number, Align = TextAlignment.Right, Get = r => M(r).Quantity.ToString(), Editable = Ed,
            Set = async (r, v) => { if (!int.TryParse(v, out var n) || n < 1 || n > 999) { Toasts.Show("Anzahl 1–999.", "warn"); return false; } return await PM(r, "quantity", (long)n, (long)M(r).Quantity); }
        });
        grid.Columns.Add(new SheetColumn
        {
            Key = "usage", Header = "Verwendung", Width = 104, Kind = CellKind.Choice, OptionsOnly = true, Options = _ => Planning.Opts(Cat.UsageStatus),
            Get = r => Planning.LookupText(M(r).UsageStatusId), Pill = r => Planning.PillOf(M(r).UsageStatusId), Editable = Ed,
            Set = async (r, v) =>
            {
                var l = v.Length == 0 ? null : Planning.ResolveLookup(Cat.UsageStatus, v);
                if (v.Length > 0 && l == null) return false;
                var ch = new Dictionary<string, object?> { ["usage_status_id"] = l?.Id };
                var orig = new Dictionary<string, object?> { ["usage_status_id"] = M(r).UsageStatusId };
                if (l?.Has(LookupFlags.Implanted) == true) { ch["implanted"] = 1L; orig["implanted"] = M(r).Implanted; }
                else if (l != null && M(r).Implanted == 1 && !l.Has(LookupFlags.Implanted)) { ch["implanted"] = 0L; orig["implanted"] = M(r).Implanted; }
                return await Ui.Save(() => Svc.Patch("materials", M(r).Id, ch, orig));
            }
        });
        grid.Columns.Add(new SheetColumn { Key = "impl", Header = "Implant.", Width = 62, Kind = CellKind.Bool, Align = TextAlignment.Center, Get = r => M(r).Implanted == 1 ? "1" : "0", Editable = Ed, Set = (r, v) => PM(r, "implanted", v == "ja" ? 1L : 0L, M(r).Implanted) });
        grid.Columns.Add(T("ref", "REF", 96, m => m.RefNo, "ref_no"));
        grid.Columns.Add(T("lot", "LOT/Charge", 96, m => m.LotNo, "lot_no"));
        grid.Columns.Add(T("udi", "UDI", 140, m => m.Udi, "udi", true));
        grid.Columns.Add(T("man", "Hersteller", 110, m => m.Manufacturer, "manufacturer", true, Md.Of(Cat.Manufacturer).Select(l => l.Name).ToList()));
        grid.Columns.Add(T("cat", "Kategorie", 130, m => m.Category, "category", true, Md.Of(Cat.DeviceCategory).Select(l => l.Name).ToList()));
        grid.Columns.Add(T("model", "Modell/Variante", 110, m => m.Model, "model", false));
        grid.Columns.Add(T("coat", "Beschichtung", 100, m => m.Coating, "coating", false, Md.Of(Cat.Coating).Select(l => l.Name).ToList()));
        grid.Columns.Add(T("comp", "Material", 100, m => m.Composition, "composition", false));
        grid.Columns.Add(T("gen", "Generation", 80, m => m.Generation, "generation", false));
        foreach (var f in matFields)
        {
            var field = f;
            grid.Columns.Add(new SheetColumn
            {
                Key = "cf" + f.Id, Header = f.Name + (f.Unit != null ? $" ({f.Unit})" : ""), Width = 110, Visible = false,
                Kind = f.FieldType is "choice" ? CellKind.Choice : CellKind.Text, Options = f.FieldType is "choice" or "multichoice" ? _ => field.OptionList : null,
                Get = r => values.TryGetValue(M(r).Id, out var d) && d.TryGetValue(field.Id, out var v) ? v : null,
                Editable = r => CanMat && (field.ScopeId == null || Md.Of(Cat.DeviceCategory).FirstOrDefault(c => c.Id == field.ScopeId)?.Name == M(r).Category),
                Tooltip = _ => field.Description ?? (field.ScopeId != null ? "Merkmal für Kategorie " + Md.L(field.ScopeId)?.Name : null),
                Set = async (r, v) =>
                {
                    var ok = await Ui.Save(() => Svc.SetCustomValue(field.Id, M(r).Id, v.Length == 0 ? null : v));
                    if (ok) { if (!values.ContainsKey(M(r).Id)) values[M(r).Id] = new(); values[M(r).Id][field.Id] = v.Length == 0 ? null : v; }
                    return ok;
                }
            });
        }
        grid.Columns.Add(new SheetColumn { Key = "notes", Header = "Bemerkung", Width = 140, Stretch = 1, Get = r => M(r).Notes, Editable = Ed, Set = (r, v) => PM(r, "notes", v.Length == 0 ? null : v, M(r).Notes) });
        grid.LoadPrefs();
        async Task ReloadMats()
        {
            var list = await Ui.Load(() => Svc.GetMaterials(_id)) ?? new();
            await LoadValues(list);
            grid.SetRows(list.Cast<object>());
        }
        async Task<long?> AddProduct(string text)
        {
            var size = (string?)null;
            var p = FindProduct(text, out size);
            if (p != null)
            {
                var (ok, id) = await Ui.Save(() => Svc.AddMaterialFromProduct(_id, p.Id, size, null));
                return ok ? id : null;
            }
            var used = Md.Of(Cat.UsageStatus).FirstOrDefault(l => l.Has(LookupFlags.Used) && !l.Has(LookupFlags.Implanted))?.Id;
            var (ok2, id2) = await Ui.Save(() => Svc.Insert("materials", new() { ["appointment_id"] = _id, ["product_name"] = text, ["quantity"] = 1L, ["usage_status_id"] = used, ["sort_order"] = (long)(grid.Rows.Count + 1) }));
            if (ok2) Toasts.Show($"„{text}“ als Freitext erfasst (nicht in den Materialstammdaten). Hersteller/Kategorie bitte ergänzen.", "info");
            return ok2 ? id2 : null;
        }
        if (CanMat)
        {
            grid.NewRowHint = "Produkt eintippen (Autovervollständigung aus Materialstammdaten, Größe z. B. „Solitaire X 4x40“) oder UDI scannen …";
            grid.NewRow = async (col, text) =>
            {
                long? id;
                if (col == "udi" || col == "lot" || col == "ref")
                {
                    var used = Md.Of(Cat.UsageStatus).FirstOrDefault(l => l.Has(LookupFlags.Used) && !l.Has(LookupFlags.Implanted))?.Id;
                    var field = col == "udi" ? "udi" : col == "lot" ? "lot_no" : "ref_no";
                    var byRef = col == "ref" ? Md.Products.FirstOrDefault(p => string.Equals(p.RefNo, text, StringComparison.OrdinalIgnoreCase)) : null;
                    if (byRef != null) id = (await Ui.Save(() => Svc.AddMaterialFromProduct(_id, byRef.Id, null, null))).value;
                    else
                    {
                        var (ok, nid) = await Ui.Save(() => Svc.Insert("materials", new() { ["appointment_id"] = _id, [field] = text, ["quantity"] = 1L, ["usage_status_id"] = used, ["sort_order"] = (long)(grid.Rows.Count + 1) }));
                        id = ok ? nid : null;
                    }
                }
                else id = await AddProduct(text);
                if (id is null or 0) return null;
                await ReloadMats();
                return grid.Rows.FirstOrDefault(x => M(x).Id == id);
            };
            grid.DeleteRows = async rows =>
            {
                if (!await Dialogs.Confirm("Material entfernen", $"{rows.Count} Material-/Device-Position(en) aus dieser Intervention entfernen?", "Entfernen", true)) return;
                foreach (var r in rows) await Ui.Save(() => Svc.Delete("materials", M(r).Id));
                await ReloadMats();
            };
            grid.DeleteRowsLabel = "Position(en) entfernen …";
            grid.BuildContextMenu = req =>
            {
                if (req.Row is Material m)
                {
                    req.Add("Position duplizieren (weiteres identisches Device)", Icons.ContentCopy, async () =>
                    {
                        var vals = new Dictionary<string, object?>
                        {
                            ["appointment_id"] = _id, ["product_id"] = m.ProductId, ["product_name"] = m.ProductName, ["manufacturer"] = m.Manufacturer, ["category"] = m.Category, ["model"] = m.Model,
                            ["diameter"] = m.Diameter, ["length"] = m.Length, ["inner_diameter"] = m.InnerDiameter, ["outer_diameter"] = m.OuterDiameter, ["size_text"] = m.SizeText, ["quantity"] = 1L,
                            ["ref_no"] = m.RefNo, ["coating"] = m.Coating, ["composition"] = m.Composition, ["generation"] = m.Generation, ["usage_status_id"] = m.UsageStatusId, ["implanted"] = m.Implanted, ["sort_order"] = (long)(grid.Rows.Count + 1),
                        };
                        if ((await Ui.Save(() => Svc.Insert("materials", vals))).ok) await ReloadMats();
                    });
                }
            };
        }
        grid.SetRows(mats.Cast<object>());

        // Schnellauswahl (Favoriten) und Übernahme aus früheren Interventionen
        var fav = new WrapPanel();
        foreach (var p in Md.Products.Where(p => p.Favorite && p.Active).OrderBy(p => p.Name).Take(24))
        {
            var prod = p;
            var b = Look.Btn(p.Name, Icons.Star, "secondary", async () =>
            {
                string? size = null;
                if (!string.IsNullOrWhiteSpace(prod.Sizes))
                {
                    var sizes = prod.Sizes.Split(new[] { ';', '\n', '|' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
                    var pick = await Dialogs.Pick("Größe wählen – " + prod.Name, sizes, s => s, null, false);
                    if (pick == null) return;
                    size = pick.FirstOrDefault();
                }
                var (ok, _) = await Ui.Save(() => Svc.AddMaterialFromProduct(_id, prod.Id, size, null));
                if (ok) await ReloadMats();
            });
            b.Margin = new Thickness(0, 0, 6, 6); b.IsEnabled = CanMat;
            fav.Children.Add(b);
        }
        var copyBtn = Look.Btn("Material aus früherer Intervention übernehmen …", Icons.ContentCopy, "secondary", async () =>
        {
            if (_a.PatientId is not { } pid) { Toasts.Show("Kein Patient zugeordnet.", "info"); return; }
            var hist = (await Ui.Load(() => Svc.GetPatientAppointments(pid)) ?? new()).Where(x => x.Id != _id && x.MaterialCount > 0).ToList();
            if (hist.Count == 0) { Toasts.Show("Keine früheren Interventionen mit Material bei diesem Patienten.", "info"); return; }
            var pick = await Dialogs.Pick("Materialkombination übernehmen", hist, h => $"{DateUtil.De2(h.DateValue)} – {h.Label} ({h.MaterialCount} Positionen)", null, false);
            if (pick is not { Count: 1 }) return;
            var (ok, n) = await Ui.Save(() => Svc.CopyMaterials(pick[0].Id, _id, true));
            if (ok) { Toasts.Show($"{n} Position(en) als „geplant“ übernommen (ohne LOT/UDI).", "ok"); await ReloadMats(); }
        });
        copyBtn.IsEnabled = CanMat;
        var help = new TextBlock { Text = "Geplantes Material mit Verwendungsstatus „Geplant“ erfassen und nach dem Eingriff auf „Verwendet“ bzw. „Implantiert“ setzen. Mehrere identische Devices: Anzahl erhöhen oder Position duplizieren (z. B. für unterschiedliche Chargen). Barcode-/UDI-Scanner: in die Spalte UDI scannen.", TextWrapping = TextWrapping.Wrap, Foreground = Look.MutedBrush, FontSize = 12 };
        var top = Look.V(8, help, fav.Children.Count > 0 ? Look.V(4, new TextBlock { Text = "Schnellauswahl (Favoriten)", FontWeight = FontWeight.SemiBold, FontSize = 12 }, fav) : new Panel(), copyBtn);
        top.Margin = new Thickness(14, 10);
        var dock = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        dock.Children.Add(top); dock.Children.Add(grid);
        return Look.Card(dock, "Material & Devices", Icons.PackageVariant, blueHeader: false);
    }

    /// <summary>Produkt anhand Name/Alias finden; nachgestellte Größenangabe wird abgetrennt („Solitaire X 4x40“).</summary>
    public static Product? FindProduct(string text, out string? size)
    {
        size = null;
        var t = text.Trim();
        Product? Match(string s) => Md.Products.FirstOrDefault(p => string.Equals(p.Name, s, StringComparison.OrdinalIgnoreCase))
            ?? Md.Products.FirstOrDefault(p => (p.Aliases ?? "").Split(new[] { ';', ',', '\n' }, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Any(a => string.Equals(a, s, StringComparison.OrdinalIgnoreCase)));
        var p = Match(t);
        if (p != null) return p;
        var m = System.Text.RegularExpressions.Regex.Match(t, @"^(.*?)[\s,]+(\d+(?:[.,]\d+)?\s*(?:x|×|\*|/)\s*\d+(?:[.,]\d+)?\s*(?:mm)?)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (m.Success && Match(m.Groups[1].Value.Trim()) is { } p2) { size = m.Groups[2].Value.Trim(); return p2; }
        return null;
    }

    // ================================================================ Individuelle Datenfelder
    public static async Task<Control> FieldsPanel(long entityId, string module, Appointment? a)
    {
        var values = await Ui.Load(() => Svc.GetCustomValues(entityId)) ?? new();
        var procIds = a == null ? new List<long>() : (await Ui.Load(() => Svc.GetProcedures(entityId)) ?? new()).Select(p => p.TypeId).ToList();
        var fields = Md.CustomFields.Where(f => f.Module == module && f.Active && f.Visible && (f.ScopeId == null || procIds.Contains(f.ScopeId.Value) || values.ContainsKey(f.Id)))
            .OrderBy(f => f.ScopeId.HasValue).ThenBy(f => f.SortOrder).ToList();
        bool canEdit = module == "patient" ? AppState.Can(Perm.Plan) : AppState.Can(Perm.Interventions);
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("260,*"), Margin = new Thickness(4) };
        int row = 0;
        string? lastGroup = "";
        foreach (var f in fields)
        {
            var group = f.ScopeId is { } s ? Md.L(s)?.Name ?? "" : "Allgemein";
            if (group != lastGroup)
            {
                g.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                var h = new TextBlock { Text = group, FontWeight = FontWeight.Bold, Foreground = Look.BlueBrush, Margin = new Thickness(0, row == 0 ? 0 : 14, 0, 6), FontSize = 13.5 };
                Grid.SetRow(h, row++); Grid.SetColumnSpan(h, 2); g.Children.Add(h);
                lastGroup = group;
            }
            g.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var lbl = new TextBlock { Text = f.Name + (f.Unit != null ? $" ({f.Unit})" : "") + (f.Required ? " *" : ""), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 6), TextWrapping = TextWrapping.Wrap };
            if (f.Description != null) ToolTip.SetTip(lbl, f.Description);
            Grid.SetRow(lbl, row); g.Children.Add(lbl);
            var editor = FieldEditor(f, values.GetValueOrDefault(f.Id), canEdit, v => Ui.Save(() => Svc.SetCustomValue(f.Id, entityId, v)));
            editor.Margin = new Thickness(0, 0, 0, 6);
            Grid.SetRow(editor, row++); Grid.SetColumn(editor, 1); g.Children.Add(editor);
        }
        if (fields.Count == 0)
            g.Children.Add(new TextBlock { Text = a != null && procIds.Count == 0 ? "Für Untersuchungen ohne Interventionsart sind keine Zusatzfelder vorgesehen. Interventionsart unter „Prozeduren & Beteiligte“ auswählen." : "Keine individuellen Datenfelder definiert (Einstellungen → Interventionsdatenfelder).", Foreground = Look.MutedBrush, TextWrapping = TextWrapping.Wrap });
        var hint = new TextBlock { Text = "Strukturierte, auswertbare Zusatzangaben. NEOS interpretiert klinische Ergebnisse nicht und trifft keine Therapieentscheidungen.", Foreground = Look.MutedBrush, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) };
        return new ScrollViewer { Content = Look.V(0, hint, g), MaxHeight = 620, Padding = new Thickness(0, 0, 12, 0) };
    }

    public static Control FieldEditor(CustomField f, string? value, bool canEdit, Func<string?, Task<bool>> save)
    {
        switch (f.FieldType)
        {
            case "bool":
                {
                    var cb = new ComboBox { ItemsSource = new[] { "–", "ja", "nein" }, SelectedIndex = value switch { "1" or "ja" => 1, "0" or "nein" => 2, _ => 0 }, IsEnabled = canEdit, Width = 140, HorizontalAlignment = HorizontalAlignment.Left };
                    var cur = cb.SelectedIndex;
                    cb.SelectionChanged += async (_, _) => { if (cb.SelectedIndex == cur) return; if (await save(cb.SelectedIndex switch { 1 => "1", 2 => "0", _ => null })) cur = cb.SelectedIndex; else cb.SelectedIndex = cur; };
                    return cb;
                }
            case "choice":
                {
                    var opts = new List<string> { "–" }; opts.AddRange(f.OptionList);
                    if (value != null && !opts.Contains(value)) opts.Add(value);
                    var cb = new ComboBox { ItemsSource = opts, SelectedIndex = value == null ? 0 : opts.IndexOf(value), IsEnabled = canEdit, MinWidth = 220, HorizontalAlignment = HorizontalAlignment.Left };
                    var cur = cb.SelectedIndex;
                    cb.SelectionChanged += async (_, _) => { if (cb.SelectedIndex == cur) return; if (await save(cb.SelectedIndex <= 0 ? null : opts[cb.SelectedIndex])) cur = cb.SelectedIndex; else cb.SelectedIndex = cur; };
                    return cb;
                }
            case "multichoice":
                {
                    var sel = (value ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet();
                    var wp = new WrapPanel();
                    foreach (var o in f.OptionList)
                    {
                        var c = new CheckBox { Content = o, IsChecked = sel.Contains(o), IsEnabled = canEdit, Margin = new Thickness(0, 0, 14, 0) };
                        var opt = o;
                        c.IsCheckedChanged += async (_, _) =>
                        {
                            if (c.IsChecked == true) sel.Add(opt); else sel.Remove(opt);
                            var v = string.Join(";", f.OptionList.Where(sel.Contains));
                            if (!await save(v.Length == 0 ? null : v)) { if (c.IsChecked == true) sel.Remove(opt); else sel.Add(opt); }
                        };
                        wp.Children.Add(c);
                    }
                    return wp;
                }
            default:
                {
                    var tb = new TextBox { Text = value ?? "", IsReadOnly = !canEdit, Watermark = f.FieldType switch { "int" => "Ganzzahl", "decimal" or "range" => "Zahl", "date" => "TT.MM.JJJJ", "time" => "HH:MM", _ => "" } + (f.MinValue != null || f.MaxValue != null ? $" ({f.MinValue?.ToString(CultureInfo.CurrentCulture) ?? "…"} – {f.MaxValue?.ToString(CultureInfo.CurrentCulture) ?? "…"})" : ""), MaxWidth = f.FieldType == "text" ? double.PositiveInfinity : 240, HorizontalAlignment = f.FieldType == "text" ? HorizontalAlignment.Stretch : HorizontalAlignment.Left, MinWidth = 160 };
                    if (f.FieldType == "date" && value is { Length: 10 } && DateUtil.ParseDate(value) is { } d) tb.Text = DateUtil.De2(d);
                    if (f.FieldType is "decimal" or "range" && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var dv)) tb.Text = dv.ToString(CultureInfo.GetCultureInfo("de-DE"));
                    var last = tb.Text ?? "";
                    async Task Commit()
                    {
                        var v = (tb.Text ?? "").Trim();
                        if (v == last) return;
                        if (await save(v.Length == 0 ? null : v)) last = v; else tb.Text = last;
                    }
                    tb.LostFocus += async (_, _) => await Commit();
                    tb.KeyDown += async (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) { e.Handled = true; await Commit(); } };
                    return tb;
                }
        }
    }
}
