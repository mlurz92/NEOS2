using System.Diagnostics;
using System.Globalization;
using System.Text;
using Dapper;
using Microsoft.Data.Sqlite;
using NEOS.Core.Models;
using NEOS.Core.Util;

namespace NEOS.Core.Query;

/// <summary>
/// Übersetzt eine <see cref="QueryDefinition"/> in parametrisiertes SQL. Feldausdrücke stammen ausschließlich aus dem
/// Katalog (<see cref="QueryCatalog"/>); Benutzerwerte werden nur als Parameter übergeben (Schutz vor SQL-Injection).
/// Ablauf: (1) Menge der passenden Interventionen (Interventionsebene) ermitteln → temporäre Tabelle _ids,
/// (2) Ergebniszeilen der gewählten Ebene, (3) Fakten für Kennzahlen/Diagramme. Verknüpfte Materialdatensätze werden
/// ausschließlich über EXISTS-Unterabfragen geprüft, wodurch Interventionen nie mehrfach gezählt werden.
/// </summary>
public sealed class QueryEngine
{
    private readonly MasterData _md;
    private readonly Dictionary<string, QueryField> _fields;
    private readonly DynamicParameters _p = new();
    private int _pi;

    public QueryEngine(MasterData md)
    {
        _md = md;
        _fields = QueryCatalog.Fields(md).ToDictionary(f => f.Key);
    }

    private string P(object? value)
    {
        var name = "@q" + (_pi++);
        _p.Add(name, value);
        return name;
    }

    // ------------------------------------------------------------------ WHERE

    public string BuildWhere(QueryDefinition q)
    {
        var w = new List<string> { "a.deleted = 0" };
        w.Add(q.IncludeExams ? "a.kind IN ('intervention','exam')" : "a.kind = 'intervention'");

        switch (q.PerformedFilter)
        {
            case "performed": w.Add("EXISTS(SELECT 1 FROM lookups s0 WHERE s0.id=a.status_id AND (s0.flags & 1)<>0)"); break;
            case "cancelled": w.Add("EXISTS(SELECT 1 FROM lookups s0 WHERE s0.id=a.status_id AND (s0.flags & 2)<>0)"); break;
            case "planned": w.Add("NOT EXISTS(SELECT 1 FROM lookups s0 WHERE s0.id=a.status_id AND (s0.flags & 3)<>0)"); break;
        }

        if (DateUtil.ParseDate(q.DateFrom) is { } df) w.Add($"a.date >= {P(DateUtil.Iso(df))}");
        if (DateUtil.ParseDate(q.DateTo) is { } dt) w.Add($"a.date <= {P(DateUtil.Iso(dt))}");
        if (q.Year is { } y) w.Add($"substr(a.date,1,4) = {P(y.ToString("0000"))}");
        if (q.Month is { } mo) w.Add($"substr(a.date,6,2) = {P(mo.ToString("00"))}");

        if (q.TypeIds.Count > 0)
        {
            if (q.TypesAll)
                foreach (var t in q.TypeIds) w.Add($"EXISTS(SELECT 1 FROM procedures pr WHERE pr.appointment_id=a.id AND pr.type_id={P(t)})");
            else w.Add($"EXISTS(SELECT 1 FROM procedures pr WHERE pr.appointment_id=a.id AND pr.type_id IN ({In(q.TypeIds)}))");
        }
        if (Text.Clean(q.ExamText) is { } ex) w.Add($"neos_contains(a.exam_label, {P(ex)})=1");
        if (q.StatusIds.Count > 0) w.Add($"a.status_id IN ({In(q.StatusIds)})");
        if (q.AgeMin is { } amin) w.Add($"neos_age(p.birth_date,p.birth_year,a.date) >= {P(amin)}");
        if (q.AgeMax is { } amax) w.Add($"neos_age(p.birth_date,p.birth_year,a.date) <= {P(amax)}");
        if (q.Sex.Count > 0) w.Add($"p.sex IN ({string.Join(",", q.Sex.Select(s => P(s)))})");
        if (q.StationIds.Count > 0) w.Add($"a.station_id IN ({In(q.StationIds)})");
        if (q.WorkareaIds.Count > 0) w.Add($"a.workarea_id IN ({In(q.WorkareaIds)})");
        if (q.AnesthesiaIds.Count > 0) w.Add($"COALESCE(a.anesthesia_actual_id, a.anesthesia_planned_id) IN ({In(q.AnesthesiaIds)})");
        if (q.UrgencyIds.Count > 0) w.Add($"a.urgency_id IN ({In(q.UrgencyIds)})");
        if (q.ConsentStatusIds.Count > 0) w.Add($"a.consent_status_id IN ({In(q.ConsentStatusIds)})");
        if (q.Itn is { } itn) w.Add($"a.itn = {P(itn)}");
        if (q.Emergency == "emergency") w.Add("EXISTS(SELECT 1 FROM lookups u WHERE u.id=a.urgency_id AND (u.flags & 4)<>0)");
        if (q.Emergency == "elective") w.Add("EXISTS(SELECT 1 FROM lookups u WHERE u.id=a.urgency_id AND (u.flags & 4)=0)");
        if (q.StaffIds.Count > 0 || q.RoleIds.Count > 0)
        {
            // Mitarbeiter UND Rolle müssen in derselben Beteiligung zutreffen
            var c = new List<string> { "pa.appointment_id=a.id" };
            if (q.StaffIds.Count > 0) c.Add($"pa.staff_id IN ({In(q.StaffIds)})");
            if (q.RoleIds.Count > 0) c.Add($"pa.role_id IN ({In(q.RoleIds)})");
            w.Add($"EXISTS(SELECT 1 FROM participants pa WHERE {string.Join(" AND ", c)})");
        }
        if (q.ResponsibleStaffId is { } rs) w.Add($"a.responsible_staff_id = {P(rs)}");
        if (Text.Clean(q.Diagnosis) is { } dg) w.Add($"(neos_contains(a.diagnosis,{P(dg)})=1)");
        if (Text.Clean(q.Indication) is { } ind) w.Add($"neos_contains(a.indication,{P(ind)})=1");
        if (Text.Clean(q.PatientNo) is { } pn) w.Add($"p.patient_no = {P(pn)}");
        if (Text.Clean(q.CaseNo) is { } cn) w.Add($"c.case_no = {P(cn)}");
        if (Text.Clean(q.Notes) is { } nt) w.Add($"(neos_contains(a.notes,{P(nt)})=1 OR neos_contains(a.specifics,{P(nt)})=1)");
        if (q.DurationMin is { } dmin) w.Add($"a.duration_actual >= {P(dmin)}");
        if (q.DurationMax is { } dmax) w.Add($"a.duration_actual <= {P(dmax)}");

        var kw = KeywordParser.Parse(q.Keyword);
        if (kw != null) w.Add(KeywordSql(kw, q));

        w.AddRange(DeviceSql(q));

        if (q.Advanced is { IsEmpty: false } g) w.Add(GroupSql(g));
        return string.Join("\n AND ", w);
    }

