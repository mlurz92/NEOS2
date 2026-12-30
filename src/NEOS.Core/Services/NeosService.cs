using System.Globalization;
using System.Text.Json;
using Dapper;
using Microsoft.Data.Sqlite;
using NEOS.Core.Data;
using NEOS.Core.Models;
using NEOS.Core.Util;

namespace NEOS.Core.Services;

/// <summary>Gemeinsamer Zustand aller Sitzungen eines Datenbestands (Einzelplatz-Prozess bzw. Server).</summary>
public sealed class ServiceContext
{
    public Db Db { get; }
    public string DataDir { get; }
    public string Mode { get; }
    public ReaderWriterLockSlim Gate { get; } = new(LockRecursionPolicy.SupportsRecursion);
    public string BackupDir => Path.Combine(DataDir, "Backups");
    public string PseudonymDbPath => Path.Combine(DataDir, "Pseudonyme", "pseudonyms.db");
    private MasterData? _md;
    private long _mdSeq = -1;
    private readonly object _mdLock = new();

    public ServiceContext(string dataDir, string mode = "local")
    {
        DataDir = Path.GetFullPath(dataDir);
        Directory.CreateDirectory(DataDir);
        Mode = mode;
        Db = new Db(Path.Combine(DataDir, "neos.db"));
    }

    /// <summary>Stammdaten-Cache, invalidiert über die Änderungssequenz der Stammdatentabellen.</summary>
    internal MasterData GetCachedMasterData(SqliteConnection c, Func<SqliteConnection, MasterData> load)
    {
        var seq = c.ExecuteScalar<long?>("SELECT max(lseq) FROM repl_log WHERE tbl IN ('lookups','staff','products','custom_fields','wp_templates','settings','wp_template_rows')") ?? 0;
        lock (_mdLock)
        {
            if (_md != null && seq == _mdSeq) return _md;
            _md = load(c);
            _mdSeq = seq;
            return _md;
        }
    }

    internal void InvalidateMasterData() { lock (_mdLock) _md = null; }
}

public sealed partial class NeosService : INeosService
{
    private readonly ServiceContext _ctx;
    private SessionInfo? _s;
    public SessionInfo? Session => _s;

    public NeosService(ServiceContext ctx) { _ctx = ctx; }

    /// <summary>Für Server: Sitzung nach erfolgter Anmeldung binden.</summary>
    internal void Bind(SessionInfo s) => _s = s;

    // ================================================================ Infrastruktur

    private string User => _s?.Username ?? "system";

    private void Need(params string[] anyOf)
    {
        if (_s is null) throw new NeosException("Nicht angemeldet.", "auth");
        if (_s.MustChangePassword && !_passwordChangeInProgress) throw new NeosException("Bitte zuerst das Passwort ändern.", "auth");
        if (_s.Can(Perm.Admin)) return;
        if (anyOf.Any(_s.Can)) return;
        var labels = anyOf.Select(p => Perm.All.FirstOrDefault(x => x.key == p).label ?? p);
        throw new NeosException("Keine Berechtigung für diese Aktion (" + string.Join(" / ", labels) + ").", "forbidden");
    }

    private T Read<T>(Func<SqliteConnection, T> f)
    {
        _ctx.Gate.EnterReadLock();
        try { using var c = _ctx.Db.Open(); return f(c); }
        finally { _ctx.Gate.ExitReadLock(); }
    }

    private T Write<T>(Func<SqliteConnection, SqliteTransaction, T> f)
    {
        _ctx.Gate.EnterReadLock();
        try
        {
            using var c = _ctx.Db.Open();
            using var tx = c.BeginTransaction(deferred: false);
            try
            {
                var r = f(c, tx);
                tx.Commit();
                NEOS.Core.Sync.PeerNode.Current?.Kick();
                return r;
            }
            catch (SqliteException ex) when (ex.SqliteErrorCode == 19)
            {
                throw new NeosException(ex.Message.Contains("FOREIGN KEY", StringComparison.OrdinalIgnoreCase)
                    ? "Der Eintrag wird noch von anderen Datensätzen verwendet und kann nicht gelöscht werden. Bitte stattdessen archivieren (inaktiv setzen)."
                    : ex.Message.Contains("UNIQUE", StringComparison.OrdinalIgnoreCase) ? "Ein gleichartiger Eintrag existiert bereits." : "Datenbank-Integritätsverletzung: " + ex.Message, "constraint");
            }
        }
        finally { _ctx.Gate.ExitReadLock(); }
    }

    private void Write(Action<SqliteConnection, SqliteTransaction> f) => Write<int>((c, t) => { f(c, t); return 0; });

