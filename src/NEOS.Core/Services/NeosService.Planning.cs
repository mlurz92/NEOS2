using System.Text.RegularExpressions;
using Dapper;
using Microsoft.Data.Sqlite;
using NEOS.Core.Models;
using NEOS.Core.Util;

namespace NEOS.Core.Services;

public sealed partial class NeosService
{
    private const string AppSelect = @"
SELECT a.*, p.last_name, p.first_name, p.birth_date, p.birth_year, p.sex, p.patient_no, c.case_no,
  (SELECT group_concat(n, ' + ') FROM (SELECT COALESCE(l.name, pr.type_name) n FROM procedures pr LEFT JOIN lookups l ON l.id=pr.type_id WHERE pr.appointment_id=a.id ORDER BY pr.sort_order)) AS procedure_text,
  (SELECT group_concat(type_id) FROM procedures pr WHERE pr.appointment_id=a.id) AS procedure_ids,
  (SELECT group_concat(COALESCE(s.short_code, s.name) || COALESCE(' (' || r.short_code || ')', ''), ', ') FROM participants pa JOIN staff s ON s.id=pa.staff_id LEFT JOIN lookups r ON r.id=pa.role_id WHERE pa.appointment_id=a.id) AS participant_text,
  (SELECT count(*) FROM materials m WHERE m.appointment_id=a.id) AS material_count,
  (SELECT max(co.id) FROM consents co WHERE co.appointment_id=a.id AND co.deleted=0) AS consent_id
FROM appointments a LEFT JOIN patients p ON p.id=a.patient_id LEFT JOIN cases c ON c.id=a.case_id";

    private static string D(string s) => DateUtil.ParseDate(s) is { } d ? DateUtil.Iso(d) : throw new NeosException("Ungültiges Datum: " + s, "validation");

    public List<Appointment> GetAppointments(string from, string to)
    {
        Need(Perm.PatientsView);
        return Read(c => c.Query<Appointment>(AppSelect + " WHERE a.deleted=0 AND a.date BETWEEN @f AND @t ORDER BY a.date, a.time IS NULL, a.time, a.id",
            new { f = D(from), t = D(to) }).ToList());
    }

    public List<Appointment> GetInterventions(string from, string to)
    {
        Need(Perm.PatientsView);
        return Read(c => c.Query<Appointment>(AppSelect + " WHERE a.deleted=0 AND a.kind='intervention' AND a.date BETWEEN @f AND @t ORDER BY a.date, a.time IS NULL, a.time, a.id",
            new { f = D(from), t = D(to) }).ToList());
    }

    public Appointment? GetAppointment(long id)
    {
        Need(Perm.PatientsView);
        return Read(c => c.QueryFirstOrDefault<Appointment>(AppSelect + " WHERE a.id=@id", new { id }));
    }

    public long CreateAppointment(Appointment a)
    {
        Need(PlanOrInt);
        var date = D(a.Date);
        var time = a.Time is null ? null : DateUtil.ParseTime(a.Time)?.ToString("HH:mm") ?? throw new NeosException("Ungültige Uhrzeit", "validation");
        return Write((c, tx) =>
        {
            var md = _ctx.GetCachedMasterData(c, LoadMasterData);
            var status = a.StatusId ?? md.Of(Cat.Status).FirstOrDefault(l => l.Has(LookupFlags.Planned))?.Id;
            var vals = new Dictionary<string, object?>
            {
                ["date"] = date, ["time"] = time, ["workarea_id"] = a.WorkareaId, ["kind"] = a.Kind is "intervention" ? "intervention" : "exam",
                ["exam_label"] = Text.Clean(a.ExamLabel), ["station_id"] = a.StationId, ["status_id"] = status, ["itn"] = a.Itn,
                ["patient_id"] = a.PatientId, ["case_id"] = a.CaseId, ["duration_planned"] = a.DurationPlanned, ["urgency_id"] = a.UrgencyId,
                ["consent_status_id"] = a.ConsentStatusId ?? (a.Kind == "intervention" ? md.Of(Cat.ConsentStatus).FirstOrDefault(l => l.Has(LookupFlags.Pending))?.Id : null),
                ["notes"] = Text.Clean(a.Notes), ["diagnosis"] = Text.Clean(a.Diagnosis), ["indication"] = Text.Clean(a.Indication),
                ["responsible_staff_id"] = a.ResponsibleStaffId, ["staff_text"] = Text.Clean(a.StaffText),
            };
            var id = InsertRaw(c, tx, "appointments", vals);
            Audit(c, tx, "insert", "appointments", id, info: $"{date} {time}");
            return id;
        });
    }

    public void MoveAppointment(long id, string date, string? time, long? workareaId)
    {
        Need(PlanOrInt);
        var ch = new Dictionary<string, object?> { ["date"] = D(date) };
        if (time != null) ch["time"] = DateUtil.ParseTime(time)?.ToString("HH:mm");
        if (workareaId != null) ch["workarea_id"] = workareaId;
        Write((c, tx) => PatchRaw(c, tx, "appointments", id, ch, null));
    }