    private string In(IEnumerable<long> ids) => string.Join(",", ids.Select(i => P(i)));

    // ------------------------------------------------------------------ Stichwortsuche

    private string KeywordSql(KeywordParser.Node n, QueryDefinition q) => n switch
    {
        KeywordParser.Term t => TermSql(t.Text, q),
        KeywordParser.And x => $"({KeywordSql(x.Left, q)} AND {KeywordSql(x.Right, q)})",
        KeywordParser.Or x => $"({KeywordSql(x.Left, q)} OR {KeywordSql(x.Right, q)})",
        KeywordParser.Not x => $"(NOT {KeywordSql(x.Inner, q)})",
        _ => "1=1"
    };

    private string TermSql(string term, QueryDefinition q)
    {
        var fn = q.KeywordWholeWords ? "neos_word" : "neos_contains";
        var p = P(term);
        bool F(string k) => q.KeywordFields.Count == 0 || q.KeywordFields.Contains(k);
        string M(string expr) => $"{fn}({expr},{p})=1";
        var or = new List<string>();
        if (F("diagnosis")) { or.Add(M("a.diagnosis")); or.Add(M("p.diagnosis")); or.Add(M("c.diagnosis")); }
        if (F("indication")) or.Add(M("a.indication"));
        if (F("notes")) { or.Add(M("a.notes")); or.Add(M("a.specifics")); or.Add(M("a.material_need")); }
        if (F("intervention"))
        {
            or.Add(M("a.exam_label"));
            or.Add($"EXISTS(SELECT 1 FROM procedures pr LEFT JOIN lookups l ON l.id=pr.type_id WHERE pr.appointment_id=a.id AND ({M("l.name")} OR {M("pr.type_name")}))");
        }
        var mat = new List<string>();
        if (F("product")) { mat.Add(M("m.product_name")); mat.Add(M("m.model")); mat.Add($"EXISTS(SELECT 1 FROM products pd WHERE pd.id=m.product_id AND ({M("pd.aliases")} OR {M("pd.name")}))"); }
        if (F("manufacturer")) mat.Add(M("m.manufacturer"));
        if (F("category")) mat.Add(M("m.category"));
        if (F("material_notes")) { mat.Add(M("m.notes")); mat.Add(M("m.coating")); mat.Add(M("m.composition")); mat.Add(M("m.generation")); }
        if (mat.Count > 0) or.Add($"EXISTS(SELECT 1 FROM materials m WHERE m.appointment_id=a.id AND ({string.Join(" OR ", mat)}))");
        if (F("custom"))
        {
            or.Add($"EXISTS(SELECT 1 FROM custom_values cv JOIN custom_fields cf ON cf.id=cv.field_id WHERE cf.module='intervention' AND cv.entity_id=a.id AND {M("cv.value_text")})");
            or.Add($"EXISTS(SELECT 1 FROM custom_values cv JOIN custom_fields cf ON cf.id=cv.field_id JOIN materials m ON m.id=cv.entity_id WHERE cf.module='material' AND m.appointment_id=a.id AND {M("cv.value_text")})");
        }
        return or.Count == 0 ? "0=1" : "(" + string.Join(" OR ", or) + ")";
    }

    // ------------------------------------------------------------------ Device-Filter

