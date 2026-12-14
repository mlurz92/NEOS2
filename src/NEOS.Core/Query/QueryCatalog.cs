using NEOS.Core.Models;

namespace NEOS.Core.Query;

/// <summary>Filterbares Datenfeld des erweiterten Abfragegenerators.</summary>
public class QueryField
{
    public string Key { get; set; } = "";
    public string Label { get; set; } = "";
    public string Group { get; set; } = "";
    /// <summary>text | num | date | lookup | staff | bool | sex</summary>
    public string Type { get; set; } = "text";
    /// <summary>i = Intervention (a,p,c), m = Materialposition (m), pa = Beteiligung (pa), pr = Prozedur (pr)</summary>
    public string Scope { get; set; } = "i";
    public string Sql { get; set; } = "";
    public string? LookupCategory { get; set; }
    public override string ToString() => $"{Group}: {Label}";
}

/// <summary>Ergebnisspalte je Auswertungsebene.</summary>
public class ColumnDef
{
    public string Key { get; set; } = "";
    public string Label { get; set; } = "";
    public string Type { get; set; } = "text";
    public string Sql { get; set; } = "";
    public bool Identifying { get; set; }
    public bool Default { get; set; }
    public string? Description { get; set; }
}

public static class QueryCatalog
{
    private const string StaffName = "trim(COALESCE(s.title,'') || ' ' || COALESCE(s.first_name || ' ','') || s.name)";

