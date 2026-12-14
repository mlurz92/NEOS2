using System.Globalization;
using Avalonia.Controls;
using Avalonia.Media;
using NEOS.App.Shell;
using NEOS.App.UI;
using NEOS.Core.Models;
using NEOS.Core.Services;
using NEOS.Core.Util;

namespace NEOS.App.Modules;

/// <summary>Gemeinsame Logik der Planungstabellen (Übersicht, Tagesplanung, Interventionen, Patienten).</summary>
public static class Planning
{
    public const string DragFormat = "application/x-neos-appointments";
    static INeosService Svc => AppState.Svc;
    static MasterData Md => AppState.Md;
    public static bool CanPlan => AppState.Can(Perm.Plan) || AppState.Can(Perm.Interventions);
    public static bool CanPatients => AppState.Can(Perm.Plan);

    public static Color? Hex(string? h) => !string.IsNullOrWhiteSpace(h) && Color.TryParse(h, out var c) ? c : null;

    public static (string? bg, string? fg)? PillOf(long? lookupId)
    {
        var l = Md.L(lookupId);
        return l is null ? null : (l.Color, l.TextColor);
    }

    public static string? LookupText(long? id) => Md.L(id)?.Display;
    public static IReadOnlyList<string> Opts(string cat) => Md.Of(cat).Select(l => l.Display).ToList();
    public static IReadOnlyList<string> OptsWithEmpty(string cat) => Opts(cat);

    public static Lookup? ResolveLookup(string cat, string text) =>
        Md.Of(cat, true).FirstOrDefault(l => string.Equals(l.Display, text, StringComparison.OrdinalIgnoreCase))
        ?? Md.FindByName(cat, text)
        ?? Md.Of(cat).FirstOrDefault(l => Text.Fold(l.Name).StartsWith(Text.Fold(text), StringComparison.Ordinal) || Text.Fold(l.Display).StartsWith(Text.Fold(text), StringComparison.Ordinal));

    public static IReadOnlyList<string> StaffOpts() => Md.Staff.Where(s => s.Active).OrderBy(s => s.SortOrder).ThenBy(s => s.Name).Select(s => s.Display).ToList();

    public static IReadOnlyList<string> ActivityOpts(object? row)
    {
        var l = new List<string>();
        l.AddRange(Md.Of(Cat.InterventionType).Select(t => t.Name));
        l.AddRange(Md.ExamSuggestions);
        return l;
    }

    /// <summary>Ändert ein Feld mit feldgenauer Konfliktprüfung (Originalwert wird mitgesendet).</summary>
    public static Task<bool> Patch(Appointment a, string field, object? value, object? original) =>
        Ui.Save(() => Svc.Patch("appointments", a.Id, new() { [field] = value }, new() { [field] = original }));

    public static async Task<bool> SetLookupField(Appointment a, string field, string cat, string text, long? current)
    {
        long? id = null;
        if (text.Length > 0)
        {
            var l = ResolveLookup(cat, text);
            if (l == null) { Toasts.Show($"„{text}“ ist kein gültiger Eintrag. Bitte aus der Liste wählen (Alt+↓).", "warn"); return false; }
            id = l.Id;
        }
        if (id == current) return true;
        return await Patch(a, field, id, current);
    }