    public string DeviceCriterionSql(DeviceCriterion d, string m)
    {
        var c = new List<string>();
        void Txt(string? v, string col) { if (Text.Clean(v) is { } s) c.Add($"neos_contains({m}.{col},{P(s)})=1"); }
        if (Text.Clean(d.ProductName) is { } pn)
        {
            var p = P(pn);
            c.Add($"(neos_contains({m}.product_name,{p})=1 OR neos_contains({m}.model,{p})=1 OR EXISTS(SELECT 1 FROM products pd WHERE pd.id={m}.product_id AND (neos_contains(pd.aliases,{p})=1 OR neos_contains(pd.name,{p})=1)))");
        }
        Txt(d.Manufacturer, "manufacturer"); Txt(d.Category, "category"); Txt(d.Model, "model"); Txt(d.SizeText, "size_text");
        Txt(d.Coating, "coating"); Txt(d.Composition, "composition"); Txt(d.Generation, "generation");
        if (Text.Clean(d.RefNo) is { } r) c.Add($"{m}.ref_no = {P(r)}");
        if (Text.Clean(d.LotNo) is { } l) c.Add($"{m}.lot_no = {P(l)}");
        if (Text.Clean(d.Udi) is { } u) c.Add($"neos_contains({m}.udi,{P(u)})=1");
        void Rng(double? lo, double? hi, string col)
        {
            if (lo is { } a) c.Add($"{m}.{col} >= {P(a)}");
            if (hi is { } b) c.Add($"{m}.{col} <= {P(b)}");
        }
        Rng(d.DiameterMin, d.DiameterMax, "diameter"); Rng(d.LengthMin, d.LengthMax, "length");
        Rng(d.InnerMin, d.InnerMax, "inner_diameter"); Rng(d.OuterMin, d.OuterMax, "outer_diameter");
        if (d.UsageStatusIds.Count > 0) c.Add($"{m}.usage_status_id IN ({In(d.UsageStatusIds)})");
        if (d.Implanted is { } im) c.Add(im == 1 ? $"{m}.implanted = 1" : $"COALESCE({m}.implanted,0) = 0");
        if (d.PropertyFieldId is { } pf && Text.Clean(d.PropertyValue) is { } pv)
        {
            var num = Text.ParseNum(pv);
            c.Add(num is null
                ? $"EXISTS(SELECT 1 FROM custom_values cv WHERE cv.field_id={P(pf)} AND cv.entity_id={m}.id AND neos_contains(cv.value_text,{P(pv)})=1)"
                : $"EXISTS(SELECT 1 FROM custom_values cv WHERE cv.field_id={P(pf)} AND cv.entity_id={m}.id AND (cv.value_num={P(num)} OR cv.value_text={P(pv)}))");
        }
        return c.Count == 0 ? "1=1" : string.Join(" AND ", c);
    }

    private IEnumerable<string> DeviceSql(QueryDefinition q)
    {
        var crit = q.Devices.Where(d => !d.IsEmpty).ToList();
        var include = crit.Where(d => !d.Exclude && d.MinCount is null).ToList();
        foreach (var d in crit.Where(d => d.Exclude))
            yield return $"NOT EXISTS(SELECT 1 FROM materials m WHERE m.appointment_id=a.id AND {DeviceCriterionSql(d, "m")})";
        foreach (var d in crit.Where(d => !d.Exclude && d.MinCount is not null))
            yield return $"(SELECT COALESCE(SUM(m.quantity),0) FROM materials m WHERE m.appointment_id=a.id AND {DeviceCriterionSql(d, "m")}) >= {P(d.MinCount)}";
        if (include.Count == 1 || (include.Count > 1 && !q.DistinctDevices))
        {
            foreach (var d in include)
                yield return $"EXISTS(SELECT 1 FROM materials m WHERE m.appointment_id=a.id AND {DeviceCriterionSql(d, "m")})";
        }
        else if (include.Count > 1)
        {
            // Unterschiedliche Materialpositionen: Selbstverknüpfung mit paarweise verschiedenen IDs
            var from = string.Join(", ", include.Select((_, i) => $"materials m{i}"));
            var conds = new List<string>();
            for (int i = 0; i < include.Count; i++)
            {
                conds.Add($"m{i}.appointment_id=a.id");
                conds.Add(DeviceCriterionSql(include[i], $"m{i}"));
                for (int j = 0; j < i; j++) conds.Add($"m{i}.id <> m{j}.id");
            }
            yield return $"EXISTS(SELECT 1 FROM {from} WHERE {string.Join(" AND ", conds)})";
        }
    }

    // ------------------------------------------------------------------ Erweiterter Abfragegenerator

    public string GroupSql(ConditionGroup g)
    {
        var logic = g.Logic.Equals("OR", StringComparison.OrdinalIgnoreCase) ? " OR " : " AND ";
        var parts = new List<string>();
        var scoped = new Dictionary<string, List<string>>();
        foreach (var c in g.Conditions)
        {
            if (!_fields.TryGetValue(c.Field, out var f)) throw new NeosException($"Unbekanntes Abfragefeld: {c.Field}");
            var expr = CondSql(f, c);
            if (f.Scope == "i") { parts.Add(expr); continue; }
            if (g.SameDevice)
            {
                if (!scoped.TryGetValue(f.Scope, out var l)) scoped[f.Scope] = l = new List<string>();
                l.Add(expr);
            }
            else parts.Add(Exists(f.Scope, expr, c.Op is "empty"));
        }
        foreach (var (scope, list) in scoped)
            parts.Add(Exists(scope, "(" + string.Join(logic, list) + ")", false));
        foreach (var sub in g.Groups.Where(x => !x.IsEmpty)) parts.Add(GroupSql(sub));
        if (parts.Count == 0) return "1=1";
        var s = "(" + string.Join(logic, parts) + ")";
        return g.Negate ? $"(NOT {s})" : s;
    }