    /// <summary>Protokolleintrag mit Hash-Kette (SHA-256 über Vorgänger-Hash und Inhalt).</summary>
    internal void Audit(SqliteConnection c, SqliteTransaction tx, string action, string? entity, long? id, string? field = null, object? oldV = null, object? newV = null, string? info = null)
    {
        var node = NEOS.Core.Sync.ReplState.Node;
        var prev = c.ExecuteScalar<string?>("SELECT hash FROM audit_log WHERE node=@node ORDER BY id DESC LIMIT 1", new { node }, tx) ?? "";
        var ts = DateUtil.NowIso();
        string? o = Str(oldV), n = Str(newV);
        var hash = Text.Sha256Hex(string.Join("\u001f", prev, ts, User, action, entity, id, field, o, n, info));
        c.Execute("INSERT INTO audit_log(id,node,ts,user_name,action,entity,entity_id,field,old_value,new_value,info,prev_hash,hash) VALUES(neos_newid(),@node,@ts,@u,@action,@entity,@id,@field,@o,@n,@info,@prev,@hash)",
            new { node, ts, u = User, action, entity, id, field, o, n, info, prev, hash }, tx);
    }

    private static string? Str(object? v) => v switch
    {
        null => null,
        double d => d.ToString(CultureInfo.InvariantCulture),
        bool b => b ? "1" : "0",
        _ => Convert.ToString(v, CultureInfo.InvariantCulture)
    };

    /// <summary>Normalisiert Werte aus JSON/Client in SQLite-taugliche Primitive.</summary>
    internal static object? Norm(object? v)
    {
        switch (v)
        {
            case null: return null;
            case JsonElement je:
                return je.ValueKind switch
                {
                    JsonValueKind.Null or JsonValueKind.Undefined => null,
                    JsonValueKind.String => je.GetString() is { } s && s.Length > 0 ? s : null,
                    JsonValueKind.Number => je.TryGetInt64(out var l) ? (object)l : je.GetDouble(),
                    JsonValueKind.True => 1L,
                    JsonValueKind.False => 0L,
                    _ => je.GetRawText()
                };
            case string s: return s.Length == 0 ? null : s;
            case bool b: return b ? 1L : 0L;
            case int i: return (long)i;
            case long l: return l;
            case float f: return (double)f;
            case double d: return d;
            case decimal m: return (double)m;
            default: return Convert.ToString(v, CultureInfo.InvariantCulture);
        }
    }

    private static bool SameValue(object? a, object? b)
    {
        a = Norm(a); b = Norm(b);
        if (a is null || b is null) return a is null && b is null;
        if (a is long or double && b is long or double) return Math.Abs(Convert.ToDouble(a) - Convert.ToDouble(b)) < 1e-9;
        return string.Equals(Str(a), Str(b), StringComparison.Ordinal);
    }

    // ================================================================ Tabellenkatalog (Whitelist)

    private sealed record TableDef(string[] Perms, string[] Cols, bool SoftDelete = false, bool MasterData = false);

    private static readonly string[] PlanOrInt = { Perm.Plan, Perm.Interventions };
    private static readonly Dictionary<string, TableDef> Tables = new()
    {
        ["appointments"] = new(PlanOrInt, new[] { "date","time","duration_planned","duration_actual","start_actual","end_actual","workarea_id","patient_id","case_id","kind","exam_label","station_id","status_id","itn","urgency_id","anesthesia_planned_id","anesthesia_actual_id","diagnosis","indication","consent_status_id","material_need","specifics","responsible_staff_id","staff_text","notes" }, SoftDelete: true),
        ["patients"] = new(new[] { Perm.Plan }, new[] { "last_name","first_name","birth_date","birth_year","sex","patient_no","station_id","diagnosis","notes" }, SoftDelete: true),
        ["cases"] = new(new[] { Perm.Plan }, new[] { "patient_id","case_no","admission_date","discharge_date","station_id","diagnosis","notes" }),
        ["consents"] = new(new[] { Perm.Plan }, new[] { "date","time","patient_id","appointment_id","station_id","planned_intervention","workarea_id","staff_id","status_id","category_id","notes" }, SoftDelete: true),
        ["participants"] = new(PlanOrInt, new[] { "appointment_id","staff_id","role_id","sort_order" }),
        ["materials"] = new(new[] { Perm.Interventions }, new[] { "appointment_id","product_id","product_name","manufacturer","category","model","diameter","length","inner_diameter","outer_diameter","size_text","quantity","ref_no","lot_no","udi","coating","composition","generation","usage_status_id","implanted","properties","notes","sort_order" }),
        ["lookups"] = new(new[] { Perm.MasterData }, new[] { "category","name","short_code","color","text_color","icon","sort_order","active","flags","extra" }, MasterData: true),
        ["staff"] = new(new[] { Perm.MasterData }, new[] { "name","first_name","title","short_code","function","color","sort_order","active" }, MasterData: true),
        ["products"] = new(new[] { Perm.MaterialMasterData, Perm.MasterData }, new[] { "name","manufacturer_id","category_id","model","sizes","ref_no","aliases","coating","composition","generation","inner_diameter","outer_diameter","properties","favorite","active","notes" }, MasterData: true),
        ["custom_fields"] = new(new[] { Perm.MasterData }, new[] { "module","scope_id","name","description","field_type","unit","options","min_value","max_value","required","visible","in_query","in_export","sort_order","active" }, MasterData: true),
        ["wp_templates"] = new(new[] { Perm.MasterData }, new[] { "name","is_default","notes" }, MasterData: true),
        ["wp_template_rows"] = new(new[] { Perm.MasterData }, new[] { "template_id","sort_order","group_label","label","time_text","color","icon","min_height","row_key" }, MasterData: true),
        ["wp_rows"] = new(new[] { Perm.WeekplanEdit }, new[] { "week_id","sort_order","group_label","label","time_text","color","icon","min_height","row_key" }),
        ["wp_recurring"] = new(new[] { Perm.MasterData, Perm.WeekplanEdit }, new[] { "row_key","weekday","text","interval_weeks","start_date","end_date","active" }),
        ["duties"] = new(new[] { Perm.DutyEdit }, new[] { "date","staff_id","duty_type_id","start_time","end_time","notes" }),
        ["tasks"] = new(new[] { Perm.TasksEdit }, new[] { "title","description","priority_id","created_date","due_date","status_id","followup_date","done_date","recurrence","notes","archived","series_id" }, SoftDelete: true),
        ["saved_queries"] = new(new[] { Perm.Analysis }, new[] { "name","description","shared","definition" }),
        ["reports"] = new(new[] { Perm.Analysis }, new[] { "name","query_id","config","shared" }),
        ["users"] = new(new[] { Perm.Admin }, new[] { "username","display_name","position","staff_id","role","permissions","windows_login","active","must_change_password" }),
    };