    public long CopyAppointment(long id, string date, string? time, long? workareaId)
    {
        Need(PlanOrInt);
        return Write((c, tx) =>
        {
            var src = (IDictionary<string, object?>)c.QueryFirst("SELECT * FROM appointments WHERE id=@id", new { id }, tx);
            var md = _ctx.GetCachedMasterData(c, LoadMasterData);
            var vals = Def("appointments").Cols.ToDictionary(k => k, k => src[k]);
            vals["date"] = D(date);
            if (time != null) vals["time"] = DateUtil.ParseTime(time)?.ToString("HH:mm");
            if (workareaId != null) vals["workarea_id"] = workareaId;
            // Ablaufdaten werden nicht kopiert
            vals["duration_actual"] = null; vals["start_actual"] = null; vals["end_actual"] = null; vals["anesthesia_actual_id"] = null;
            vals["status_id"] = md.Of(Cat.Status).FirstOrDefault(l => l.Has(LookupFlags.Planned))?.Id;
            var nid = InsertRaw(c, tx, "appointments", vals);
            c.Execute("INSERT INTO procedures(id,appointment_id,type_id,type_name,sort_order) SELECT neos_newid(),@n,type_id,type_name,sort_order FROM procedures WHERE appointment_id=@id", new { n = nid, id }, tx);
            c.Execute("INSERT INTO participants(id,appointment_id,staff_id,role_id,sort_order,created_at,created_by) SELECT neos_newid(),@n,staff_id,role_id,sort_order,@t,@u FROM participants WHERE appointment_id=@id", new { n = nid, id, t = DateUtil.NowIso(), u = User }, tx);
            Audit(c, tx, "insert", "appointments", nid, info: $"Kopie von Termin {id}");
            return nid;
        });
    }

    public void SetProcedures(long appointmentId, List<long> typeIds)
    {
        Need(PlanOrInt);
        Write((c, tx) => SetProceduresRaw(c, tx, appointmentId, typeIds));
    }

    private void SetProceduresRaw(SqliteConnection c, SqliteTransaction tx, long appointmentId, List<long> typeIds)
    {
        var old = c.Query<long>("SELECT type_id FROM procedures WHERE appointment_id=@a ORDER BY sort_order", new { a = appointmentId }, tx).ToList();
        if (old.SequenceEqual(typeIds)) return;
        c.Execute("DELETE FROM procedures WHERE appointment_id=@a", new { a = appointmentId }, tx);
        int i = 0;
        foreach (var t in typeIds.Distinct())
        {
            var name = c.ExecuteScalar<string?>("SELECT name FROM lookups WHERE id=@t AND category='intervention_type'", new { t }, tx)
                       ?? throw new NeosException("Unbekannte Interventionsart.", "validation");
            c.Execute("INSERT INTO procedures(id,appointment_id,type_id,type_name,sort_order) VALUES(neos_newid(),@a,@t,@n,@s)", new { a = appointmentId, t, n = name, s = i++ }, tx);
        }
        c.Execute("UPDATE appointments SET version=version+1, modified_at=@at, modified_by=@by WHERE id=@a", new { a = appointmentId, at = DateUtil.NowIso(), by = User }, tx);
        Audit(c, tx, "update", "appointments", appointmentId, "procedures", string.Join(",", old), string.Join(",", typeIds));
    }