    /// <summary>Verknüpfte Datensätze: "ist leer" bedeutet, dass KEIN verknüpfter Datensatz einen Wert besitzt.</summary>
    private static string Exists(string scope, string cond, bool emptyOp)
    {
        var (table, alias) = scope switch { "m" => ("materials", "m"), "pa" => ("participants", "pa"), "pr" => ("procedures", "pr"), _ => throw new InvalidOperationException() };
        if (emptyOp)
            return $"NOT EXISTS(SELECT 1 FROM {table} {alias} WHERE {alias}.appointment_id=a.id AND NOT ({cond}))";
        return $"EXISTS(SELECT 1 FROM {table} {alias} WHERE {alias}.appointment_id=a.id AND {cond})";
    }

    private string CondSql(QueryField f, Condition c)
    {
        var x = f.Sql;
        string Empty() => f.Type is "text" or "sex" or "date" ? $"({x} IS NULL OR trim({x})='')" : $"({x} IS NULL)";
        string NotEmpty() => f.Type is "text" or "sex" or "date" ? $"({x} IS NOT NULL AND trim({x})<>'')" : $"({x} IS NOT NULL)";
        switch (c.Op)
        {
            case "empty": return Empty();
            case "notempty": return NotEmpty();
        }
        switch (f.Type)
        {
            case "num":
            {
                double V(string? s) => Text.ParseNum(s) ?? throw new NeosException($"Ungültiger Zahlenwert für „{f.Label}“: {s}");
                return c.Op switch
                {
                    "eq" => $"{x} = {P(V(c.Value))}",
                    "ne" => $"({x} IS NOT NULL AND {x} <> {P(V(c.Value))})",
                    "gt" => $"{x} > {P(V(c.Value))}",
                    "lt" => $"{x} < {P(V(c.Value))}",
                    "ge" => $"{x} >= {P(V(c.Value))}",
                    "le" => $"{x} <= {P(V(c.Value))}",
                    "between" => $"{x} BETWEEN {P(V(c.Value))} AND {P(V(c.Value2))}",
                    "in" => $"{x} IN ({string.Join(",", c.Values.Select(v => P(V(v))))})",
                    _ => throw new NeosException($"Operator {c.Op} ist für Zahlen nicht zulässig")
                };
            }
            case "date":
            {
                string V(string? s) => DateUtil.ParseDate(s) is { } d ? DateUtil.Iso(d) : throw new NeosException($"Ungültiges Datum für „{f.Label}“: {s}");
                return c.Op switch
                {
                    "eq" => $"{x} = {P(V(c.Value))}",
                    "ne" => $"({x} IS NOT NULL AND {x} <> {P(V(c.Value))})",
                    "gt" => $"{x} > {P(V(c.Value))}",
                    "lt" => $"{x} < {P(V(c.Value))}",
                    "ge" => $"{x} >= {P(V(c.Value))}",
                    "le" => $"{x} <= {P(V(c.Value))}",
                    "between" => $"{x} BETWEEN {P(V(c.Value))} AND {P(V(c.Value2))}",
                    _ => throw new NeosException($"Operator {c.Op} ist für Datumswerte nicht zulässig")
                };
            }
            case "lookup":
            case "staff":
            {
                var ids = (c.Values.Count > 0 ? c.Values : new List<string> { c.Value ?? "" })
                    .Select(v => long.TryParse(v, out var id) ? id : ResolveName(f, v)).ToList();
                return c.Op switch
                {
                    "eq" or "in" => $"{x} IN ({In(ids)})",
                    "ne" => $"({x} IS NOT NULL AND {x} NOT IN ({In(ids)}))",
                    _ => throw new NeosException($"Operator {c.Op} ist für Auswahlfelder nicht zulässig")
                };
            }
            case "bool":
            {
                var v = (c.Value ?? "").Trim().ToLowerInvariant() is "1" or "ja" or "true" or "yes" ? 1 : 0;
                return c.Op switch
                {
                    "eq" => $"{x} = {v}",
                    "ne" => $"({x} IS NOT NULL AND {x} <> {v})",
                    _ => throw new NeosException($"Operator {c.Op} ist für Ja/Nein-Felder nicht zulässig")
                };
            }
            default: // text, sex
            {
                return c.Op switch
                {
                    "eq" => $"neos_fold({x}) = neos_fold({P(c.Value)})",
                    "ne" => $"({x} IS NOT NULL AND trim({x})<>'' AND neos_fold({x}) <> neos_fold({P(c.Value)}))",
                    "contains" => $"neos_contains({x},{P(c.Value)})=1",
                    "notcontains" => $"({x} IS NOT NULL AND trim({x})<>'' AND neos_contains({x},{P(c.Value)})=0)",
                    "in" => $"neos_fold({x}) IN ({string.Join(",", c.Values.Select(v => $"neos_fold({P(v)})"))})",
                    "gt" => $"{x} > {P(c.Value)}",
                    "lt" => $"{x} < {P(c.Value)}",
                    _ => throw new NeosException($"Operator {c.Op} ist für Textfelder nicht zulässig")
                };
            }
        }
    }