    // ================================================================ Spalten
    public static List<SheetColumn> Columns(Func<Appointment, bool>? editable = null, bool withDate = false, bool withWorkarea = true, bool overview = false)
    {
        bool Ed(object r) => CanPlan && (editable?.Invoke((Appointment)r) ?? true);
        static Appointment A(object r) => (Appointment)r;
        var cols = new List<SheetColumn>();
        if (withDate)
            cols.Add(new SheetColumn
            {
                Key = "date", Header = "Datum", Width = 76, Kind = CellKind.Date, Bold = true,
                Get = r => DateUtil.ParseDate(A(r).Date) is { } d ? d.ToString("dd.MM.", DateUtil.De) : A(r).Date,
                SortKey = r => A(r).Date + (A(r).Time ?? "99"),
                Tooltip = r => DateUtil.ParseDate(A(r).Date) is { } d ? $"{DateUtil.WeekdayLong(d)}, {DateUtil.De2(d)}" : null,
                Set = async (r, v) =>
                {
                    var d = DateUtil.ParseDate(v);
                    if (d is null) { Toasts.Show("Ungültiges Datum (TT.MM.JJJJ).", "warn"); return false; }
                    return await Ui.Save(() => Svc.MoveAppointment(A(r).Id, DateUtil.Iso(d.Value), null, null));
                },
                Editable = Ed, CanHide = false,
            });
        cols.Add(new SheetColumn
        {
            Key = "time", Header = "Zeit", Width = 58, Kind = CellKind.Time, Get = r => A(r).Time, Editable = Ed, CanHide = false,
            SortKey = r => A(r).Date + (A(r).Time ?? "99"),
            Set = async (r, v) =>
            {
                string? t = null;
                if (v.Length > 0)
                {
                    var p = DateUtil.ParseTime(v);
                    if (p is null) { Toasts.Show("Ungültige Uhrzeit (z. B. 8, 830, 8:30).", "warn"); return false; }
                    t = p.Value.ToString("HH:mm");
                }
                return await Patch(A(r), "time", t, A(r).Time);
            }
        });
        cols.Add(new SheetColumn
        {
            Key = "patient", Header = overview ? "Patient" : "Patient (Name, Vorname)", Width = overview ? 150 : 190, Bold = false, CanHide = false,
            Get = r => A(r).PatientName.Length > 0 ? A(r).PatientName : null,
            Display = r => overview ? (A(r).PatientShort.Length > 0 ? A(r).PatientShort : null) : A(r).PatientName,
            Tooltip = r => A(r).PatientName.Length == 0 ? "Eingabe: Nachname, Vorname (Geburtsdatum)" :
                $"{A(r).PatientName}\nGeb.: {A(r).BirthDisplay}" + (A(r).PatientNo is { } pn ? $"\nPatienten-ID: {pn}" : "") + (A(r).CaseNo is { } cn ? $"\nFallnummer: {cn}" : "") +
                (DateUtil.AgeAt(DateUtil.ParseDate(A(r).BirthDate), A(r).BirthYear, A(r).DateValue) is { } age ? $"\nAlter am Termin: {age} J." : ""),
            Editable = r => CanPatients && Ed(r),
            Set = (r, v) => SetPatient(A(r), v),
        });
        cols.Add(new SheetColumn
        {
            Key = "birth", Header = "Geb.", Width = 82, Get = r => A(r).BirthDisplay.Length > 0 ? A(r).BirthDisplay : null, Visible = !overview,
            HeaderTip = "Geburtsdatum (TT.MM.JJJJ) oder Geburtsjahr (JJJJ)",
            Editable = r => CanPatients && Ed(r) && A(r).PatientId != null,
            Set = (r, v) => Ui.Save(() => Svc.SetPatientBirth(A(r).Id, v)),
        });
        cols.Add(new SheetColumn
        {
            Key = "caseno", Header = "Fallnr.", Width = 92, Get = r => A(r).CaseNo, Visible = !overview,
            Editable = r => CanPatients && Ed(r) && A(r).PatientId != null,
            Set = (r, v) => Ui.Save(() => Svc.SetCaseNo(A(r).Id, v)),
        });
        cols.Add(new SheetColumn
        {
            Key = "station", Header = "Station", Width = 82, Kind = CellKind.Choice, Get = r => LookupText(A(r).StationId), Pill = r => PillOf(A(r).StationId),
            Options = _ => Opts(Cat.Station), OptionsOnly = true, Editable = Ed,
            Set = (r, v) => SetLookupField(A(r), "station_id", Cat.Station, v, A(r).StationId),
        });
        cols.Add(new SheetColumn
        {
            Key = "status", Header = "Status", Width = 90, Kind = CellKind.Choice, Get = r => LookupText(A(r).StatusId), Pill = r => PillOf(A(r).StatusId),
            Options = _ => Opts(Cat.Status), OptionsOnly = true, Editable = Ed, Align = Avalonia.Media.TextAlignment.Center,
            Set = (r, v) => SetLookupField(A(r), "status_id", Cat.Status, v, A(r).StatusId),
        });
        cols.Add(new SheetColumn
        {
            Key = "itn", Header = "ITN", Width = 48, Kind = CellKind.Choice, Get = r => A(r).Itn switch { 1 => "ja", 0 => "nein", _ => null },
            Options = _ => new[] { "ja", "nein" }, OptionsOnly = true, Editable = Ed,
            HeaderTip = "Intubationsnarkose geplant/erforderlich",
            Set = (r, v) => Patch(A(r), "itn", v.Length == 0 ? null : v.StartsWith("j", StringComparison.OrdinalIgnoreCase) ? 1L : 0L, A(r).Itn),
        });
        cols.Add(new SheetColumn
        {
            Key = "label", Header = "Intervention / Untersuchung", Width = overview ? 150 : 210, Kind = CellKind.Multi, Separators = "+;",
            Get = r => A(r).Label.Length > 0 ? A(r).Label : null, Options = ActivityOpts, Editable = Ed,
            HeaderTip = "Interventionsart(en) aus den Stammdaten (mehrere mit „+“ verbinden) oder Untersuchung als Freitext",
            Icon = overview ? null : r => A(r).IsIntervention ? Icons.Needle : null,
            Tooltip = r => A(r).IsIntervention ? $"Intervention: {A(r).ProcedureText}" + (A(r).MaterialCount > 0 ? $"\nDevices/Material: {A(r).MaterialCount}" : "") : null,
            Set = (r, v) => Ui.Save(() => Svc.SetActivityText(A(r).Id, v)),
        });
        cols.Add(new SheetColumn
        {
            Key = "staff", Header = "Personal", Width = overview ? 100 : 130, Kind = CellKind.Multi, Separators = ",;/+",
            Get = r => A(r).StaffText, Options = _ => StaffOpts(), Editable = Ed,
            HeaderTip = "Mitarbeiterkürzel oder Namen, mehrere mit Komma trennen (z. B. „Dr. M., MTA“)",
            Tooltip = r => A(r).ParticipantText is { Length: > 0 } pt ? "Beteiligte (Rollen): " + pt : null,
            Set = (r, v) => Ui.Save(() => Svc.SetStaffText(A(r).Id, v)),
        });
        if (withWorkarea)
            cols.Add(new SheetColumn
            {
                Key = "workarea", Header = "Raum", Width = 74, Kind = CellKind.Choice, Get = r => LookupText(A(r).WorkareaId),
                Options = _ => Opts(Cat.Workarea), OptionsOnly = true, Editable = Ed,
                Set = (r, v) => SetLookupField(A(r), "workarea_id", Cat.Workarea, v, A(r).WorkareaId),
            });
        cols.Add(new SheetColumn
        {
            Key = "duration", Header = "Dauer", Width = 64, Kind = CellKind.Number, Visible = !overview, Align = Avalonia.Media.TextAlignment.Right,
            HeaderTip = "Geplante Dauer in Minuten",
            Get = r => A(r).DurationPlanned is { } d ? d + " min" : null, Editable = Ed,
            Set = (r, v) => SetInt(A(r), "duration_planned", v, A(r).DurationPlanned, 1, 1440),
        });
        cols.Add(new SheetColumn
        {
            Key = "duration_actual", Header = "Dauer tats.", Width = 74, Kind = CellKind.Number, Visible = false, Align = Avalonia.Media.TextAlignment.Right,
            Get = r => A(r).DurationActual is { } d ? d + " min" : null, Editable = Ed,
            Set = (r, v) => SetInt(A(r), "duration_actual", v, A(r).DurationActual, 1, 1440),
        });
        cols.Add(new SheetColumn
        {
            Key = "consent", Header = "Aufklärung", Width = 92, Kind = CellKind.Choice, Visible = !overview,
            Get = r => LookupText(A(r).ConsentStatusId), Pill = r => PillOf(A(r).ConsentStatusId), Options = _ => Opts(Cat.ConsentStatus), OptionsOnly = true, Editable = Ed,
            Set = (r, v) => SetLookupField(A(r), "consent_status_id", Cat.ConsentStatus, v, A(r).ConsentStatusId),
        });
        cols.Add(new SheetColumn
        {
            Key = "urgency", Header = "Dringlichkeit", Width = 90, Kind = CellKind.Choice, Visible = false,
            Get = r => LookupText(A(r).UrgencyId), Pill = r => PillOf(A(r).UrgencyId), Options = _ => Opts(Cat.Urgency), OptionsOnly = true, Editable = Ed,
            Set = (r, v) => SetLookupField(A(r), "urgency_id", Cat.Urgency, v, A(r).UrgencyId),
        });
        cols.Add(new SheetColumn
        {
            Key = "anesthesia", Header = "Anästhesie (gepl.)", Width = 110, Kind = CellKind.Choice, Visible = false,
            Get = r => LookupText(A(r).AnesthesiaPlannedId), Options = _ => Opts(Cat.Anesthesia), OptionsOnly = true, Editable = Ed,
            Set = (r, v) => SetLookupField(A(r), "anesthesia_planned_id", Cat.Anesthesia, v, A(r).AnesthesiaPlannedId),
        });
        cols.Add(new SheetColumn
        {
            Key = "anesthesia_actual", Header = "Anästhesie (tats.)", Width = 110, Kind = CellKind.Choice, Visible = false,
            Get = r => LookupText(A(r).AnesthesiaActualId), Options = _ => Opts(Cat.Anesthesia), OptionsOnly = true, Editable = Ed,
            Set = (r, v) => SetLookupField(A(r), "anesthesia_actual_id", Cat.Anesthesia, v, A(r).AnesthesiaActualId),
        });
        cols.Add(new SheetColumn
        {
            Key = "responsible", Header = "Verantw. Arzt", Width = 96, Kind = CellKind.Choice, Visible = false,
            Get = r => Md.S(A(r).ResponsibleStaffId)?.Display, Options = _ => StaffOpts(), OptionsOnly = true, Editable = Ed,
            Set = async (r, v) =>
            {
                long? id = null;
                if (v.Length > 0) { var s = Md.FindStaff(v); if (s == null) { Toasts.Show("Unbekannter Mitarbeiter.", "warn"); return false; } id = s.Id; }
                return await Patch(A(r), "responsible_staff_id", id, A(r).ResponsibleStaffId);
            },
        });
        cols.Add(new SheetColumn { Key = "participants", Header = "Beteiligte / Rollen", Width = 170, Kind = CellKind.ReadOnly, Visible = false, Get = r => A(r).ParticipantText, Muted = true, HeaderTip = "Strukturierte Beteiligungsrollen – Bearbeitung in den Interventionsdetails" });
        cols.Add(TextCol("diagnosis", "Diagnose", 150, r => A(r).Diagnosis, Ed, false));
        cols.Add(TextCol("indication", "Indikation", 150, r => A(r).Indication, Ed, false));
        cols.Add(TextCol("material_need", "Materialbedarf", 140, r => A(r).MaterialNeed, Ed, false));
        cols.Add(new SheetColumn { Key = "devices", Header = "Devices", Width = 66, Kind = CellKind.ReadOnly, Visible = false, Align = Avalonia.Media.TextAlignment.Right, Get = r => A(r).MaterialCount > 0 ? A(r).MaterialCount.ToString() : null, HeaderTip = "Anzahl erfasster Material-/Device-Positionen" });
        cols.Add(TextCol("specifics", "Besonderheiten", 140, r => A(r).Specifics, Ed, false));
        var notes = TextCol("notes", "Bemerkung", 160, r => A(r).Notes, Ed, true);
        notes.Stretch = 1;
        cols.Add(notes);
        cols.Add(new SheetColumn { Key = "more", Header = "", Width = 30, MinWidth = 30, Kind = CellKind.Action, ActionIcon = Icons.DotsHorizontal, CanHide = false, Sortable = false });
        return cols;
    }