    private static TableDef Def(string table) =>
        Tables.TryGetValue(table, out var d) ? d : throw new NeosException($"Unzulässige Tabelle: {table}", "forbidden");

    private void NeedTable(string table, SqliteConnection c, SqliteTransaction? tx, long? id, Dictionary<string, object?>? values)
    {
        var d = Def(table);
        // Hersteller, Device-Kategorien und Beschichtungen sind Materialstammdaten
        if (table == "lookups")
        {
            var cat = values != null && values.TryGetValue("category", out var cv) ? Str(Norm(cv))
                : id is null ? null : c.ExecuteScalar<string?>("SELECT category FROM lookups WHERE id=@id", new { id }, tx);
            if (cat is Cat.Manufacturer or Cat.DeviceCategory or Cat.Coating or Cat.UsageStatus) { Need(Perm.MasterData, Perm.MaterialMasterData); return; }
            if (cat is Cat.DutyType) { Need(Perm.MasterData, Perm.DutyEdit); return; }
        }
        if (table is "saved_queries" or "reports" && id is not null)
        {
            Need(d.Perms);
            var owner = c.ExecuteScalar<string?>($"SELECT owner FROM {table} WHERE id=@id", new { id }, tx);
            if (owner != null && !string.Equals(owner, User, StringComparison.OrdinalIgnoreCase) && !_s!.Can(Perm.Admin))
                throw new NeosException("Nur der Eigentümer oder ein Administrator darf diese Abfrage ändern. Bitte eine Kopie anlegen.", "forbidden");
            return;
        }
        Need(d.Perms);
    }