    private long ResolveName(QueryField f, string name)
    {
        if (f.Type == "staff") return _md.FindStaff(name)?.Id ?? throw new NeosException($"Mitarbeiter „{name}“ nicht gefunden");
        return _md.FindByName(f.LookupCategory!, name)?.Id ?? throw new NeosException($"Wert „{name}“ in {f.Label} nicht gefunden");
    }

    // ------------------------------------------------------------------ Ausführung

    public const string BaseFrom = "FROM appointments a LEFT JOIN patients p ON p.id=a.patient_id LEFT JOIN cases c ON c.id=a.case_id";

    /// <summary>Filter, die eine Einzelperson direkt bestimmen (Patienten-ID, Fallnummer) – auch im erweiterten Abfragegenerator.</summary>
    public static bool UsesIdentifyingFilter(QueryDefinition q)
    {
        static bool G(ConditionGroup? g) => g != null && (g.Conditions.Any(c => c.Field is "patient_no" or "case_no") || g.Groups.Any(G));
        return !string.IsNullOrWhiteSpace(q.PatientNo) || !string.IsNullOrWhiteSpace(q.CaseNo) || G(q.Advanced);
    }

    public QueryResult Execute(SqliteConnection con, QueryDefinition q, bool allowIdentifying, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        if (!allowIdentifying && UsesIdentifyingFilter(q))
            throw new NeosException("Filter nach Patienten-ID bzw. Fallnummer erfordert die Berechtigung „Identifizierende Daten in Auswertungen“ bzw. einen personenbezogenen Export (sonst wären Einzelpersonen über den Filter re-identifizierbar).", "forbidden");
        var where = BuildWhere(q);
        con.Execute("DROP TABLE IF EXISTS temp._ids; CREATE TEMP TABLE _ids(id INTEGER PRIMARY KEY);");
        con.Execute($"INSERT INTO temp._ids(id) SELECT a.id {BaseFrom} WHERE {where}", _p);
        ct.ThrowIfCancellationRequested();

        var res = new QueryResult { Level = q.Level };
        var defs = QueryCatalog.Columns(q.Level, _md);
        var chosen = q.Columns.Count > 0 ? q.Columns.Select(k => defs.FirstOrDefault(d => d.Key == k)).Where(d => d != null).Cast<ColumnDef>().ToList()
                                         : defs.Where(d => d.Default).ToList();
        if (chosen.Count == 0) chosen = defs.Where(d => d.Default).ToList();
        if (!allowIdentifying)
        {
            if (chosen.Any(c => c.Identifying)) res.IdentifyingRemoved = true;
            chosen = chosen.Where(c => !c.Identifying).ToList();
        }
        res.Columns = chosen.Select(c => new ResultColumn { Key = c.Key, Label = c.Label, Type = c.Type, Description = c.Description }).ToList();
        var select = string.Join(", ", chosen.Select((c, i) => $"{c.Sql} AS c{i}"));
        if (select.Length == 0) select = "NULL AS c0";

        string sql = q.Level switch
        {
            Levels.Patient => $"SELECT p.id AS k, min(a.id) AS iid, {select} FROM temp._ids i JOIN appointments a ON a.id=i.id JOIN patients p ON p.id=a.patient_id LEFT JOIN cases c ON c.id=a.case_id GROUP BY p.id",
            Levels.Case => $"SELECT COALESCE(a.case_id, -a.patient_id) AS k, min(a.id) AS iid, {select} FROM temp._ids i JOIN appointments a ON a.id=i.id LEFT JOIN patients p ON p.id=a.patient_id LEFT JOIN cases c ON c.id=a.case_id GROUP BY COALESCE(a.case_id, -a.patient_id)",
            Levels.Material => $"SELECT m.id AS k, a.id AS iid, {select} FROM temp._ids i JOIN appointments a ON a.id=i.id JOIN materials m ON m.appointment_id=a.id LEFT JOIN patients p ON p.id=a.patient_id LEFT JOIN cases c ON c.id=a.case_id"
                + MaterialRowFilter(q) + " ORDER BY a.date, a.time, m.sort_order, m.id",
            Levels.Participation => $"SELECT pa.id AS k, a.id AS iid, {select} FROM temp._ids i JOIN appointments a ON a.id=i.id JOIN participants pa ON pa.appointment_id=a.id JOIN staff s ON s.id=pa.staff_id LEFT JOIN lookups r ON r.id=pa.role_id LEFT JOIN patients p ON p.id=a.patient_id LEFT JOIN cases c ON c.id=a.case_id"
                + ParticipationRowFilter(q) + " ORDER BY a.date, a.time, pa.sort_order",
            _ => $"SELECT a.id AS k, a.id AS iid, {select} FROM temp._ids i JOIN appointments a ON a.id=i.id LEFT JOIN patients p ON p.id=a.patient_id LEFT JOIN cases c ON c.id=a.case_id ORDER BY a.date, a.time, a.id",
        };

        using (var cmd = con.CreateCommand())
        {
            cmd.CommandText = sql;
            foreach (var name in _p.ParameterNames) cmd.Parameters.AddWithValue("@" + name, _p.Get<object?>(name) ?? DBNull.Value);
            using var rd = cmd.ExecuteReader();
            int n = 0;
            while (rd.Read())
            {
                if ((n++ & 255) == 0) ct.ThrowIfCancellationRequested();
                if (res.Rows.Count >= q.MaxRows) { res.Truncated = true; continue; }
                res.RowKeys.Add(rd.GetInt64(0));
                res.RowInterventionIds.Add(rd.IsDBNull(1) ? 0 : rd.GetInt64(1));
                var row = new List<string?>(chosen.Count);
                for (int i = 0; i < chosen.Count; i++) row.Add(Format(rd.IsDBNull(i + 2) ? null : rd.GetValue(i + 2), chosen[i].Type));
                res.Rows.Add(row);
            }
        }
        SortRows(res, q);

        LoadFacts(con, res, q);
        res.Kpis = Stats.ComputeKpis(res.Facts, res.MaterialFacts);
        res.Description = Describe(q);
        res.ElapsedMs = sw.Elapsed.TotalMilliseconds;
        if (q.PerformedFilter == "performed") res.Notes.Add("Es werden ausschließlich durchgeführte Interventionen (Status mit Kennzeichen „durchgeführt“) berücksichtigt.");
        if (res.IdentifyingRemoved) res.Notes.Add("Identifizierende Spalten wurden aufgrund fehlender Berechtigung entfernt.");
        if (res.Truncated) res.Notes.Add($"Ergebnistabelle auf {q.MaxRows} Zeilen begrenzt; Kennzahlen beziehen sich auf alle Treffer.");
        return res;
    }