    /// <summary>
    /// Freitext der Spalte „Intervention/Untersuchung“: Entsprechen alle durch „+“ oder „;“ getrennten Teile bekannten
    /// Interventionsarten, wird der Termin als Intervention mit diesen Teilprozeduren geführt, sonst als Untersuchung.
    /// </summary>
    public void SetActivityText(long appointmentId, string? text)
    {
        Need(PlanOrInt);
        Write((c, tx) =>
        {
            var md = _ctx.GetCachedMasterData(c, LoadMasterData);
            var t = Text.Clean(text);
            var parts = t is null ? new List<string>() : t.Split(new[] { '+', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
            var types = parts.Select(p => md.Lookups.FirstOrDefault(l => l.Category == Cat.InterventionType &&
                (string.Equals(l.Name, p, StringComparison.OrdinalIgnoreCase) || string.Equals(l.ShortCode, p, StringComparison.OrdinalIgnoreCase)))).ToList();
            if (parts.Count > 0 && types.All(x => x != null))
            {
                PatchRaw(c, tx, "appointments", appointmentId, new() { ["kind"] = "intervention", ["exam_label"] = null }, null);
                SetProceduresRaw(c, tx, appointmentId, types.Select(x => x!.Id).ToList());
                var cs = c.ExecuteScalar<long?>("SELECT consent_status_id FROM appointments WHERE id=@a", new { a = appointmentId }, tx);
                if (cs is null && md.Of(Cat.ConsentStatus).FirstOrDefault(l => l.Has(LookupFlags.Pending)) is { } pend)
                    PatchRaw(c, tx, "appointments", appointmentId, new() { ["consent_status_id"] = pend.Id }, null);
            }
            else
            {
                PatchRaw(c, tx, "appointments", appointmentId, new() { ["kind"] = "exam", ["exam_label"] = t }, null);
                SetProceduresRaw(c, tx, appointmentId, new List<long>());
            }
        });
    }

    private static readonly Regex BirthInName = new(@"\(\s*([0-9.]{4,10})\s*\)\s*$");

    internal static (string last, string? first, string? birth) ParseName(string text)
    {
        string? birth = null;
        var m = BirthInName.Match(text);
        if (m.Success) { birth = m.Groups[1].Value; text = text[..m.Index]; }
        text = text.Trim();
        var i = text.IndexOf(',');
        if (i < 0) return (text, null, birth);
        var first = Text.Clean(text[(i + 1)..]);
        return (text[..i].Trim(), first, birth);
    }

    /// <summary>
    /// Patientenspalte: Eingabe „Nachname, Vorname (Geburtsdatum)“. Existiert genau ein passender Patient, wird verknüpft;
    /// bei renameExisting wird der bislang verknüpfte Patient korrigiert, sonst ein neuer Patient angelegt.
    /// </summary>
    public long? SetPatientByText(long appointmentId, string? nameText, bool renameExisting)
    {
        Need(Perm.Plan);
        return Write<long?>((c, tx) =>
        {
            var app = c.QueryFirst<(long? pid, long? station, long? caseId)>("SELECT patient_id, station_id, case_id FROM appointments WHERE id=@id", new { id = appointmentId }, tx);
            if (Text.Clean(nameText) is null)
            {
                PatchRaw(c, tx, "appointments", appointmentId, new() { ["patient_id"] = null, ["case_id"] = null }, null);
                return null;
            }
            var (last, first, birthText) = ParseName(nameText!);
            if (last.Length == 0) throw new NeosException("Bitte Nachnamen eingeben (Format: Nachname, Vorname).", "validation");
            var bd = DateUtil.ParseDate(birthText);
            int? by = bd is null && int.TryParse(birthText, out var y) && y > 1880 && y <= DateTime.Now.Year ? y : null;

            var match = c.Query<long>(@"SELECT id FROM patients WHERE deleted=0 AND neos_fold(last_name)=neos_fold(@last)
                AND COALESCE(neos_fold(first_name),'')=COALESCE(neos_fold(@first),'')
                AND (@bd IS NULL OR birth_date=@bd) AND (@by IS NULL OR birth_year=@by OR substr(birth_date,1,4)=CAST(@by AS TEXT))",
                new { last, first, bd = bd is null ? null : DateUtil.Iso(bd.Value), by }, tx).ToList();

            if (renameExisting && app.pid is { } pid && !match.Contains(pid) && match.Count == 0)
            {
                var ch = new Dictionary<string, object?> { ["last_name"] = last, ["first_name"] = first };
                if (bd != null) ch["birth_date"] = DateUtil.Iso(bd.Value);
                if (by != null) ch["birth_year"] = by;
                PatchRaw(c, tx, "patients", pid, ch, null);
                return pid;
            }
            long target;
            if (match.Count >= 1 && (app.pid is null || !match.Contains(app.pid.Value))) target = match[0];
            else if (app.pid is { } p0 && match.Contains(p0)) return p0;
            else
            {
                target = InsertRaw(c, tx, "patients", new()
                {
                    ["last_name"] = last, ["first_name"] = first, ["birth_date"] = bd is null ? null : DateUtil.Iso(bd.Value),
                    ["birth_year"] = by ?? bd?.Year, ["station_id"] = app.station
                });
                Audit(c, tx, "insert", "patients", target, info: "aus Planungstabelle");
            }
            var old = app.pid;
            PatchRaw(c, tx, "appointments", appointmentId, new() { ["patient_id"] = target, ["case_id"] = null }, null);
            c.Execute("UPDATE consents SET patient_id=@t WHERE appointment_id=@a AND deleted=0", new { t = target, a = appointmentId }, tx);
            if (old is { } o && renameExisting) RemoveOrphanPatient(c, tx, o);
            return target;
        });
    }

    private void RemoveOrphanPatient(SqliteConnection c, SqliteTransaction tx, long pid)
    {
        var refs = c.ExecuteScalar<long>("SELECT (SELECT count(*) FROM appointments WHERE patient_id=@p AND deleted=0)+(SELECT count(*) FROM consents WHERE patient_id=@p AND deleted=0)+(SELECT count(*) FROM cases WHERE patient_id=@p)", new { p = pid }, tx);
        if (refs == 0)
        {
            c.Execute("UPDATE patients SET deleted=1, version=version+1 WHERE id=@p", new { p = pid }, tx);
            Audit(c, tx, "delete", "patients", pid, info: "verwaister Patientendatensatz nach Neuzuordnung");
        }
    }

    public void SetPatientLink(long appointmentId, long? patientId, string? reason)
    {
        Need(Perm.Plan);
        Write((c, tx) =>
        {
            var old = c.ExecuteScalar<long?>("SELECT patient_id FROM appointments WHERE id=@a", new { a = appointmentId }, tx);
            if (old == patientId) return;
            PatchRaw(c, tx, "appointments", appointmentId, new() { ["patient_id"] = patientId, ["case_id"] = null }, null);
            c.Execute("UPDATE consents SET patient_id=@p WHERE appointment_id=@a AND deleted=0", new { p = patientId, a = appointmentId }, tx);
            Audit(c, tx, "reassign", "appointments", appointmentId, "patient_id", old, patientId, reason ?? "Patientenzuordnung geändert");
        });
    }

    public void SetPatientBirth(long appointmentId, string? birthText)
    {
        Need(Perm.Plan);
        Write((c, tx) =>
        {
            var pid = c.ExecuteScalar<long?>("SELECT patient_id FROM appointments WHERE id=@a", new { a = appointmentId }, tx)
                      ?? throw new NeosException("Bitte zuerst den Patienten eintragen.", "validation");
            var t = Text.Clean(birthText);
            var ch = new Dictionary<string, object?>();
            if (t is null) { ch["birth_date"] = null; ch["birth_year"] = null; }
            else if (t.Length == 4 && int.TryParse(t, out var y) && y > 1880 && y <= DateTime.Now.Year) { ch["birth_year"] = (long)y; ch["birth_date"] = null; }
            else if (DateUtil.ParseDate(t) is { } d && d <= DateUtil.Today && d.Year > 1880) { ch["birth_date"] = DateUtil.Iso(d); ch["birth_year"] = (long)d.Year; }
            else throw new NeosException("Ungültiges Geburtsdatum (TT.MM.JJJJ oder Geburtsjahr JJJJ).", "validation");
            PatchRaw(c, tx, "patients", pid, ch, null);
        });
    }

    public void SetCaseNo(long appointmentId, string? caseNo)
    {
        Need(Perm.Plan);
        Write((c, tx) =>
        {
            var (pid, date, station) = c.QueryFirst<(long? pid, string date, long? station)>("SELECT patient_id, date, station_id FROM appointments WHERE id=@a", new { a = appointmentId }, tx);
            var no = Text.Clean(caseNo);
            if (no is null) { PatchRaw(c, tx, "appointments", appointmentId, new() { ["case_id"] = null }, null); return; }
            if (pid is null) throw new NeosException("Bitte zuerst den Patienten eintragen.", "validation");
            var other = c.ExecuteScalar<long?>("SELECT patient_id FROM cases WHERE case_no=@no AND patient_id<>@pid LIMIT 1", new { no, pid }, tx);
            if (other != null) throw new NeosException($"Die Fallnummer {no} ist bereits einem anderen Patienten zugeordnet.", "validation");
            var cid = c.ExecuteScalar<long?>("SELECT id FROM cases WHERE case_no=@no AND patient_id=@pid", new { no, pid }, tx);
            if (cid is null)
            {
                cid = InsertRaw(c, tx, "cases", new() { ["patient_id"] = pid, ["case_no"] = no, ["admission_date"] = date, ["station_id"] = station });
                Audit(c, tx, "insert", "cases", cid, info: no);
            }
            PatchRaw(c, tx, "appointments", appointmentId, new() { ["case_id"] = cid }, null);
        });
    }

    internal static IEnumerable<string> StaffTokens(string? text) =>
        (text ?? "").Split(new[] { ',', ';', '/', '+', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>
    /// Personalspalte (Freitext). Als Mitarbeiter erkannte Kürzel werden als Beteiligte OHNE Rolle übernommen
    /// (keine automatische Wertung als Hauptinterventionalist). Bereits mit Rolle erfasste Beteiligte bleiben unverändert.
    /// </summary>
    public void SetStaffText(long appointmentId, string? text)
    {
        Need(PlanOrInt);
        Write((c, tx) =>
        {
            var md = _ctx.GetCachedMasterData(c, LoadMasterData);
            PatchRaw(c, tx, "appointments", appointmentId, new() { ["staff_text"] = Text.Clean(text) }, null);
            var ids = StaffTokens(text).Select(md.FindStaff).Where(s => s != null).Select(s => s!.Id).Distinct().ToList();
            var existing = c.Query<(long id, long staff, long? role)>("SELECT id, staff_id, role_id FROM participants WHERE appointment_id=@a", new { a = appointmentId }, tx).ToList();
            foreach (var e in existing.Where(e => e.role is null && !ids.Contains(e.staff)))
            {
                c.Execute("DELETE FROM participants WHERE id=@id", new { e.id }, tx);
                Audit(c, tx, "delete", "participants", e.id, info: $"staff {e.staff} (aus Personalspalte entfernt)");
            }
            int s = existing.Count;
            foreach (var sid in ids.Where(i => existing.All(e => e.staff != i)))
            {
                var pid = InsertRaw(c, tx, "participants", new() { ["appointment_id"] = appointmentId, ["staff_id"] = sid, ["role_id"] = null, ["sort_order"] = s++ });
                Audit(c, tx, "insert", "participants", pid, info: $"staff {sid} aus Personalspalte");
            }
        });
    }

    public List<Participant> GetParticipants(long appointmentId) { Need(Perm.PatientsView); return Read(c => c.Query<Participant>("SELECT * FROM participants WHERE appointment_id=@a ORDER BY sort_order, id", new { a = appointmentId }).ToList()); }
    public List<Procedure> GetProcedures(long appointmentId) { Need(Perm.PatientsView); return Read(c => c.Query<Procedure>("SELECT * FROM procedures WHERE appointment_id=@a ORDER BY sort_order", new { a = appointmentId }).ToList()); }
    public List<Material> GetMaterials(long appointmentId) { Need(Perm.PatientsView); return Read(c => c.Query<Material>("SELECT * FROM materials WHERE appointment_id=@a ORDER BY sort_order, id", new { a = appointmentId }).ToList()); }

    /// <summary>Konflikthinweise: Überschneidungen je Arbeitsbereich, Doppelbelegung von Personal und Patienten, fehlende Aufklärung.</summary>
    public List<Conflict> GetConflicts(string from, string to)
    {
        Need(Perm.PatientsView);
        var apps = GetAppointments(from, to);
        return Read(c => ComputeConflicts(apps, c.Query<Participant>("SELECT pa.* FROM participants pa JOIN appointments a ON a.id=pa.appointment_id WHERE a.date BETWEEN @f AND @t AND a.deleted=0", new { f = D(from), t = D(to) }).ToList(), _ctx.GetCachedMasterData(c, LoadMasterData)));
    }

    public static List<Conflict> ComputeConflicts(List<Appointment> apps, List<Participant> parts, MasterData md)
    {
        var res = new List<Conflict>();
        bool Cancelled(Appointment a) => md.L(a.StatusId)?.Has(LookupFlags.Cancelled) == true;
        var act = apps.Where(a => !Cancelled(a) && a.StartMinutes != null).ToList();
        int End(Appointment a) => a.StartMinutes!.Value + Math.Max(a.DurationPlanned ?? 30, 5);
        bool Overlap(Appointment x, Appointment y) => x.Date == y.Date && x.StartMinutes < End(y) && y.StartMinutes < End(x);
        for (int i = 0; i < act.Count; i++)
        for (int j = i + 1; j < act.Count; j++)
        {
            var x = act[i]; var y = act[j];
            if (!Overlap(x, y)) continue;
            if (x.WorkareaId != null && x.WorkareaId == y.WorkareaId)
                res.Add(new Conflict { Message = $"{DateUtil.DeShort(x.DateValue)} {md.L(x.WorkareaId)?.Name}: Zeitüberschneidung {x.Time} {x.PatientShort} / {y.Time} {y.PatientShort}", AppointmentId = y.Id });
            if (x.PatientId != null && x.PatientId == y.PatientId)
                res.Add(new Conflict { Message = $"{DateUtil.DeShort(x.DateValue)}: Patient {x.PatientShort} zeitgleich doppelt geplant ({x.Time}/{y.Time})", AppointmentId = y.Id });
            var sx = parts.Where(p => p.AppointmentId == x.Id).Select(p => p.StaffId).Append(x.ResponsibleStaffId ?? 0).Where(v => v != 0).ToHashSet();
            var sy = parts.Where(p => p.AppointmentId == y.Id).Select(p => p.StaffId).Append(y.ResponsibleStaffId ?? 0).Where(v => v != 0);
            foreach (var s in sy.Where(sx.Contains).Distinct())
                if (x.WorkareaId != y.WorkareaId)
                    res.Add(new Conflict { Message = $"{DateUtil.DeShort(x.DateValue)}: {md.S(s)?.Display} gleichzeitig in {md.L(x.WorkareaId)?.Name ?? "?"} ({x.Time}) und {md.L(y.WorkareaId)?.Name ?? "?"} ({y.Time})", AppointmentId = y.Id });
        }
        foreach (var a in apps.Where(a => a.IsIntervention && !Cancelled(a) && md.L(a.StatusId)?.Has(LookupFlags.Performed) != true))
        {
            var cs = md.L(a.ConsentStatusId);
            if (cs is null || !cs.Has(LookupFlags.Done))
                res.Add(new Conflict { Severity = "info", Message = $"{DateUtil.DeShort(a.DateValue)} {a.Time} {a.PatientShort}: Aufklärung vor {a.Label} {(cs is null ? "nicht dokumentiert" : "„" + cs.Name + "“")}", AppointmentId = a.Id });
        }
        return res;
    }

    // ================================================================ Material

    public long AddMaterialFromProduct(long appointmentId, long productId, string? sizeText, long? usageStatusId)
    {
        Need(Perm.Interventions);
        return Write((c, tx) =>
        {
            var md = _ctx.GetCachedMasterData(c, LoadMasterData);
            var p = c.QueryFirstOrDefault<Product>("SELECT * FROM products WHERE id=@id", new { id = productId }, tx) ?? throw new NeosException("Produkt nicht gefunden.", "validation");
            var (dia, len) = ParseSize(sizeText);
            var sort = c.ExecuteScalar<long>("SELECT COALESCE(max(sort_order),0)+1 FROM materials WHERE appointment_id=@a", new { a = appointmentId }, tx);
            var vals = new Dictionary<string, object?>
            {
                ["appointment_id"] = appointmentId, ["product_id"] = p.Id, ["product_name"] = p.Name,
                ["manufacturer"] = md.L(p.ManufacturerId)?.Name, ["category"] = md.L(p.CategoryId)?.Name, ["model"] = p.Model,
                ["size_text"] = Text.Clean(sizeText), ["diameter"] = dia, ["length"] = len,
                ["inner_diameter"] = Text.ParseNum(p.InnerDiameter), ["outer_diameter"] = Text.ParseNum(p.OuterDiameter),
                ["quantity"] = 1L, ["ref_no"] = p.RefNo, ["coating"] = p.Coating, ["composition"] = p.Composition, ["generation"] = p.Generation,
                ["usage_status_id"] = usageStatusId ?? md.Of(Cat.UsageStatus).FirstOrDefault(l => l.Has(LookupFlags.Used) && !l.Has(LookupFlags.Implanted))?.Id,
                ["sort_order"] = sort,
            };
            var st = md.L(vals["usage_status_id"] as long?);
            vals["implanted"] = st?.Has(LookupFlags.Implanted) == true ? 1L : 0L;
            var id = InsertRaw(c, tx, "materials", vals);
            Audit(c, tx, "insert", "materials", id, info: $"{p.Name} {sizeText} → Intervention {appointmentId}");
            // produktspezifische Merkmale (Zeilen „Merkmal=Wert“) in passende Device-Merkmalsfelder übernehmen
            foreach (var line in (p.Properties ?? "").Split('\n', ';'))
            {
                var kv = line.Split('=', 2, StringSplitOptions.TrimEntries);
                if (kv.Length != 2 || kv[1].Length == 0) continue;
                var cf = md.CustomFields.FirstOrDefault(f => f.Module == "material" && f.Active && string.Equals(f.Name, kv[0], StringComparison.OrdinalIgnoreCase) && (f.ScopeId is null || f.ScopeId == p.CategoryId));
                if (cf != null) SetCustomValueRaw(c, tx, cf, id, kv[1]);
            }
            return id;
        });
    }

    /// <summary>Größenangaben wie „4x20“, „4,5 x 25 mm“, „6/40“ → Durchmesser/Länge.</summary>
    public static (double? d, double? l) ParseSize(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return (null, null);
        var m = Regex.Match(s.Replace(',', '.'), @"(\d+(?:\.\d+)?)\s*(?:x|×|\*|/)\s*(\d+(?:\.\d+)?)", RegexOptions.IgnoreCase);
        if (m.Success) return (double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture), double.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture));
        var one = Regex.Match(s.Replace(',', '.'), @"^\s*(\d+(?:\.\d+)?)\s*(mm)?\s*$");
        return one.Success ? (double.Parse(one.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture), null) : (null, null);
    }

    public int CopyMaterials(long fromAppointmentId, long toAppointmentId, bool asPlanned)
    {
        Need(Perm.Interventions);
        return Write((c, tx) =>
        {
            var md = _ctx.GetCachedMasterData(c, LoadMasterData);
            var planned = md.Of(Cat.UsageStatus).FirstOrDefault(l => l.Has(LookupFlags.Planned))?.Id;
            var list = c.Query<Material>("SELECT * FROM materials WHERE appointment_id=@a ORDER BY sort_order", new { a = fromAppointmentId }, tx).ToList();
            var sort = c.ExecuteScalar<long>("SELECT COALESCE(max(sort_order),0)+1 FROM materials WHERE appointment_id=@a", new { a = toAppointmentId }, tx);
            foreach (var m in list)
            {
                var id = InsertRaw(c, tx, "materials", new()
                {
                    ["appointment_id"] = toAppointmentId, ["product_id"] = m.ProductId, ["product_name"] = m.ProductName, ["manufacturer"] = m.Manufacturer,
                    ["category"] = m.Category, ["model"] = m.Model, ["diameter"] = m.Diameter, ["length"] = m.Length, ["inner_diameter"] = m.InnerDiameter,
                    ["outer_diameter"] = m.OuterDiameter, ["size_text"] = m.SizeText, ["quantity"] = (long)m.Quantity, ["ref_no"] = m.RefNo,
                    ["coating"] = m.Coating, ["composition"] = m.Composition, ["generation"] = m.Generation,
                    ["usage_status_id"] = asPlanned ? planned : m.UsageStatusId, ["implanted"] = asPlanned ? 0L : m.Implanted, ["sort_order"] = sort++,
                    // LOT/UDI sind patientenindividuell und werden bewusst nicht kopiert
                });
                Audit(c, tx, "insert", "materials", id, info: $"Kopie aus Intervention {fromAppointmentId}");
            }
            return list.Count;
        });
    }

    public Dictionary<long, string?> GetCustomValues(long entityId)
    {
        Need(Perm.View);
        return Read(c => c.Query<(long f, string? t, double? n)>("SELECT field_id, value_text, value_num FROM custom_values WHERE entity_id=@e", new { e = entityId })
            .ToDictionary(x => x.f, x => x.t ?? (x.n is { } d ? d.ToString(System.Globalization.CultureInfo.InvariantCulture) : null)));
    }

    public void SetCustomValue(long fieldId, long entityId, string? value)
    {
        Write((c, tx) =>
        {
            var md = _ctx.GetCachedMasterData(c, LoadMasterData);
            var f = md.CustomFields.FirstOrDefault(x => x.Id == fieldId) ?? throw new NeosException("Unbekanntes Datenfeld.", "validation");
            Need(f.Module == "patient" ? new[] { Perm.Plan } : new[] { Perm.Interventions });
            SetCustomValueRaw(c, tx, f, entityId, value);
        });
    }

    private void SetCustomValueRaw(SqliteConnection c, SqliteTransaction tx, CustomField f, long entityId, string? value)
    {
        var v = Text.Clean(value);
        string? text = null; double? num = null;
        if (v != null)
        {
            switch (f.FieldType)
            {
                case "int":
                    if (!long.TryParse(v, out var l)) throw new NeosException($"„{f.Name}“: ganze Zahl erwartet.", "validation");
                    num = l; break;
                case "decimal": case "range":
                    num = Text.ParseNum(v) ?? throw new NeosException($"„{f.Name}“: Zahl erwartet.", "validation"); break;
                case "date":
                    text = DateUtil.ParseDate(v) is { } d ? DateUtil.Iso(d) : throw new NeosException($"„{f.Name}“: Datum erwartet.", "validation"); break;
                case "time":
                    text = DateUtil.ParseTime(v)?.ToString("HH:mm") ?? throw new NeosException($"„{f.Name}“: Uhrzeit erwartet.", "validation"); break;
                case "bool":
                    text = v.ToLowerInvariant() is "1" or "ja" or "true" or "j" ? "ja" : v.ToLowerInvariant() is "0" or "nein" or "false" or "n" ? "nein" : throw new NeosException($"„{f.Name}“: ja/nein erwartet.", "validation"); break;
                case "choice":
                    text = f.OptionList.FirstOrDefault(o => string.Equals(o, v, StringComparison.OrdinalIgnoreCase)) ?? throw new NeosException($"„{f.Name}“: zulässig sind {string.Join(", ", f.OptionList)}.", "validation"); break;
                case "multichoice":
                    var sel = v.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(x => f.OptionList.FirstOrDefault(o => string.Equals(o, x, StringComparison.OrdinalIgnoreCase)) ?? throw new NeosException($"„{f.Name}“: unzulässiger Wert {x}.", "validation"));
                    text = string.Join("; ", sel); break;
                default: text = v; break;
            }
            if (num is { } nn && ((f.MinValue is { } mi && nn < mi) || (f.MaxValue is { } ma && nn > ma)))
                throw new NeosException($"„{f.Name}“: zulässiger Bereich {f.MinValue}–{f.MaxValue}.", "validation");
        }
        var old = c.QueryFirstOrDefault<(long id, string? t, double? n)>("SELECT id, value_text, value_num FROM custom_values WHERE field_id=@f AND entity_id=@e", new { f = f.Id, e = entityId }, tx);
        var oldStr = old.t ?? old.n?.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var newStr = text ?? num?.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (oldStr == newStr) return;
        if (v is null) c.Execute("DELETE FROM custom_values WHERE field_id=@f AND entity_id=@e", new { f = f.Id, e = entityId }, tx);
        else c.Execute(@"INSERT INTO custom_values(id,field_id,entity_id,value_text,value_num,created_at,created_by,modified_at,modified_by) VALUES(neos_detid('cv', @f, @e),@f,@e,@t,@n,@at,@by,@at,@by)
            ON CONFLICT(field_id,entity_id) DO UPDATE SET value_text=excluded.value_text, value_num=excluded.value_num, version=version+1, modified_at=excluded.modified_at, modified_by=excluded.modified_by",
            new { f = f.Id, e = entityId, t = text, n = num, at = DateUtil.NowIso(), by = User }, tx);
        Audit(c, tx, "update", "custom_values", entityId, f.Name, oldStr, newStr, $"field {f.Id} ({f.Module})");
    }

    // ================================================================ Patienten

    public List<Patient> SearchPatients(string? text, int max)
    {
        Need(Perm.PatientsView);
        var t = Text.Clean(text);
        return Read(c => c.Query<Patient>(@"SELECT p.*,
            (SELECT count(*) FROM appointments a WHERE a.patient_id=p.id AND a.deleted=0) AS appointment_count,
            (SELECT count(*) FROM appointments a WHERE a.patient_id=p.id AND a.deleted=0 AND a.kind='intervention') AS intervention_count,
            (SELECT max(date) FROM appointments a WHERE a.patient_id=p.id AND a.deleted=0) AS last_date
            FROM patients p WHERE p.deleted=0 AND (@t IS NULL OR neos_contains(p.last_name || ', ' || COALESCE(p.first_name,''), @t)=1 OR p.patient_no=@t
              OR EXISTS(SELECT 1 FROM cases c WHERE c.patient_id=p.id AND c.case_no=@t) OR p.birth_date=@iso)
            ORDER BY p.last_name, p.first_name LIMIT @max",
            new { t, iso = DateUtil.ParseDate(t) is { } d ? DateUtil.Iso(d) : null, max = Math.Clamp(max, 1, 5000) }).ToList());
    }

    public Patient? GetPatient(long id)
    {
        Need(Perm.PatientsView);
        return Read(c => c.QueryFirstOrDefault<Patient>("SELECT * FROM patients WHERE id=@id", new { id }));
    }

    public List<Patient> FindDuplicates(string lastName, string? firstName, string? birthDate, string? patientNo)
    {
        Need(Perm.PatientsView);
        var bd = DateUtil.ParseDate(birthDate);
        return Read(c => c.Query<Patient>(@"SELECT * FROM patients WHERE deleted=0 AND (
              (@no IS NOT NULL AND patient_no=@no)
           OR (neos_fold(last_name)=neos_fold(@last) AND (@first IS NULL OR first_name IS NULL OR neos_fold(substr(first_name,1,1))=neos_fold(substr(@first,1,1)))
               AND (@bd IS NULL OR birth_date IS NULL OR birth_date=@bd)))
            ORDER BY last_name LIMIT 20", new { last = lastName.Trim(), first = Text.Clean(firstName), bd = bd is null ? null : DateUtil.Iso(bd.Value), no = Text.Clean(patientNo) }).ToList());
    }

    public long CreatePatient(Patient p, bool ignoreDuplicates)
    {
        Need(Perm.Plan);
        if (string.IsNullOrWhiteSpace(p.LastName)) throw new NeosException("Nachname ist erforderlich.", "validation");
        if (!ignoreDuplicates)
        {
            var d = FindDuplicates(p.LastName, p.FirstName, p.BirthDate, p.PatientNo);
            if (d.Count > 0) throw new NeosException("Möglicher Doppeleintrag: " + string.Join("; ", d.Select(x => x.ToString())), "duplicate");
        }
        var bd = DateUtil.ParseDate(p.BirthDate);
        return Write((c, tx) =>
        {
            var id = InsertRaw(c, tx, "patients", new()
            {
                ["last_name"] = p.LastName.Trim(), ["first_name"] = Text.Clean(p.FirstName), ["birth_date"] = bd is null ? null : DateUtil.Iso(bd.Value),
                ["birth_year"] = (long?)(bd?.Year ?? p.BirthYear), ["sex"] = Text.Clean(p.Sex), ["patient_no"] = Text.Clean(p.PatientNo),
                ["station_id"] = p.StationId, ["diagnosis"] = Text.Clean(p.Diagnosis), ["notes"] = Text.Clean(p.Notes)
            });
            Audit(c, tx, "insert", "patients", id);
            return id;
        });
    }

    public List<Case> GetCases(long patientId) { Need(Perm.PatientsView); return Read(c => c.Query<Case>("SELECT * FROM cases WHERE patient_id=@p ORDER BY admission_date DESC, id DESC", new { p = patientId }).ToList()); }

    public List<Appointment> GetPatientAppointments(long patientId)
    {
        Need(Perm.PatientsView);
        return Read(c => c.Query<Appointment>(AppSelect + " WHERE a.deleted=0 AND a.patient_id=@p ORDER BY a.date DESC, a.time DESC", new { p = patientId }).ToList());
    }

    public List<Material> GetPatientMaterials(long patientId)
    {
        Need(Perm.PatientsView);
        return Read(c => c.Query<Material>("SELECT m.*, a.date FROM materials m JOIN appointments a ON a.id=m.appointment_id WHERE a.patient_id=@p AND a.deleted=0 ORDER BY a.date DESC, m.sort_order", new { p = patientId }).ToList());
    }

    /// <summary>Korrektur doppelt angelegter Patienten: alle Verknüpfungen werden auf den zu behaltenden Datensatz umgehängt (protokolliert).</summary>
    public void MergePatients(long keepId, long removeId, string reason)
    {
        Need(Perm.Plan);
        if (keepId == removeId) throw new NeosException("Bitte zwei unterschiedliche Patienten wählen.", "validation");
        if (string.IsNullOrWhiteSpace(reason)) throw new NeosException("Bitte eine Begründung angeben.", "validation");
        Write((c, tx) =>
        {
            foreach (var t in new[] { "appointments", "consents", "cases" })
            {
                var ids = c.Query<long>($"SELECT id FROM {t} WHERE patient_id=@r", new { r = removeId }, tx).ToList();
                c.Execute($"UPDATE {t} SET patient_id=@k WHERE patient_id=@r", new { k = keepId, r = removeId }, tx);
                foreach (var id in ids) Audit(c, tx, "reassign", t, id, "patient_id", removeId, keepId, reason);
            }
            c.Execute("UPDATE patients SET deleted=1, version=version+1, notes=COALESCE(notes||' | ','') || @n WHERE id=@r", new { r = removeId, n = $"zusammengeführt mit #{keepId}: {reason}" }, tx);
            Audit(c, tx, "merge", "patients", removeId, "merged_into", null, keepId, reason);
        });
    }

    // ================================================================ Aufklärungen

    public List<Consent> GetConsents(string from, string to, bool onlyPending)
    {
        Need(Perm.PatientsView);
        return Read(c => c.Query<Consent>(@"SELECT co.*, p.last_name, p.first_name, p.birth_date, p.birth_year, a.date AS appointment_date, a.time AS appointment_time
            FROM consents co LEFT JOIN patients p ON p.id=co.patient_id LEFT JOIN appointments a ON a.id=co.appointment_id AND a.deleted=0
            WHERE co.deleted=0 AND (" + (onlyPending ? "NOT EXISTS(SELECT 1 FROM lookups l WHERE l.id=co.status_id AND (l.flags & 128)<>0)" : "co.date BETWEEN @f AND @t") + @")
            ORDER BY co.date, co.time IS NULL, co.time, co.id", new { f = D(from), t = D(to) }).ToList());
    }

    public long CreateConsent(Consent co)
    {
        Need(Perm.Plan);
        return Write((c, tx) =>
        {
            var md = _ctx.GetCachedMasterData(c, LoadMasterData);
            var id = InsertRaw(c, tx, "consents", new()
            {
                ["date"] = D(co.Date), ["time"] = co.Time is null ? null : DateUtil.ParseTime(co.Time)?.ToString("HH:mm"),
                ["patient_id"] = co.PatientId, ["appointment_id"] = co.AppointmentId, ["station_id"] = co.StationId,
                ["planned_intervention"] = Text.Clean(co.PlannedIntervention), ["workarea_id"] = co.WorkareaId, ["staff_id"] = co.StaffId,
                ["status_id"] = co.StatusId ?? md.Of(Cat.ConsentStatus).FirstOrDefault(l => l.Has(LookupFlags.Planned))?.Id ?? md.Of(Cat.ConsentStatus).FirstOrDefault()?.Id,
                ["category_id"] = co.CategoryId, ["notes"] = Text.Clean(co.Notes)
            });
            Audit(c, tx, "insert", "consents", id);
            AfterChange(c, tx, "consents", id, Array.Empty<string>());
            return id;
        });
    }

    public long CreateConsentForAppointment(long appointmentId)
    {
        Need(Perm.Plan);
        var a = GetAppointment(appointmentId) ?? throw new NeosException("Termin nicht gefunden.", "validation");
        var existing = Read(c => c.ExecuteScalar<long?>("SELECT id FROM consents WHERE appointment_id=@a AND deleted=0", new { a = appointmentId }));
        if (existing != null) return existing.Value;
        var date = a.DateValue.AddDays(-1);
        while (DateUtil.IsWeekend(date) || DateUtil.Holiday(date)?.legal == true) date = date.AddDays(-1);
        if (date < DateUtil.Today) date = DateUtil.Today;
        return CreateConsent(new Consent
        {
            Date = DateUtil.Iso(date), PatientId = a.PatientId, AppointmentId = a.Id, StationId = a.StationId,
            PlannedIntervention = a.Label, WorkareaId = a.WorkareaId, StaffId = a.ResponsibleStaffId
        });
    }

    public void SetConsentPatientByText(long consentId, string? nameText)
    {
        Need(Perm.Plan);
        Write((c, tx) =>
        {
            if (Text.Clean(nameText) is null) { PatchRaw(c, tx, "consents", consentId, new() { ["patient_id"] = null }, null); return; }
            var (last, first, birth) = ParseName(nameText!);
            var bd = DateUtil.ParseDate(birth);
            var pid = c.ExecuteScalar<long?>(@"SELECT id FROM patients WHERE deleted=0 AND neos_fold(last_name)=neos_fold(@last) AND COALESCE(neos_fold(first_name),'')=COALESCE(neos_fold(@first),'')
                 AND (@bd IS NULL OR birth_date=@bd) ORDER BY id DESC LIMIT 1", new { last, first, bd = bd is null ? null : DateUtil.Iso(bd.Value) }, tx);
            if (pid is null)
            {
                pid = InsertRaw(c, tx, "patients", new() { ["last_name"] = last, ["first_name"] = first, ["birth_date"] = bd is null ? null : DateUtil.Iso(bd.Value), ["birth_year"] = (long?)bd?.Year });
                Audit(c, tx, "insert", "patients", pid, info: "aus Aufklärungstabelle");
            }
            PatchRaw(c, tx, "consents", consentId, new() { ["patient_id"] = pid }, null);
        });
    }
}