    private static void Validate(string table, string col, object? v)
    {
        if (v is null) return;
        if (col is "date" or "birth_date" or "admission_date" or "discharge_date" or "due_date" or "created_date" or "followup_date" or "done_date" or "start_date" or "end_date")
        {
            if (v is not string s || !DateOnly.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
                throw new NeosException($"Ungültiges Datum ({col}): {v}", "validation");
        }
        if (col is "time" or "start_actual" or "end_actual" or "start_time" or "end_time")
        {
            if (v is not string s || !TimeOnly.TryParseExact(s, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
                throw new NeosException($"Ungültige Uhrzeit ({col}): {v}", "validation");
        }
        if (col is "sex" && v is string sx && sx is not ("m" or "w" or "d" or "u"))
            throw new NeosException("Geschlecht muss m, w, d oder u sein.", "validation");
        if (col is "quantity" && (v is not long q || q < 1 || q > 999))
            throw new NeosException("Anzahl muss eine ganze Zahl zwischen 1 und 999 sein.", "validation");
        if (col is "duration_planned" or "duration_actual" && (v is not long du || du < 0 || du > 1440))
            throw new NeosException("Dauer muss zwischen 0 und 1440 Minuten liegen.", "validation");
        if (col is "kind" && v is not ("exam" or "intervention")) throw new NeosException("Ungültige Terminart.", "validation");
        if (table == "users" && col == "role" && v is string r && !Perm.Roles.ContainsKey(r)) throw new NeosException("Unbekannte Rolle.", "validation");
    }

    // ================================================================ Generische Bearbeitung

    public long Insert(string table, Dictionary<string, object?> values)
    {
        var d = Def(table);
        var vals = values.ToDictionary(k => k.Key, k => Norm(k.Value));
        foreach (var k in vals.Keys) if (!d.Cols.Contains(k)) throw new NeosException($"Unzulässiges Feld {k}", "forbidden");
        foreach (var (k, v) in vals) Validate(table, k, v);
        return Write((c, tx) =>
        {
            NeedTable(table, c, tx, null, vals);
            if (table is "saved_queries" or "reports") vals["owner"] = User;
            var id = InsertRaw(c, tx, table, vals);
            Audit(c, tx, "insert", table, id, info: JsonSerializer.Serialize(vals));
            AfterChange(c, tx, table, id, vals.Keys);
            return id;
        });
    }

    internal long InsertRaw(SqliteConnection c, SqliteTransaction tx, string table, Dictionary<string, object?> vals, string? idSql = null)
    {
        var now = DateUtil.NowIso();
        var cols = vals.Keys.ToList();
        bool hasAudit = table is not ("task_assignees" or "backup_log");
        if (hasAudit) { cols.AddRange(new[] { "created_at", "created_by", "modified_at", "modified_by" }); }
        var p = new DynamicParameters();
        foreach (var (k, v) in vals) p.Add("@" + k, v);
        if (hasAudit) { p.Add("@created_at", now); p.Add("@created_by", User); p.Add("@modified_at", now); p.Add("@modified_by", User); }
        // Replikationssichere Schlüssel: knotenbezogener ID-Bereich bzw. deterministische ID für natürlich eindeutige Datensätze
        string? idExpr = table switch
        {
            "task_assignees" or "backup_log" => null,
            "wp_weeks" => "neos_detid('wpw', @iso_year, @iso_week)",
            "duties" => "neos_detid('duty', @date, @staff_id, @duty_type_id)",
            "wp_cells" => "neos_detid('wpc', @row_id, @day)",
            "custom_values" => "neos_detid('cv', @field_id, @entity_id)",
            _ => "neos_newid()",
        };
        if (idSql != null) idExpr = idSql;
        var colSql = (idExpr != null ? "id," : "") + string.Join(",", cols);
        var valSql = (idExpr != null ? idExpr + "," : "") + string.Join(",", cols.Select(x => "@" + x));
        if (idExpr == null)
            return c.ExecuteScalar<long>($"INSERT INTO {table}({colSql}) VALUES({valSql}); SELECT last_insert_rowid();", p, tx);
        return c.ExecuteScalar<long>($"INSERT INTO {table}({colSql}) VALUES({valSql}) RETURNING id;", p, tx);
    }

    public void Patch(string table, long id, Dictionary<string, object?> changes, Dictionary<string, object?>? originals)
    {
        var d = Def(table);
        var ch = changes.ToDictionary(k => k.Key, k => Norm(k.Value));
        foreach (var k in ch.Keys) if (!d.Cols.Contains(k)) throw new NeosException($"Unzulässiges Feld {k}", "forbidden");
        foreach (var (k, v) in ch) Validate(table, k, v);
        if (ch.Count == 0) return;
        Write((c, tx) =>
        {
            NeedTable(table, c, tx, id, ch);
            PatchRaw(c, tx, table, id, ch, originals);
            AfterChange(c, tx, table, id, ch.Keys);
        });
    }

    /// <summary>
    /// Feldweises Aktualisieren mit Konflikterkennung: Ein Feld darf nur geändert werden, wenn sein aktueller Datenbankwert
    /// dem vom Client zuletzt gelesenen Wert entspricht (sonst hat ein anderer Benutzer zwischenzeitlich geändert).
    /// </summary>
    internal void PatchRaw(SqliteConnection c, SqliteTransaction tx, string table, long id, Dictionary<string, object?> ch, Dictionary<string, object?>? originals)
    {
        var cur = (IDictionary<string, object?>?)c.QueryFirstOrDefault($"SELECT * FROM {table} WHERE id=@id", new { id }, tx)
                  ?? throw new NeosException("Der Datensatz existiert nicht mehr (zwischenzeitlich gelöscht).", "conflict");
        if (cur.TryGetValue("deleted", out var del) && Convert.ToInt64(del ?? 0L) == 1)
            throw new NeosException("Der Datensatz wurde zwischenzeitlich gelöscht.", "conflict");
        var real = new Dictionary<string, object?>();
        foreach (var (k, v) in ch)
        {
            var now = cur[k];
            if (originals != null && originals.TryGetValue(k, out var orig) && !SameValue(orig, now) && !SameValue(v, now))
                throw new NeosException($"Bearbeitungskonflikt: Das Feld wurde zwischenzeitlich von {cur["modified_by"]} geändert (aktueller Wert: „{Str(now) ?? "leer"}“). Die Ansicht wird aktualisiert.", "conflict");
            if (!SameValue(v, now)) real[k] = v;
        }
        if (real.Count == 0) return;
        var p = new DynamicParameters();
        foreach (var (k, v) in real) p.Add("@" + k, v);
        p.Add("@__id", id); p.Add("@__at", DateUtil.NowIso()); p.Add("@__by", User);
        var hasVersion = cur.ContainsKey("version");
        var set = string.Join(", ", real.Keys.Select(k => $"{k}=@{k}")) + (hasVersion ? ", version=version+1, modified_at=@__at, modified_by=@__by" : "");
        c.Execute($"UPDATE {table} SET {set} WHERE id=@__id", p, tx);
        foreach (var (k, v) in real) Audit(c, tx, "update", table, id, k, cur[k], v);
    }

    public void Delete(string table, long id)
    {
        var d = Def(table);
        Write((c, tx) =>
        {
            NeedTable(table, c, tx, id, null);
            if (table == "users" && id == _s!.UserId) throw new NeosException("Das eigene Benutzerkonto kann nicht gelöscht werden.", "validation");
            var row = (IDictionary<string, object?>?)c.QueryFirstOrDefault($"SELECT * FROM {table} WHERE id=@id", new { id }, tx);
            if (row is null) return;
            if (d.SoftDelete)
            {
                c.Execute($"UPDATE {table} SET deleted=1, version=version+1, modified_at=@at, modified_by=@by WHERE id=@id", new { id, at = DateUtil.NowIso(), by = User }, tx);
                if (table == "appointments") c.Execute("UPDATE consents SET appointment_id=NULL WHERE appointment_id=@id", new { id }, tx);
            }
            else
            {
                if (table == "lookups" && LookupInUse(c, tx, id)) throw new NeosException("Der Eintrag wird in vorhandenen Daten verwendet. Bitte archivieren (inaktiv setzen), damit historische Auswertungen erhalten bleiben.", "constraint");
                if (table == "staff" && c.ExecuteScalar<long>("SELECT (SELECT count(*) FROM participants WHERE staff_id=@id)+(SELECT count(*) FROM duties WHERE staff_id=@id)+(SELECT count(*) FROM appointments WHERE responsible_staff_id=@id)+(SELECT count(*) FROM consents WHERE staff_id=@id)+(SELECT count(*) FROM task_assignees WHERE staff_id=@id)", new { id }, tx) > 0)
                    throw new NeosException("Der Mitarbeiter ist in vorhandenen Daten zugeordnet. Bitte archivieren (inaktiv setzen).", "constraint");
                if (table == "products" && c.ExecuteScalar<long>("SELECT count(*) FROM materials WHERE product_id=@id", new { id }, tx) > 0)
                    throw new NeosException("Das Produkt wurde bereits dokumentiert. Bitte archivieren (inaktiv setzen).", "constraint");
                if (table == "custom_fields" && c.ExecuteScalar<long>("SELECT count(*) FROM custom_values WHERE field_id=@id", new { id }, tx) > 0)
                    throw new NeosException("Für dieses Feld existieren bereits Werte. Bitte archivieren (inaktiv setzen), damit historische Daten erhalten bleiben.", "constraint");
                if (table == "materials") c.Execute("DELETE FROM custom_values WHERE entity_id=@id AND field_id IN (SELECT id FROM custom_fields WHERE module='material')", new { id }, tx);
                c.Execute($"DELETE FROM {table} WHERE id=@id", new { id }, tx);
            }
            Audit(c, tx, "delete", table, id, info: JsonSerializer.Serialize(row));
            AfterChange(c, tx, table, id, Array.Empty<string>());
        });
    }

    private static bool LookupInUse(SqliteConnection c, SqliteTransaction tx, long id) => c.ExecuteScalar<long>(@"SELECT
        (SELECT count(*) FROM appointments WHERE @id IN (workarea_id,station_id,status_id,urgency_id,anesthesia_planned_id,anesthesia_actual_id,consent_status_id))
      + (SELECT count(*) FROM procedures WHERE type_id=@id) + (SELECT count(*) FROM participants WHERE role_id=@id)
      + (SELECT count(*) FROM materials WHERE usage_status_id=@id) + (SELECT count(*) FROM consents WHERE @id IN (station_id,workarea_id,status_id,category_id))
      + (SELECT count(*) FROM duties WHERE duty_type_id=@id) + (SELECT count(*) FROM tasks WHERE @id IN (priority_id,status_id))
      + (SELECT count(*) FROM products WHERE @id IN (manufacturer_id,category_id)) + (SELECT count(*) FROM patients WHERE station_id=@id)
      + (SELECT count(*) FROM custom_fields WHERE scope_id=@id)", new { id }, tx) > 0;

    public void Reorder(string table, List<long> ids)
    {
        if (!Def(table).Cols.Contains("sort_order")) throw new NeosException("Tabelle ist nicht sortierbar.", "validation");
        Write((c, tx) =>
        {
            foreach (var i in ids.Distinct()) NeedTable(table, c, tx, i, null);
            for (int i = 0; i < ids.Count; i++)
            {
                var old = c.ExecuteScalar<long?>($"SELECT sort_order FROM {table} WHERE id=@id", new { id = ids[i] }, tx);
                if (old != i * 10)
                {
                    c.Execute($"UPDATE {table} SET sort_order=@s, version=version+1 WHERE id=@id", new { s = i * 10, id = ids[i] }, tx);
                    Audit(c, tx, "update", table, ids[i], "sort_order", old, i * 10);
                }
            }
        });
    }

    /// <summary>Fachliche Folgeaktionen nach Änderungen (Synchronisation verknüpfter Module).</summary>
    private void AfterChange(SqliteConnection c, SqliteTransaction tx, string table, long id, IEnumerable<string> fields)
    {
        var f = fields.ToHashSet();
        if (table == "consents" && (f.Contains("status_id") || f.Contains("appointment_id") || f.Count == 0))
        {
            // Organisatorischen Aufklärungsstatus in den verknüpften Termin übernehmen
            var r = c.QueryFirstOrDefault<(long? app, long? st, long del)>("SELECT appointment_id, status_id, deleted FROM consents WHERE id=@id", new { id }, tx);
            if (r.app is { } app && r.del == 0) SyncConsentStatus(c, tx, app);
        }
        if (table == "appointments" && f.Contains("patient_id"))
        {
            var pid = c.ExecuteScalar<long?>("SELECT patient_id FROM appointments WHERE id=@id", new { id }, tx);
            c.Execute("UPDATE consents SET patient_id=@pid WHERE appointment_id=@id AND deleted=0", new { id, pid }, tx);
        }
        if (Def(table).MasterData || table == "users") _ctx.InvalidateMasterData();
    }

    private void SyncConsentStatus(SqliteConnection c, SqliteTransaction tx, long appointmentId)
    {
        // maßgeblich: "bester" Status der verknüpften Aufklärungen (erledigt vor geplant vor offen)
        var st = c.ExecuteScalar<long?>(@"SELECT co.status_id FROM consents co JOIN lookups l ON l.id=co.status_id
            WHERE co.appointment_id=@a AND co.deleted=0 ORDER BY (l.flags & 128) DESC, l.sort_order DESC LIMIT 1", new { a = appointmentId }, tx);
        if (st is null) return;
        var cur = c.ExecuteScalar<long?>("SELECT consent_status_id FROM appointments WHERE id=@a", new { a = appointmentId }, tx);
        if (cur != st)
        {
            c.Execute("UPDATE appointments SET consent_status_id=@st, version=version+1, modified_at=@at, modified_by=@by WHERE id=@a", new { st, a = appointmentId, at = DateUtil.NowIso(), by = User }, tx);
            Audit(c, tx, "update", "appointments", appointmentId, "consent_status_id", cur, st, "Synchronisation aus Aufklärung");
        }
    }

    // ================================================================ Sitzung

    /// <summary>Begrenzung von Anmeldefehlversuchen je Benutzername (lokal, nicht repliziert): 5 Fehlversuche in 15 min → 5 min Sperre.</summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, List<DateTime>> _failed = new(StringComparer.OrdinalIgnoreCase);

    private bool _passwordChangeInProgress;

    public SessionInfo Login(string username, string password)
    {
        var key = username.Trim();
        var now = DateTime.UtcNow;
        var fails = _failed.GetOrAdd(key, _ => new List<DateTime>());
        lock (fails)
        {
            fails.RemoveAll(t => now - t > TimeSpan.FromMinutes(15));
            if (fails.Count >= 5 && now - fails[^1] < TimeSpan.FromMinutes(5))
                throw new NeosException($"Zu viele Fehlversuche. Anmeldung für dieses Konto ist für {Math.Ceiling((TimeSpan.FromMinutes(5) - (now - fails[^1])).TotalMinutes)} Minute(n) gesperrt.", "auth");
        }
        var u = Read(c => c.QueryFirstOrDefault<(long id, string username, string? display, string? position, string role, string? perms, string? hash, string? salt, long? iter, long active, long must, long? staff)>(
            "SELECT id, username, display_name, position, role, permissions, password_hash, password_salt, password_iter, active, must_change_password, staff_id FROM users WHERE username=@username", new { username = username.Trim() }));
        bool ok = u.id != 0 && PasswordHasher.Verify(password, u.hash ?? "", u.salt ?? "", (int)Math.Clamp(u.iter ?? PasswordHasher.Iterations, 0, int.MaxValue));
        if (u.id == 0) PasswordHasher.Dummy(password); // gleiche Antwortzeit für unbekannte Benutzernamen
        if (!ok || u.active == 0)
        {
            _s = null;
            int count;
            lock (fails) { fails.Add(DateTime.UtcNow); count = fails.Count; }
            var shown = username.Length > 64 ? username[..64] + "…" : username;
            Write((c, tx) =>
            {
                Audit(c, tx, "login_failed", "users", u.id == 0 ? null : u.id, info: "Benutzer: " + shown);
                if (count == 5) Audit(c, tx, "login_locked", "users", u.id == 0 ? null : u.id, info: $"Benutzer: {shown} – 5 Fehlversuche in 15 min, Anmeldung an diesem Client für 5 min gesperrt");
            });
            Thread.Sleep(400); // Verlangsamung von Rateversuchen
            throw new NeosException("Benutzername oder Passwort ist falsch bzw. das Konto ist deaktiviert.", "auth");
        }
        lock (fails) fails.Clear();
        if (PasswordHasher.NeedsRehash(u.iter))
        {   // Hash mit aktueller Iterationszahl neu berechnen (Passwort ist nur in diesem Moment im Klartext bekannt)
            var (h, s2, it) = PasswordHasher.Hash(password);
            Write((c, tx) => c.Execute("UPDATE users SET password_hash=@h, password_salt=@s2, password_iter=@it, version=version+1 WHERE id=@id", new { h, s2, it, id = u.id }, tx));
        }
        return StartSession(u.id, u.username, u.display, u.position, u.role, u.perms, u.must == 1, u.staff);
    }

    public SessionInfo? LoginWindows(string windowsUser)
    {
        if (_ctx.Mode == "local" && Read(c => c.ExecuteScalar<string?>("SELECT value FROM settings WHERE key='windows_login'")) == "0") return null;
        var u = Read(c => c.QueryFirstOrDefault<(long id, string username, string? display, string? position, string role, string? perms, long staff)>(
            "SELECT id, username, display_name, position, role, permissions, COALESCE(staff_id,0) FROM users WHERE username=@w AND windows_login=1 AND active=1", new { w = windowsUser }));
        if (u.id == 0) return null;
        return StartSession(u.id, u.username, u.display, u.position, u.role, u.perms, false, u.staff == 0 ? null : u.staff);
    }

    private SessionInfo StartSession(long id, string username, string? display, string? position, string role, string? perms, bool must, long? staff)
    {
        _s = new SessionInfo
        {
            Token = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)),
            UserId = id, Username = username, DisplayName = display ?? username, Position = position, Role = role,
            Permissions = Perm.Resolve(role, perms), MustChangePassword = must, StaffId = staff
        };
        Write((c, tx) =>
        {
            c.Execute("UPDATE users SET last_login=@t WHERE id=@id", new { t = DateUtil.NowIso(), id }, tx);
            Audit(c, tx, "login", "users", id, info: _ctx.Mode);
        });
        return _s;
    }

    public void Logout()
    {
        if (_s is null) return;
        Write((c, tx) => Audit(c, tx, "logout", "users", _s.UserId));
        _s = null;
    }

    public void ChangePassword(string oldPassword, string newPassword)
    {
        _passwordChangeInProgress = true;
        try { Need(Perm.View, Perm.Analysis); } finally { _passwordChangeInProgress = false; }
        ValidatePassword(newPassword);
        if (newPassword == oldPassword) throw new NeosException("Das neue Passwort muss sich vom bisherigen unterscheiden.", "validation");
        var u = Read(c => c.QueryFirst<(string? hash, string? salt, long? iter)>("SELECT password_hash, password_salt, password_iter FROM users WHERE id=@id", new { id = _s!.UserId }));
        if (!PasswordHasher.Verify(oldPassword, u.hash ?? "", u.salt ?? "", (int)(u.iter ?? PasswordHasher.Iterations)))
            throw new NeosException("Das bisherige Passwort ist falsch.", "auth");
        var (h, s, it) = PasswordHasher.Hash(newPassword);
        Write((c, tx) =>
        {
            c.Execute("UPDATE users SET password_hash=@h, password_salt=@s, password_iter=@it, must_change_password=0, version=version+1 WHERE id=@id", new { h, s, it, id = _s!.UserId }, tx);
            Audit(c, tx, "password_change", "users", _s.UserId);
        });
        _s!.MustChangePassword = false;
    }

    internal static void ValidatePassword(string pw)
    {
        if (pw.Length < 10 || !pw.Any(char.IsLetter) || !pw.Any(ch => !char.IsLetter(ch)))
            throw new NeosException("Das Passwort muss mindestens 10 Zeichen lang sein und Buchstaben sowie mindestens eine Ziffer oder ein Sonderzeichen enthalten.", "validation");
    }

    public long GetChangeSeq() => Read(c => c.ExecuteScalar<long?>("SELECT max(lseq) FROM repl_log") ?? 0);

    public List<ChangeInfo> GetChangesSince(long seq, int max)
    {
        if (_s is null) throw new NeosException("Nicht angemeldet.", "auth");
        return Read(c => c.Query<ChangeInfo>(@"SELECT lseq AS seq, tbl AS entity, json_extract(data,'$.modified_by') AS user_name, CASE op WHEN 'd' THEN 'delete' ELSE 'update' END AS action
              FROM repl_log WHERE lseq>@seq AND tbl NOT IN ('audit_log') ORDER BY lseq LIMIT @max",
            new { seq, max = Math.Clamp(max, 1, 5000) }).ToList());
    }

    public SystemStatus GetSystemStatus()
    {
        if (_s is null) throw new NeosException("Nicht angemeldet.", "auth");
        return Read(c =>
        {
            var st = new SystemStatus
            {
                Mode = _ctx.Mode,
                DatabasePath = _s.Can(Perm.Admin) ? _ctx.Db.Path : Path.GetFileName(_ctx.Db.Path),
                SchemaVersion = int.Parse(c.ExecuteScalar<string?>("SELECT value FROM meta WHERE key='schema_version'") ?? "0"),
                DatabaseSize = new FileInfo(_ctx.Db.Path).Length,
                ServerVersion = typeof(NeosService).Assembly.GetName().Version?.ToString() ?? "",
                LastBackup = c.ExecuteScalar<string?>("SELECT ts || ' – ' || CASE ok WHEN 1 THEN 'erfolgreich' ELSE 'FEHLGESCHLAGEN' END FROM backup_log ORDER BY id DESC LIMIT 1"),
            };
            foreach (var t in new[] { "patients", "cases", "appointments", "materials", "consents", "wp_weeks", "duties", "tasks", "products", "audit_log" })
                st.Counts[t] = c.ExecuteScalar<long>($"SELECT count(*) FROM {t}");
            return st;
        });
    }

    // ================================================================ Stammdaten

    public MasterData GetMasterData()
    {
        if (_s is null) throw new NeosException("Nicht angemeldet.", "auth");
        return Read(c => _ctx.GetCachedMasterData(c, LoadMasterData));
    }

    internal static MasterData LoadMasterData(SqliteConnection c) => LoadMasterDataForSeed(c, null);

    public static MasterData LoadMasterDataForSeed(SqliteConnection c, SqliteTransaction? tx)
    {
        var md = new MasterData
        {
            Lookups = c.Query<Lookup>("SELECT * FROM lookups ORDER BY category, sort_order, name", transaction: tx).ToList(),
            Staff = c.Query<Staff>("SELECT * FROM staff ORDER BY sort_order, name", transaction: tx).ToList(),
            Products = c.Query<Product>("SELECT * FROM products ORDER BY name", transaction: tx).ToList(),
            CustomFields = c.Query<CustomField>("SELECT * FROM custom_fields ORDER BY module, sort_order, name", transaction: tx).ToList(),
            Templates = c.Query<WpTemplate>("SELECT * FROM wp_templates ORDER BY is_default DESC, name", transaction: tx).ToList(),
            Settings = c.Query<(string key, string? value)>("SELECT key, value FROM settings", transaction: tx).ToDictionary(x => x.key, x => x.value ?? ""),
        };
        md.ExamSuggestions = c.Query<string>("SELECT exam_label FROM appointments WHERE exam_label IS NOT NULL AND deleted=0 GROUP BY exam_label ORDER BY count(*) DESC LIMIT 300", transaction: tx).ToList();
        foreach (var e in md.Of(Cat.Exam)) if (!md.ExamSuggestions.Contains(e.Name)) md.ExamSuggestions.Add(e.Name);
        return md;
    }

    public void SetSetting(string key, string? value)
    {
        if (string.IsNullOrWhiteSpace(key) || key.Length > 100) throw new NeosException("Ungültiger Schlüssel.", "validation");
        if (key.StartsWith("ui.", StringComparison.Ordinal) || key.StartsWith("user." + User + ".", StringComparison.Ordinal)) Need(Perm.View, Perm.Analysis);
        else Need(Perm.Admin);
        Write((c, tx) =>
        {
            var old = c.ExecuteScalar<string?>("SELECT value FROM settings WHERE key=@key", new { key }, tx);
            if (old == value) return;
            c.Execute("INSERT INTO settings(key,value,modified_by,modified_at) VALUES(@key,@value,@u,@t) ON CONFLICT(key) DO UPDATE SET value=excluded.value, modified_by=excluded.modified_by, modified_at=excluded.modified_at",
                new { key, value, u = User, t = DateUtil.NowIso() }, tx);
            Audit(c, tx, "update", "settings", null, key, old, value);
        });
        _ctx.InvalidateMasterData();
    }

    public List<AuditEntry> GetHistory(string entity, long id)
    {
        Need(Perm.View);
        if (!Tables.ContainsKey(entity)) throw new NeosException("Unzulässige Tabelle.", "forbidden");
        // Der Verlauf enthält alte/neue Feldwerte: patientenbezogene Bereiche nur mit Recht „Patientenbezogene Planungsdaten einsehen“
        if (entity is "appointments" or "patients" or "cases" or "consents" or "participants" or "materials") Need(Perm.PatientsView);
        if (entity == "users") Need(Perm.Admin);
        return Read(c => c.Query<AuditEntry>("SELECT * FROM audit_log WHERE entity=@entity AND entity_id=@id ORDER BY id DESC LIMIT 500", new { entity, id }).ToList());
    }
}