    private string MaterialRowFilter(QueryDefinition q)
    {
        if (!q.MaterialOnlyMatching) return "";
        var inc = q.Devices.Where(d => !d.IsEmpty && !d.Exclude).ToList();
        if (inc.Count == 0) return "";
        return " WHERE (" + string.Join(" OR ", inc.Select(d => DeviceCriterionSql(d, "m"))) + ")";
    }

    private string ParticipationRowFilter(QueryDefinition q)
    {
        var c = new List<string>();
        if (q.StaffIds.Count > 0) c.Add($"pa.staff_id IN ({In(q.StaffIds)})");
        if (q.RoleIds.Count > 0) c.Add($"pa.role_id IN ({In(q.RoleIds)})");
        return c.Count == 0 ? "" : " WHERE " + string.Join(" AND ", c);
    }

    private static string? Format(object? v, string type)
    {
        if (v is null) return null;
        return v switch
        {
            double d => d.ToString("0.###", CultureInfo.InvariantCulture),
            long l when type == "bool" => l != 0 ? "ja" : "nein",
            _ => Convert.ToString(v, CultureInfo.InvariantCulture)
        };
    }

    private static void SortRows(QueryResult res, QueryDefinition q)
    {
        if (string.IsNullOrEmpty(q.SortBy)) return;
        var idx = res.Columns.FindIndex(c => c.Key == q.SortBy);
        if (idx < 0) return;
        var type = res.Columns[idx].Type;
        var order = Enumerable.Range(0, res.Rows.Count).ToList();
        Comparison<int> cmp = (x, y) => CompareCells(res.Rows[x][idx], res.Rows[y][idx], type);
        order.Sort((x, y) => q.SortDesc ? -cmp(x, y) : cmp(x, y));
        res.Rows = order.Select(i => res.Rows[i]).ToList();
        res.RowKeys = order.Select(i => res.RowKeys[i]).ToList();
        res.RowInterventionIds = order.Select(i => res.RowInterventionIds[i]).ToList();
    }

    public static int CompareCells(string? a, string? b, string type)
    {
        if (a is null && b is null) return 0;
        if (a is null) return 1; // fehlende Werte stets am Ende
        if (b is null) return -1;
        if (type == "num" && double.TryParse(a, NumberStyles.Float, CultureInfo.InvariantCulture, out var x) &&
            double.TryParse(b, NumberStyles.Float, CultureInfo.InvariantCulture, out var y)) return x.CompareTo(y);
        return string.Compare(a, b, StringComparison.CurrentCultureIgnoreCase);
    }