    static SheetColumn TextCol(string key, string header, double w, Func<object, string?> get, Func<object, bool> ed, bool visible) => new()
    {
        Key = key, Header = header, Width = w, Get = get, Editable = ed, Visible = visible,
        Set = (r, v) => Patch((Appointment)r, key, v.Length == 0 ? null : v, get(r)),
    };

    static async Task<bool> SetInt(Appointment a, string field, string v, int? cur, int min, int max)
    {
        long? val = null;
        var t = v.Replace("min", "").Trim();
        if (t.Length > 0)
        {
            if (!int.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) || n < min || n > max) { Toasts.Show($"Bitte ganze Zahl zwischen {min} und {max} eingeben.", "warn"); return false; }
            val = n;
        }
        return await Patch(a, field, val, cur);
    }

    /// <summary>Patientenzelle: Verknüpfen, Neuanlage (mit Dublettenprüfung) oder Namenskorrektur.</summary>
    public static async Task<bool> SetPatient(Appointment a, string text)
    {
        if (text.Length == 0)
        {
            if (a.PatientId != null && !await Dialogs.Confirm("Patient entfernen", $"Zuordnung von „{a.PatientName}“ zu diesem Termin aufheben? (Der Patientendatensatz bleibt erhalten.)", "Zuordnung aufheben")) return false;
            return (await Ui.Save(() => Svc.SetPatientByText(a.Id, null, false))).ok;
        }
        var (last, first, birth) = NeosService.ParseName(text);
        if (last.Length == 0) { Toasts.Show("Format: Nachname, Vorname (Geburtsdatum)", "warn"); return false; }
        bool rename = false;
        if (a.PatientId is { } pid)
        {
            var hist = await Ui.Load(() => Svc.GetPatientAppointments(pid), true);
            int others = hist?.Count(x => x.Id != a.Id) ?? 0;
            if (others == 0) rename = true;
            else
            {
                var r = await Dialogs.Show("Patientenname geändert", new TextBlock
                {
                    Text = $"Der bisher zugeordnete Patient „{a.PatientName}“ hat {others} weitere Termin(e).\n\nSoll der Name dieses Patienten korrigiert werden (betrifft alle seine Termine) oder handelt es sich um einen anderen Patienten?",
                    TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.None,
                }, new[] { ("cancel", "Abbrechen", "secondary"), ("other", "Anderer Patient", "secondary"), ("rename", "Namen korrigieren", "primary") }, 520, Icons.Account);
                if (r == "cancel" || r == null) return false;
                rename = r == "rename";
            }
        }
        if (!rename)
        {
            var dup = await Ui.Load(() => Svc.FindDuplicates(last, first, birth, null), true) ?? new();
            var exact = dup.Where(p => Text.Fold(p.LastName) == Text.Fold(last) && Text.Fold(p.FirstName ?? "") == Text.Fold(first ?? "")).ToList();
            var similar = dup.Where(p => !exact.Contains(p) && p.Id != a.PatientId).ToList();
            if (exact.Count > 1 && birth == null || exact.Count == 0 && similar.Count > 0)
            {
                var choices = (exact.Count > 1 ? exact : similar).ToList();
                var list = new ListBox { ItemsSource = choices.Select(p => p.ToString()).ToList(), SelectedIndex = 0, MaxHeight = 260 };
                var r = await Dialogs.Show(exact.Count > 1 ? "Mehrere Patienten mit diesem Namen" : "Möglicherweise bereits vorhanden",
                    Look.V(10, new TextBlock { Text = exact.Count > 1 ? "Bitte den richtigen Patienten auswählen oder das Geburtsdatum mit angeben:" : $"Zu „{text}“ existieren ähnliche Patienten. Einen vorhandenen Patienten zuordnen, um Doppelanlagen zu vermeiden?", TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.None }, list),
                    new[] { ("cancel", "Abbrechen", "secondary"), ("new", "Neuen Patienten anlegen", "secondary"), ("link", "Ausgewählten zuordnen", "primary") }, 560, Icons.AccountSearch);
                if (r is "cancel" or null) return false;
                if (r == "link" && list.SelectedIndex >= 0)
                {
                    var p = choices[list.SelectedIndex];
                    return await Ui.Save(() => Svc.SetPatientLink(a.Id, p.Id, "Zuordnung bei Eingabe"));
                }
                if (r == "new")
                {
                    var (ok, newId) = await Ui.Save(() => Svc.CreatePatient(new Patient { LastName = last, FirstName = first, BirthDate = DateUtil.ParseDate(birth) is { } bd ? DateUtil.Iso(bd) : null, BirthYear = int.TryParse(birth, out var y) ? y : null, StationId = a.StationId }, true));
                    if (!ok) return false;
                    return await Ui.Save(() => Svc.SetPatientLink(a.Id, newId, "Neuanlage bei Eingabe"));
                }
            }
        }
        return (await Ui.Save(() => Svc.SetPatientByText(a.Id, text, rename))).ok;
    }

    // ================================================================ Neuanlage aus freier Zeile
    public static Func<string, string, Task<object?>> NewRowHandler(Func<string> date, Func<long?> workarea, Func<List<SheetColumn>> cols, string kind = "exam")
    {
        return async (colKey, text) =>
        {
            var a = new Appointment { Date = date(), WorkareaId = workarea(), Kind = kind, DurationPlanned = int.TryParse(Md.Setting("default_duration", "30"), out var dd) ? dd : null };
            if (colKey == "time")
            {
                var t = DateUtil.ParseTime(text);
                if (t is null) { Toasts.Show("Ungültige Uhrzeit.", "warn"); return null; }
                a.Time = t.Value.ToString("HH:mm");
            }
            if (colKey == "date")
            {
                var d = DateUtil.ParseDate(text);
                if (d is null) { Toasts.Show("Ungültiges Datum.", "warn"); return null; }
                a.Date = DateUtil.Iso(d.Value);
            }
            if (colKey == "station" && ResolveLookup(Cat.Station, text) is { } st) a.StationId = st.Id;
            if (colKey == "workarea" && ResolveLookup(Cat.Workarea, text) is { } wa) a.WorkareaId = wa.Id;
            var (ok, id) = await Ui.Save(() => Svc.CreateAppointment(a));
            if (!ok) return null;
            var created = await Ui.Load(() => Svc.GetAppointment(id));
            if (created == null) return null;
            if (colKey is not ("time" or "date" or "station" or "workarea"))
            {
                var col = cols().FirstOrDefault(c => c.Key == colKey);
                if (col?.Set != null && !await col.Set(created, text))
                {
                    Toasts.Show("Termin wurde angelegt, die Eingabe im Feld „" + col.Header + "“ jedoch nicht übernommen.", "warn");
                }
                created = await Ui.Load(() => Svc.GetAppointment(id)) ?? created;
            }
            return created;
        };
    }

    // ================================================================ Kontextmenü / Aktionen
    public static void ContextMenu(SheetGrid.ContextMenuRequest req, Func<Task> reload)
    {
        if (req.Row is not Appointment a) return;
        var sel = req.SelectedRows.OfType<Appointment>().ToList();
        if (sel.Count == 0) sel.Add(a);
        if (!CanPlan) { AddViewItems(req, a); return; }
        var st = req.Sub("Status setzen", Icons.Flag);
        st.ItemsSource = Md.Of(Cat.Status).Select(l =>
        {
            var mi = new MenuItem { Header = l.Name, Icon = Look.Dot(l.Color) };
            mi.Click += async (_, _) => { foreach (var x in sel) await Patch(x, "status_id", l.Id, x.StatusId); };
            return mi;
        }).ToList();
        var wa = req.Sub("Arbeitsbereich ändern", Icons.HospitalBuilding);
        wa.ItemsSource = Md.Of(Cat.Workarea).Select(l =>
        {
            var mi = new MenuItem { Header = l.Name };
            mi.Click += async (_, _) => { foreach (var x in sel) await Ui.Save(() => Svc.MoveAppointment(x.Id, x.Date, null, l.Id)); };
            return mi;
        }).ToList();
        req.Add("Verschieben auf Datum …", Icons.CalendarRange, async () =>
        {
            var d = await Dialogs.PickDate("Termin verschieben", a.DateValue, sel.Count > 1 ? $"{sel.Count} Termine verschieben (Uhrzeit und Bereich bleiben erhalten)." : $"{a.PatientName} – {a.Label}");
            if (d == null) return;
            foreach (var x in sel) await Ui.Save(() => Svc.MoveAppointment(x.Id, DateUtil.Iso(d.Value), null, null));
            Toasts.Show($"{sel.Count} Termin(e) auf {DateUtil.De2(d.Value)} verschoben.", "ok");
        });
        req.Add("Kopieren auf Datum …", Icons.ContentCopy, async () =>
        {
            var d = await Dialogs.PickDate("Termin kopieren", a.DateValue.AddDays(1), "Kopie mit Status „geplant“ (Material-Chargen und UDI werden nicht kopiert).");
            if (d == null) return;
            foreach (var x in sel) await Ui.Save(() => Svc.CopyAppointment(x.Id, DateUtil.Iso(d.Value), null, null));
            Toasts.Show($"{sel.Count} Termin(e) nach {DateUtil.De2(d.Value)} kopiert.", "ok");
        });
        req.Separator();
        if (a.PatientId != null && AppState.Can(Perm.Plan))
            req.Add("Aufklärung anlegen/öffnen", Icons.ShieldCheckOutline, async () =>
            {
                var (ok, _) = await Ui.Save(() => Svc.CreateConsentForAppointment(a.Id));
                if (ok) Toasts.Show("Aufklärung ist im Modul Aufklärungen eingetragen (Vortag, organisatorischer Status).", "ok");
            });
        AddViewItems(req, a);
    }

    static void AddViewItems(SheetGrid.ContextMenuRequest req, Appointment a)
    {
        req.Add(a.IsIntervention ? "Interventionsdetails, Material & Devices …" : "Termindetails …", Icons.TextBoxOutline, () => _ = AppointmentDetail.Open(a.Id));
        if (a.PatientId is { } pid && AppState.Can(Perm.PatientsView))
            req.Add("Patient öffnen", Icons.Account, async () =>
            {
                await MainWindow.Instance!.Navigate("patients");
                MainWindow.Instance.GetModule<PatientsModule>()?.SelectPatient(pid);
            });
        req.Add("Änderungsverlauf …", Icons.History, () => _ = ShowHistory("appointments", a.Id, $"{a.PatientName} – {a.Label} ({DateUtil.De2(a.DateValue)})"));
    }

    public static async Task DeleteRows(IReadOnlyList<object> rows)
    {
        var list = rows.OfType<Appointment>().ToList();
        if (list.Count == 0 || !CanPlan) return;
        var text = list.Count == 1 ? $"Termin {list[0].Time} „{list[0].PatientName} – {list[0].Label}“ am {DateUtil.De2(list[0].DateValue)} löschen?" : $"{list.Count} Termine löschen?";
        if (list.Any(x => x.MaterialCount > 0)) text += "\n\nAchtung: Es sind dokumentierte Materialien/Devices vorhanden. Für abgesagte Eingriffe besser den Status „Abgesagt“ setzen (bleibt für Auswertungen nachvollziehbar).";
        if (!await Dialogs.Confirm("Termin löschen", text + "\n\nDer Vorgang wird im Änderungsprotokoll festgehalten.", "Löschen", true)) return;
        int n = 0;
        foreach (var a in list) if (await Ui.Save(() => Svc.Delete("appointments", a.Id))) n++;
        if (n > 0) Toasts.Show($"{n} Termin(e) gelöscht.", "ok");
    }

    public static string DragPayload(IReadOnlyList<object> rows) => string.Join(",", rows.OfType<Appointment>().Select(a => a.Id));

    /// <summary>Ablage per Drag-and-drop: verschieben (bzw. kopieren mit Strg) auf Tag/Arbeitsbereich.</summary>
    public static async Task Drop(string payload, string date, long? workareaId, bool copy)
    {
        if (!CanPlan) { Toasts.Show("Keine Planungsberechtigung.", "warn"); return; }
        var ids = payload.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(long.Parse).ToList();
        int n = 0;
        foreach (var id in ids)
            if (copy ? (await Ui.Save(() => Svc.CopyAppointment(id, date, null, workareaId))).ok : await Ui.Save(() => Svc.MoveAppointment(id, date, null, workareaId))) n++;
        if (n > 0) Toasts.Show($"{n} Termin(e) {(copy ? "kopiert" : "verschoben")} → {DateUtil.De2(DateOnly.ParseExact(date, "yyyy-MM-dd"))}{(workareaId != null ? " · " + Md.L(workareaId)?.Name : "")}.", "ok");
    }

    public static async Task ShowHistory(string entity, long id, string title)
    {
        var h = await Ui.Load(() => Svc.GetHistory(entity, id));
        if (h == null) return;
        var grid = new SheetGrid { AutoHeight = false, Height = 420, AllowSort = true, EmptyText = "Keine Einträge im Änderungsprotokoll." };
        grid.Columns.Add(new SheetColumn { Key = "ts", Header = "Zeitpunkt", Width = 140, Get = r => ((AuditEntry)r).Ts });
        grid.Columns.Add(new SheetColumn { Key = "user", Header = "Benutzer", Width = 90, Get = r => ((AuditEntry)r).UserName });
        grid.Columns.Add(new SheetColumn { Key = "action", Header = "Aktion", Width = 80, Get = r => AuditAction(((AuditEntry)r).Action) });
        grid.Columns.Add(new SheetColumn { Key = "field", Header = "Feld", Width = 120, Get = r => ((AuditEntry)r).Field });
        grid.Columns.Add(new SheetColumn { Key = "old", Header = "Vorher", Width = 150, Get = r => ((AuditEntry)r).OldValue });
        grid.Columns.Add(new SheetColumn { Key = "new", Header = "Nachher", Width = 150, Stretch = 1, Get = r => ((AuditEntry)r).NewValue ?? ((AuditEntry)r).Info });
        grid.SetRows(h);
        await Dialogs.Show("Änderungsverlauf – " + title, grid, new[] { ("ok", "Schließen", "primary") }, 900, Icons.History);
    }

    public static string AuditAction(string a) => a switch
    {
        "insert" => "angelegt", "update" => "geändert", "delete" => "gelöscht", "move" => "verschoben", "login" => "Anmeldung", "login_failed" => "Anmeldung fehlgeschl.",
        "logout" => "Abmeldung", "export" => "Export", "backup" => "Sicherung", "restore" => "Wiederherstellung", "reassign" => "Neuzuordnung", "merge" => "Zusammenführung", _ => a
    };

    public static Color? StationAccent(Appointment a)
    {
        var l = Md.L(a.StationId);
        if (l?.TextColor is { } tc && Color.TryParse(tc, out var c)) return Look.Lighten(c, 0.15);
        return l?.Color is { } bc && Color.TryParse(bc, out var c2) ? Look.Darken(c2, 0.15) : null;
    }

    public static bool IsCancelled(Appointment a) => Md.L(a.StatusId)?.Has(LookupFlags.Cancelled) == true;
    public static bool IsRunning(Appointment a) => Md.L(a.StatusId)?.Has(LookupFlags.Running) == true;

    /// <summary>Konfiguriert eine Tabelle mit allen Standardfunktionen der Terminplanung.</summary>
    public static SheetGrid CreateGrid(string id, List<SheetColumn> cols, Func<string>? newDate, Func<long?>? newWorkarea, Func<Task> reload, bool autoHeight, string kind = "exam")
    {
        var g = new SheetGrid { GridId = id, AutoHeight = autoHeight, RowKey = r => ((Appointment)r).Id };
        g.Columns.AddRange(cols);
        g.LoadPrefs();
        g.RowMuted = r => IsCancelled((Appointment)r);
        g.RowOpen = r => _ = AppointmentDetail.Open(((Appointment)r).Id);
        g.BuildContextMenu = req => ContextMenu(req, reload);
        g.DeleteRows = DeleteRows;
        g.DeleteRowsLabel = "Termin(e) löschen …";
        foreach (var c in cols.Where(c => c.Key == "more")) c.Click = (r, ctl) => _ = AppointmentDetail.Open(((Appointment)r).Id);
        if (CanPlan)
        {
            g.DragFormat = DragFormat;
            g.DragPayload = DragPayload;
            if (newDate != null)
            {
                g.NewRow = NewRowHandler(newDate, newWorkarea ?? (() => null), () => g.Columns, kind);
                g.DropPayload = (payload, target, copy) => Drop(payload, newDate(), newWorkarea?.Invoke() ?? (target as Appointment)?.WorkareaId, copy);
            }
        }
        return g;
    }
}