    public static List<QueryField> Fields(MasterData? md = null)
    {
        var f = new List<QueryField>
        {
            new() { Key="date", Label="Interventionsdatum", Group="Intervention", Type="date", Sql="a.date" },
            new() { Key="year", Label="Kalenderjahr", Group="Intervention", Type="num", Sql="CAST(substr(a.date,1,4) AS INTEGER)" },
            new() { Key="month", Label="Monat", Group="Intervention", Type="num", Sql="CAST(substr(a.date,6,2) AS INTEGER)" },
            new() { Key="time", Label="Uhrzeit", Group="Intervention", Type="text", Sql="a.time" },
            new() { Key="type", Label="Interventionsart", Group="Intervention", Type="lookup", Scope="pr", Sql="pr.type_id", LookupCategory=Cat.InterventionType },
            new() { Key="type_count", Label="Anzahl Interventionsarten", Group="Intervention", Type="num", Sql="(SELECT count(*) FROM procedures x WHERE x.appointment_id=a.id)" },
            new() { Key="exam", Label="Untersuchungsart (Freitext)", Group="Intervention", Type="text", Sql="a.exam_label" },
            new() { Key="kind", Label="Terminart (exam/intervention)", Group="Intervention", Type="text", Sql="a.kind" },
            new() { Key="diagnosis", Label="Diagnose", Group="Intervention", Type="text", Sql="a.diagnosis" },
            new() { Key="indication", Label="Indikation", Group="Intervention", Type="text", Sql="a.indication" },
            new() { Key="notes", Label="Bemerkungen", Group="Intervention", Type="text", Sql="a.notes" },
            new() { Key="specifics", Label="Besonderheiten", Group="Intervention", Type="text", Sql="a.specifics" },
            new() { Key="material_need", Label="Materialbedarf", Group="Intervention", Type="text", Sql="a.material_need" },
            new() { Key="status", Label="Status", Group="Intervention", Type="lookup", Sql="a.status_id", LookupCategory=Cat.Status },
            new() { Key="station", Label="Station", Group="Intervention", Type="lookup", Sql="a.station_id", LookupCategory=Cat.Station },
            new() { Key="workarea", Label="Arbeitsbereich", Group="Intervention", Type="lookup", Sql="a.workarea_id", LookupCategory=Cat.Workarea },
            new() { Key="urgency", Label="Dringlichkeit", Group="Intervention", Type="lookup", Sql="a.urgency_id", LookupCategory=Cat.Urgency },
            new() { Key="emergency", Label="Notfall (ja/nein)", Group="Intervention", Type="bool", Sql="(SELECT CASE WHEN (u.flags & 4)<>0 THEN 1 ELSE 0 END FROM lookups u WHERE u.id=a.urgency_id)" },
            new() { Key="anesthesia_planned", Label="Anästhesie geplant", Group="Intervention", Type="lookup", Sql="a.anesthesia_planned_id", LookupCategory=Cat.Anesthesia },
            new() { Key="anesthesia", Label="Anästhesieverfahren (tatsächlich)", Group="Intervention", Type="lookup", Sql="a.anesthesia_actual_id", LookupCategory=Cat.Anesthesia },
            new() { Key="itn", Label="ITN", Group="Intervention", Type="bool", Sql="a.itn" },
            new() { Key="consent", Label="Aufklärungsstatus", Group="Intervention", Type="lookup", Sql="a.consent_status_id", LookupCategory=Cat.ConsentStatus },
            new() { Key="duration", Label="Interventionsdauer (tatsächlich, min)", Group="Intervention", Type="num", Sql="a.duration_actual" },
            new() { Key="duration_planned", Label="Geplante Dauer (min)", Group="Intervention", Type="num", Sql="a.duration_planned" },
            new() { Key="responsible", Label="Verantwortlicher Arzt", Group="Personal", Type="staff", Sql="a.responsible_staff_id" },
            new() { Key="participant", Label="Beteiligter Mitarbeiter", Group="Personal", Type="staff", Scope="pa", Sql="pa.staff_id" },
            new() { Key="participant_role", Label="Beteiligungsrolle", Group="Personal", Type="lookup", Scope="pa", Sql="pa.role_id", LookupCategory=Cat.Role },
            new() { Key="age", Label="Alter bei Intervention (Jahre)", Group="Patient", Type="num", Sql="neos_age(p.birth_date, p.birth_year, a.date)" },
            new() { Key="sex", Label="Geschlecht", Group="Patient", Type="sex", Sql="p.sex" },
            new() { Key="birth_year", Label="Geburtsjahr", Group="Patient", Type="num", Sql="COALESCE(CAST(substr(p.birth_date,1,4) AS INTEGER), p.birth_year)" },
            new() { Key="patient_no", Label="Patienten-ID", Group="Patient", Type="text", Sql="p.patient_no" },
            new() { Key="case_no", Label="Fallnummer", Group="Patient", Type="text", Sql="c.case_no" },
            new() { Key="patient_diagnosis", Label="Diagnose (Patient)", Group="Patient", Type="text", Sql="p.diagnosis" },
            new() { Key="device_count", Label="Anzahl Materialpositionen", Group="Material", Type="num", Sql="(SELECT count(*) FROM materials x WHERE x.appointment_id=a.id)" },
            new() { Key="m_product", Label="Produktname", Group="Device", Type="text", Scope="m", Sql="m.product_name" },
            new() { Key="m_manufacturer", Label="Hersteller", Group="Device", Type="text", Scope="m", Sql="m.manufacturer" },
            new() { Key="m_category", Label="Produktkategorie", Group="Device", Type="text", Scope="m", Sql="m.category" },
            new() { Key="m_model", Label="Modell/Variante", Group="Device", Type="text", Scope="m", Sql="m.model" },
            new() { Key="m_size", Label="Produktgröße (Text)", Group="Device", Type="text", Scope="m", Sql="m.size_text" },
            new() { Key="m_diameter", Label="Durchmesser", Group="Device", Type="num", Scope="m", Sql="m.diameter" },
            new() { Key="m_length", Label="Länge", Group="Device", Type="num", Scope="m", Sql="m.length" },
            new() { Key="m_inner", Label="Innendurchmesser", Group="Device", Type="num", Scope="m", Sql="m.inner_diameter" },
            new() { Key="m_outer", Label="Außendurchmesser", Group="Device", Type="num", Scope="m", Sql="m.outer_diameter" },
            new() { Key="m_quantity", Label="Anzahl (Stück)", Group="Device", Type="num", Scope="m", Sql="m.quantity" },
            new() { Key="m_coating", Label="Oberflächenbeschichtung", Group="Device", Type="text", Scope="m", Sql="m.coating" },
            new() { Key="m_composition", Label="Materialzusammensetzung", Group="Device", Type="text", Scope="m", Sql="m.composition" },
            new() { Key="m_generation", Label="Device-Generation", Group="Device", Type="text", Scope="m", Sql="m.generation" },
            new() { Key="m_ref", Label="Artikelnummer (REF)", Group="Device", Type="text", Scope="m", Sql="m.ref_no" },
            new() { Key="m_lot", Label="Chargennummer (LOT)", Group="Device", Type="text", Scope="m", Sql="m.lot_no" },
            new() { Key="m_udi", Label="UDI", Group="Device", Type="text", Scope="m", Sql="m.udi" },
            new() { Key="m_usage", Label="Verwendungsstatus", Group="Device", Type="lookup", Scope="m", Sql="m.usage_status_id", LookupCategory=Cat.UsageStatus },
            new() { Key="m_implanted", Label="Implantiert", Group="Device", Type="bool", Scope="m", Sql="m.implanted" },
            new() { Key="m_notes", Label="Materialbemerkung", Group="Device", Type="text", Scope="m", Sql="m.notes" },
        };
        if (md != null)
        {
            foreach (var cf in md.CustomFields.Where(x => x.InQuery).OrderBy(x => x.SortOrder))
            {
                var col = cf.IsNumeric ? "value_num" : "value_text";
                var type = cf.FieldType switch { "int" or "decimal" or "range" => "num", "date" => "date", "bool" => "bool", _ => "text" };
                if (cf.Module == "intervention")
                    f.Add(new QueryField { Key = $"cf:{cf.Id}", Label = cf.Name + (cf.Unit is { Length: > 0 } ? $" ({cf.Unit})" : ""), Group = "Zusatzfelder", Type = type, Sql = $"(SELECT {col} FROM custom_values WHERE field_id={cf.Id} AND entity_id=a.id)" });
                else if (cf.Module == "material")
                    f.Add(new QueryField { Key = $"mcf:{cf.Id}", Label = cf.Name + (cf.Unit is { Length: > 0 } ? $" ({cf.Unit})" : ""), Group = "Device-Merkmale", Type = type, Scope = "m", Sql = $"(SELECT {col} FROM custom_values WHERE field_id={cf.Id} AND entity_id=m.id)" });
                else if (cf.Module == "patient")
                    f.Add(new QueryField { Key = $"pcf:{cf.Id}", Label = cf.Name, Group = "Patient", Type = type, Sql = $"(SELECT {col} FROM custom_values WHERE field_id={cf.Id} AND entity_id=p.id)" });
            }
        }
        return f;
    }