    private static void LoadFacts(SqliteConnection con, QueryResult res, QueryDefinition q)
    {
        const string staff = "trim(COALESCE(s.title,'') || ' ' || s.name)";
        res.Facts = con.Query<InterventionFact>($@"
SELECT a.id, a.date, a.patient_id, a.case_id, neos_age(p.birth_date,p.birth_year,a.date) AS age, p.sex, a.duration_actual AS duration,
  (SELECT group_concat(n, '; ') FROM (SELECT COALESCE(l.name, pr.type_name) n FROM procedures pr LEFT JOIN lookups l ON l.id=pr.type_id WHERE pr.appointment_id=a.id ORDER BY pr.sort_order)) AS types,
  st.name AS status, sn.name AS station, wa.name AS workarea, an.name AS anesthesia, ug.name AS urgency,
  CASE WHEN ug.id IS NULL THEN NULL WHEN (ug.flags & 4)<>0 THEN 1 ELSE 0 END AS emergency,
  CASE WHEN aa.id IS NOT NULL THEN CASE WHEN (aa.flags & 64)<>0 THEN 1 ELSE 0 END ELSE a.itn END AS itn,
  (SELECT group_concat(n, '; ') FROM (SELECT DISTINCT {staff} n FROM participants pa JOIN staff s ON s.id=pa.staff_id JOIN lookups r ON r.id=pa.role_id WHERE pa.appointment_id=a.id AND (r.flags & 16384)<>0)) AS main_operator,
  (SELECT {staff} FROM staff s WHERE s.id=a.responsible_staff_id) AS responsible,
  a.diagnosis
FROM temp._ids i JOIN appointments a ON a.id=i.id
LEFT JOIN patients p ON p.id=a.patient_id
LEFT JOIN lookups st ON st.id=a.status_id LEFT JOIN lookups sn ON sn.id=a.station_id LEFT JOIN lookups wa ON wa.id=a.workarea_id
LEFT JOIN lookups an ON an.id=COALESCE(a.anesthesia_actual_id,a.anesthesia_planned_id) LEFT JOIN lookups aa ON aa.id=a.anesthesia_actual_id
LEFT JOIN lookups ug ON ug.id=a.urgency_id
ORDER BY a.date, a.time").ToList();

        res.MaterialFacts = con.Query<MaterialFact>(@"
SELECT m.id, m.appointment_id AS intervention_id, m.product_name AS product, m.manufacturer, m.category, m.size_text, m.diameter, m.length, m.coating, m.generation,
  us.name AS usage, CASE WHEN m.implanted=1 OR (us.flags & 2048)<>0 THEN 1 ELSE 0 END AS implanted,
  CASE WHEN us.id IS NULL OR (us.flags & (4096|2048))<>0 THEN 1 ELSE 0 END AS consumed, m.quantity
FROM temp._ids i JOIN materials m ON m.appointment_id=i.id LEFT JOIN lookups us ON us.id=m.usage_status_id").ToList();

        res.ParticipationFacts = con.Query<ParticipationFact>($@"
SELECT pa.appointment_id AS intervention_id, {staff} AS staff, COALESCE(r.name,'(nicht festgelegt)') AS role
FROM temp._ids i JOIN participants pa ON pa.appointment_id=i.id JOIN staff s ON s.id=pa.staff_id LEFT JOIN lookups r ON r.id=pa.role_id").ToList();
    }

    // ------------------------------------------------------------------ Klartextbeschreibung (Exportdokumentation)

    public string Describe(QueryDefinition q)
    {
        var d = new List<string>();
        string L(long id) => _md.L(id)?.Name ?? $"#{id}";
        string Ls(IEnumerable<long> ids) => string.Join(", ", ids.Select(L));
        d.Add("Ebene: " + Levels.All.First(x => x.key == q.Level).label);
        d.Add("Status: " + q.PerformedFilter switch { "performed" => "nur durchgeführte", "planned" => "nur geplante/nicht durchgeführte", "cancelled" => "nur abgesagte", _ => "alle" });
        if (q.IncludeExams) d.Add("inkl. Untersuchungen");
        if (q.DateFrom != null || q.DateTo != null) d.Add($"Zeitraum: {q.DateFrom ?? "…"} bis {q.DateTo ?? "…"}");
        if (q.Year != null) d.Add($"Jahr: {q.Year}");
        if (q.Month != null) d.Add($"Monat: {q.Month}");
        if (q.TypeIds.Count > 0) d.Add($"Interventionsart ({(q.TypesAll ? "alle" : "mind. eine")}): {Ls(q.TypeIds)}");
        if (q.ExamText != null) d.Add($"Untersuchung enthält: {q.ExamText}");
        if (q.StatusIds.Count > 0) d.Add("Status: " + Ls(q.StatusIds));
        if (q.AgeMin != null || q.AgeMax != null) d.Add($"Alter: {q.AgeMin?.ToString() ?? "…"}–{q.AgeMax?.ToString() ?? "…"} Jahre");
        if (q.Sex.Count > 0) d.Add("Geschlecht: " + string.Join(", ", q.Sex.Select(Stats.SexLabel)));
        if (q.StationIds.Count > 0) d.Add("Station: " + Ls(q.StationIds));
        if (q.WorkareaIds.Count > 0) d.Add("Arbeitsbereich: " + Ls(q.WorkareaIds));
        if (q.AnesthesiaIds.Count > 0) d.Add("Anästhesie: " + Ls(q.AnesthesiaIds));
        if (q.UrgencyIds.Count > 0) d.Add("Dringlichkeit: " + Ls(q.UrgencyIds));
        if (q.ConsentStatusIds.Count > 0) d.Add("Aufklärung: " + Ls(q.ConsentStatusIds));
        if (q.Itn != null) d.Add("ITN: " + (q.Itn == 1 ? "ja" : "nein"));
        if (q.Emergency != null) d.Add(q.Emergency == "emergency" ? "nur Notfälle" : "nur elektive Eingriffe");
        if (q.StaffIds.Count > 0) d.Add("Mitarbeiter: " + string.Join(", ", q.StaffIds.Select(i => _md.S(i)?.FullName ?? $"#{i}")));
        if (q.RoleIds.Count > 0) d.Add("Rolle: " + Ls(q.RoleIds));
        if (q.ResponsibleStaffId != null) d.Add("Verantwortlich: " + _md.S(q.ResponsibleStaffId)?.FullName);
        if (q.Diagnosis != null) d.Add("Diagnose enthält: " + q.Diagnosis);
        if (q.Indication != null) d.Add("Indikation enthält: " + q.Indication);
        if (q.PatientNo != null) d.Add("Patienten-ID: " + q.PatientNo);
        if (q.CaseNo != null) d.Add("Fallnummer: " + q.CaseNo);
        if (q.DurationMin != null || q.DurationMax != null) d.Add($"Dauer: {q.DurationMin?.ToString() ?? "…"}–{q.DurationMax?.ToString() ?? "…"} min");
        if (!string.IsNullOrWhiteSpace(q.Keyword)) d.Add($"Stichwort: {KeywordParser.Describe(KeywordParser.Parse(q.Keyword))}" + (q.KeywordFields.Count > 0 ? $" in [{string.Join(", ", q.KeywordFields)}]" : "") + (q.KeywordWholeWords ? " (ganze Wörter)" : ""));
        foreach (var dv in q.Devices.Where(x => !x.IsEmpty))
        {
            var parts = new List<string>();
            void A(string l, object? v) { if (v is not null && v.ToString() != "") parts.Add($"{l}={v}"); }
            A("Produkt", dv.ProductName); A("Hersteller", dv.Manufacturer); A("Kategorie", dv.Category); A("Modell", dv.Model);
            A("Größe", dv.SizeText); A("Beschichtung", dv.Coating); A("Material", dv.Composition); A("Generation", dv.Generation);
            A("REF", dv.RefNo); A("LOT", dv.LotNo); A("UDI", dv.Udi); A("Ø≥", dv.DiameterMin); A("Ø≤", dv.DiameterMax);
            A("Länge≥", dv.LengthMin); A("Länge≤", dv.LengthMax); A("ID≥", dv.InnerMin); A("ID≤", dv.InnerMax); A("AD≥", dv.OuterMin); A("AD≤", dv.OuterMax);
            if (dv.UsageStatusIds.Count > 0) A("Verwendung", Ls(dv.UsageStatusIds));
            A("implantiert", dv.Implanted is null ? null : dv.Implanted == 1 ? "ja" : "nein"); A("Mindestanzahl", dv.MinCount);
            d.Add((dv.Exclude ? "OHNE Device [" : "Device [") + string.Join("; ", parts) + "]");
        }
        if (q.Devices.Count(x => !x.IsEmpty && !x.Exclude) > 1) d.Add(q.DistinctDevices ? "Device-Kriterien: unterschiedliche Materialpositionen" : "Device-Kriterien: unabhängig geprüft");
        if (q.Advanced is { IsEmpty: false } g) d.Add("Erweiterte Bedingungen: " + DescribeGroup(g));
        return string.Join(" | ", d);
    }

    private string DescribeGroup(ConditionGroup g)
    {
        var parts = g.Conditions.Select(c =>
        {
            var f = _fields.TryGetValue(c.Field, out var ff) ? ff.Label : c.Field;
            var op = Ops.FirstOrDefault(o => o.key == c.Op).label ?? c.Op;
            var v = c.Values.Count > 0 ? string.Join("/", c.Values.Select(x => _fields.TryGetValue(c.Field, out var fx) && fx.Type is "lookup" && long.TryParse(x, out var id) ? (_md.L(id)?.Name ?? x) : fx?.Type == "staff" && long.TryParse(x, out var sid) ? (_md.S(sid)?.Display ?? x) : x)) : c.Value;
            return $"{f} {op} {v}{(c.Op == "between" ? " und " + c.Value2 : "")}".Trim();
        }).Concat(g.Groups.Where(x => !x.IsEmpty).Select(DescribeGroup));
        var s = "(" + string.Join(g.Logic.Equals("OR", StringComparison.OrdinalIgnoreCase) ? " ODER " : " UND ", parts) + ")";
        if (g.SameDevice) s += "[dasselbe Device]";
        return g.Negate ? "NICHT " + s : s;
    }

    public static readonly (string key, string label)[] Ops =
    {
        ("eq","ist gleich"),("ne","ist ungleich"),("contains","enthält"),("notcontains","enthält nicht"),("gt","größer als"),("lt","kleiner als"),
        ("ge","größer oder gleich"),("le","kleiner oder gleich"),("between","zwischen"),("empty","ist leer"),("notempty","ist nicht leer"),("in","ist einer von")
    };

    public static IEnumerable<(string key, string label)> OpsFor(string type) => type switch
    {
        "num" or "date" => Ops.Where(o => o.key is "eq" or "ne" or "gt" or "lt" or "ge" or "le" or "between" or "empty" or "notempty"),
        "lookup" or "staff" => Ops.Where(o => o.key is "in" or "ne" or "empty" or "notempty"),
        "bool" => Ops.Where(o => o.key is "eq" or "empty" or "notempty"),
        _ => Ops.Where(o => o.key is "eq" or "ne" or "contains" or "notcontains" or "empty" or "notempty"),
    };
}