    public static readonly (string key, string label)[] KeywordFields =
    {
        ("diagnosis", "Diagnosen"), ("indication", "Indikationen"), ("notes", "Bemerkungen/Besonderheiten"),
        ("intervention", "Interventions-/Untersuchungsbezeichnungen"), ("product", "Produkt-/Device-Bezeichnungen inkl. Alternativnamen"),
        ("manufacturer", "Hersteller"), ("category", "Produktkategorien"), ("material_notes", "Materialbemerkungen/Beschichtung/Zusammensetzung"),
        ("custom", "Individuelle Textfelder"),
    };

    // ---------------- Ergebnisspalten ----------------
    private const string Types = "(SELECT group_concat(n, '; ') FROM (SELECT COALESCE(l.name, pr.type_name) n FROM procedures pr LEFT JOIN lookups l ON l.id=pr.type_id WHERE pr.appointment_id=a.id ORDER BY pr.sort_order))";
    private static string RoleStaff(int flag) => $"(SELECT group_concat(n, '; ') FROM (SELECT DISTINCT {StaffName} n FROM participants pa JOIN staff s ON s.id=pa.staff_id JOIN lookups r ON r.id=pa.role_id WHERE pa.appointment_id=a.id AND (r.flags & {flag})<>0))";

    public static List<ColumnDef> Columns(string level, MasterData? md = null)
    {
        var interventionCommon = new List<ColumnDef>
        {
            new() { Key="date", Label="Interventionsdatum", Type="date", Sql="a.date", Default=true },
            new() { Key="time", Label="Uhrzeit", Sql="a.time" },
            new() { Key="patient", Label="Patient", Sql="p.last_name || COALESCE(', ' || p.first_name, '')", Identifying=true, Default=true },
            new() { Key="patient_no", Label="Patienten-ID", Sql="p.patient_no", Identifying=true },
            new() { Key="case_no", Label="Fallnummer", Sql="c.case_no", Identifying=true },
            new() { Key="birth_date", Label="Geburtsdatum", Type="date", Sql="COALESCE(p.birth_date, CAST(p.birth_year AS TEXT))", Identifying=true, Default=true },
            new() { Key="age", Label="Alter bei Intervention", Type="num", Sql="neos_age(p.birth_date, p.birth_year, a.date)", Default=true },
            new() { Key="sex", Label="Geschlecht", Sql="p.sex", Default=true },
            new() { Key="types", Label="Intervention", Sql=Types, Default=true },
            new() { Key="exam", Label="Untersuchung", Sql="a.exam_label" },
            new() { Key="main_operator", Label="Hauptinterventionalist", Sql=RoleStaff(16384), Default=true },
            new() { Key="supervisor", Label="Supervisor", Sql=RoleStaff(32768) },
            new() { Key="assistant", Label="Assistierende Ärzte", Sql=RoleStaff(65536) },
            new() { Key="participants", Label="Weitere beteiligte Ärzte (Rolle)", Sql=$"(SELECT group_concat({StaffName} || COALESCE(' (' || r.name || ')', ' (Rolle nicht festgelegt)'), '; ') FROM participants pa JOIN staff s ON s.id=pa.staff_id LEFT JOIN lookups r ON r.id=pa.role_id WHERE pa.appointment_id=a.id)" },
            new() { Key="responsible", Label="Verantwortlicher Arzt", Sql=$"(SELECT {StaffName} FROM staff s WHERE s.id=a.responsible_staff_id)" },
            new() { Key="diagnosis", Label="Diagnose", Sql="a.diagnosis", Default=true },
            new() { Key="indication", Label="Indikation", Sql="a.indication" },
            new() { Key="devices", Label="Verwendete Devices", Sql="(SELECT group_concat(CASE WHEN m.quantity>1 THEN m.quantity || '× ' ELSE '' END || m.product_name || COALESCE(' ' || m.size_text, ''), '; ') FROM materials m WHERE m.appointment_id=a.id)", Default=true },
            new() { Key="manufacturers", Label="Hersteller", Sql="(SELECT group_concat(DISTINCT m.manufacturer) FROM materials m WHERE m.appointment_id=a.id)" },
            new() { Key="sizes", Label="Produktgrößen", Sql="(SELECT group_concat(m.size_text, '; ') FROM materials m WHERE m.appointment_id=a.id AND m.size_text IS NOT NULL)" },
            new() { Key="device_count", Label="Anzahl Devices (Stück)", Type="num", Sql="(SELECT COALESCE(sum(m.quantity),0) FROM materials m WHERE m.appointment_id=a.id)" },
            new() { Key="duration", Label="Interventionsdauer (min)", Type="num", Sql="a.duration_actual", Default=true },
            new() { Key="duration_planned", Label="Geplante Dauer (min)", Type="num", Sql="a.duration_planned" },
            new() { Key="itn", Label="ITN", Type="bool", Sql="a.itn" },
            new() { Key="anesthesia", Label="Anästhesieverfahren", Sql="(SELECT name FROM lookups WHERE id=COALESCE(a.anesthesia_actual_id, a.anesthesia_planned_id))" },
            new() { Key="urgency", Label="Dringlichkeit", Sql="(SELECT name FROM lookups WHERE id=a.urgency_id)" },
            new() { Key="station", Label="Station", Sql="(SELECT name FROM lookups WHERE id=a.station_id)" },
            new() { Key="workarea", Label="Arbeitsbereich", Sql="(SELECT name FROM lookups WHERE id=a.workarea_id)" },
            new() { Key="consent", Label="Aufklärungsstatus", Sql="(SELECT name FROM lookups WHERE id=a.consent_status_id)" },
            new() { Key="status", Label="Status", Sql="(SELECT name FROM lookups WHERE id=a.status_id)", Default=true },
            new() { Key="notes", Label="Bemerkungen", Sql="a.notes" },
            new() { Key="specifics", Label="Besonderheiten", Sql="a.specifics" },
        };
        if (md != null)
            foreach (var cf in md.CustomFields.Where(x => x.Module == "intervention" && x.InExport).OrderBy(x => x.SortOrder))
                interventionCommon.Add(new ColumnDef { Key = $"cf:{cf.Id}", Label = cf.Name + (cf.Unit is { Length: > 0 } ? $" ({cf.Unit})" : ""), Type = cf.IsNumeric ? "num" : "text", Sql = $"(SELECT COALESCE(CAST(value_num AS TEXT), value_text) FROM custom_values WHERE field_id={cf.Id} AND entity_id=a.id)", Description = cf.Description });

        switch (level)
        {
            case Levels.Patient:
                return new List<ColumnDef>
                {
                    new() { Key="patient", Label="Patient", Sql="p.last_name || COALESCE(', ' || p.first_name, '')", Identifying=true, Default=true },
                    new() { Key="patient_no", Label="Patienten-ID", Sql="p.patient_no", Identifying=true, Default=true },
                    new() { Key="birth_date", Label="Geburtsdatum", Type="date", Sql="COALESCE(p.birth_date, CAST(p.birth_year AS TEXT))", Identifying=true, Default=true },
                    new() { Key="sex", Label="Geschlecht", Sql="p.sex", Default=true },
                    new() { Key="age_first", Label="Alter bei erster Intervention", Type="num", Sql="neos_age(p.birth_date, p.birth_year, min(a.date))", Default=true },
                    new() { Key="n_interventions", Label="Anzahl Interventionen", Type="num", Sql="count(DISTINCT a.id)", Default=true },
                    new() { Key="n_cases", Label="Anzahl Behandlungsfälle", Type="num", Sql="count(DISTINCT a.case_id)", Default=true },
                    new() { Key="first_date", Label="Erste Intervention", Type="date", Sql="min(a.date)", Default=true },
                    new() { Key="last_date", Label="Letzte Intervention", Type="date", Sql="max(a.date)", Default=true },
                    new() { Key="types", Label="Interventionsarten", Sql="(SELECT group_concat(DISTINCT COALESCE(l.name, pr.type_name)) FROM procedures pr JOIN _ids i2 ON i2.id=pr.appointment_id JOIN appointments a2 ON a2.id=pr.appointment_id LEFT JOIN lookups l ON l.id=pr.type_id WHERE a2.patient_id=p.id)", Default=true },
                    new() { Key="diagnosis", Label="Diagnose (Patient)", Sql="p.diagnosis" },
                };
            case Levels.Case:
                return new List<ColumnDef>
                {
                    new() { Key="case_no", Label="Fallnummer", Sql="COALESCE(c.case_no, '(ohne Fall)')", Identifying=true, Default=true },
                    new() { Key="patient", Label="Patient", Sql="p.last_name || COALESCE(', ' || p.first_name, '')", Identifying=true, Default=true },
                    new() { Key="patient_no", Label="Patienten-ID", Sql="p.patient_no", Identifying=true },
                    new() { Key="sex", Label="Geschlecht", Sql="p.sex", Default=true },
                    new() { Key="age_first", Label="Alter bei erster Intervention", Type="num", Sql="neos_age(p.birth_date, p.birth_year, min(a.date))", Default=true },
                    new() { Key="n_interventions", Label="Anzahl Interventionen", Type="num", Sql="count(DISTINCT a.id)", Default=true },
                    new() { Key="first_date", Label="Erste Intervention", Type="date", Sql="min(a.date)", Default=true },
                    new() { Key="last_date", Label="Letzte Intervention", Type="date", Sql="max(a.date)", Default=true },
                    new() { Key="admission", Label="Aufnahmedatum", Type="date", Sql="c.admission_date" },
                    new() { Key="diagnosis", Label="Diagnose (Fall)", Sql="c.diagnosis", Default=true },
                };
            case Levels.Material:
                var mat = new List<ColumnDef>
                {
                    new() { Key="date", Label="Interventionsdatum", Type="date", Sql="a.date", Default=true },
                    new() { Key="patient", Label="Patient", Sql="p.last_name || COALESCE(', ' || p.first_name, '')", Identifying=true, Default=true },
                    new() { Key="patient_no", Label="Patienten-ID", Sql="p.patient_no", Identifying=true },
                    new() { Key="types", Label="Intervention", Sql=Types, Default=true },
                    new() { Key="product", Label="Produkt", Sql="m.product_name", Default=true },
                    new() { Key="manufacturer", Label="Hersteller", Sql="m.manufacturer", Default=true },
                    new() { Key="category", Label="Produktkategorie", Sql="m.category", Default=true },
                    new() { Key="model", Label="Modell/Variante", Sql="m.model" },
                    new() { Key="size", Label="Größe", Sql="m.size_text", Default=true },
                    new() { Key="diameter", Label="Durchmesser", Type="num", Sql="m.diameter" },
                    new() { Key="length", Label="Länge", Type="num", Sql="m.length" },
                    new() { Key="inner", Label="Innendurchmesser", Type="num", Sql="m.inner_diameter" },
                    new() { Key="outer", Label="Außendurchmesser", Type="num", Sql="m.outer_diameter" },
                    new() { Key="quantity", Label="Anzahl", Type="num", Sql="m.quantity", Default=true },
                    new() { Key="ref", Label="REF", Sql="m.ref_no" },
                    new() { Key="lot", Label="LOT", Sql="m.lot_no", Default=true },
                    new() { Key="udi", Label="UDI", Sql="m.udi" },
                    new() { Key="coating", Label="Beschichtung", Sql="m.coating", Default=true },
                    new() { Key="composition", Label="Material", Sql="m.composition" },
                    new() { Key="generation", Label="Generation", Sql="m.generation" },
                    new() { Key="usage", Label="Verwendungsstatus", Sql="(SELECT name FROM lookups WHERE id=m.usage_status_id)", Default=true },
                    new() { Key="implanted", Label="Implantiert", Type="bool", Sql="m.implanted" },
                    new() { Key="mnotes", Label="Bemerkung", Sql="m.notes" },
                    new() { Key="main_operator", Label="Hauptinterventionalist", Sql=RoleStaff(16384) },
                };
                if (md != null)
                    foreach (var cf in md.CustomFields.Where(x => x.Module == "material" && x.InExport).OrderBy(x => x.SortOrder))
                        mat.Add(new ColumnDef { Key = $"mcf:{cf.Id}", Label = cf.Name + (cf.Unit is { Length: > 0 } ? $" ({cf.Unit})" : ""), Type = cf.IsNumeric ? "num" : "text", Sql = $"(SELECT COALESCE(CAST(value_num AS TEXT), value_text) FROM custom_values WHERE field_id={cf.Id} AND entity_id=m.id)" });
                return mat;
            case Levels.Participation:
                return new List<ColumnDef>
                {
                    new() { Key="date", Label="Interventionsdatum", Type="date", Sql="a.date", Default=true },
                    new() { Key="staff", Label="Mitarbeiter", Sql=StaffName, Default=true },
                    new() { Key="role", Label="Beteiligungsrolle", Sql="COALESCE(r.name, '(nicht festgelegt)')", Default=true },
                    new() { Key="patient", Label="Patient", Sql="p.last_name || COALESCE(', ' || p.first_name, '')", Identifying=true, Default=true },
                    new() { Key="types", Label="Intervention", Sql=Types, Default=true },
                    new() { Key="duration", Label="Interventionsdauer (min)", Type="num", Sql="a.duration_actual" },
                    new() { Key="urgency", Label="Dringlichkeit", Sql="(SELECT name FROM lookups WHERE id=a.urgency_id)" },
                    new() { Key="status", Label="Status", Sql="(SELECT name FROM lookups WHERE id=a.status_id)" },
                };
            default:
                return interventionCommon;
        }
    }
}
