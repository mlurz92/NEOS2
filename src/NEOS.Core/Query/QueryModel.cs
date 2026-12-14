using System.Text.Json;
using System.Text.Json.Serialization;

namespace NEOS.Core.Query;

/// <summary>Auswertungsebene: bestimmt, was eine Ergebniszeile repräsentiert.</summary>
public static class Levels
{
    public const string Patient = "patient";
    public const string Case = "case";
    public const string Intervention = "intervention";
    public const string Material = "material";
    public const string Participation = "participation";
    public static readonly (string key, string label)[] All =
    {
        (Patient, "Ein Datensatz pro Patient"),
        (Case, "Ein Datensatz pro Behandlungsfall"),
        (Intervention, "Ein Datensatz pro Intervention"),
        (Material, "Ein Datensatz pro Device/Materialposition"),
        (Participation, "Ein Datensatz pro Mitarbeiterbeteiligung"),
    };
}

/// <summary>Vollständige, serialisierbare Abfragedefinition (wird auch für gespeicherte Abfragen verwendet).</summary>
public class QueryDefinition
{
    public string Level { get; set; } = Levels.Intervention;
    public bool IncludeExams { get; set; }
    /// <summary>performed | planned | cancelled | all</summary>
    public string PerformedFilter { get; set; } = "performed";
    public string? DateFrom { get; set; }
    public string? DateTo { get; set; }
    public int? Year { get; set; }
    public int? Month { get; set; }
    public List<long> TypeIds { get; set; } = new();
    public bool TypesAll { get; set; }
    public string? ExamText { get; set; }
    public List<long> StatusIds { get; set; } = new();
    public int? AgeMin { get; set; }
    public int? AgeMax { get; set; }
    public List<string> Sex { get; set; } = new();
    public List<long> StationIds { get; set; } = new();
    public List<long> WorkareaIds { get; set; } = new();
    public List<long> AnesthesiaIds { get; set; } = new();
    public List<long> UrgencyIds { get; set; } = new();
    public List<long> ConsentStatusIds { get; set; } = new();
    public int? Itn { get; set; }
    /// <summary>emergency | elective | null</summary>
    public string? Emergency { get; set; }
    public List<long> StaffIds { get; set; } = new();
    public List<long> RoleIds { get; set; } = new();
    public long? ResponsibleStaffId { get; set; }
    public string? Diagnosis { get; set; }
    public string? Indication { get; set; }
    public string? PatientNo { get; set; }
    public string? CaseNo { get; set; }
    public string? Notes { get; set; }
    public int? DurationMin { get; set; }
    public int? DurationMax { get; set; }
    public string? Keyword { get; set; }
    public bool KeywordWholeWords { get; set; }
    public List<string> KeywordFields { get; set; } = new();
    public List<DeviceCriterion> Devices { get; set; } = new();
    public bool DistinctDevices { get; set; } = true;
    public bool MaterialOnlyMatching { get; set; } = true;
    public ConditionGroup? Advanced { get; set; }
    public List<string> Columns { get; set; } = new();
    public string? SortBy { get; set; }
    public bool SortDesc { get; set; }
    public string? GroupBy { get; set; }
    public int MaxRows { get; set; } = 100000;

    public string ToJson() => JsonSerializer.Serialize(this, JsonOpts);
    public static QueryDefinition FromJson(string json) => JsonSerializer.Deserialize<QueryDefinition>(json, JsonOpts) ?? new();
    public QueryDefinition Clone() => FromJson(ToJson());
    public static readonly JsonSerializerOptions JsonOpts = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, WriteIndented = false };
}

/// <summary>
/// Bedingungen an EIN Device (alle Angaben gelten für dieselbe Materialposition).
/// Mehrere DeviceCriterion-Einträge betreffen unterschiedliche Materialpositionen (bei DistinctDevices = true erzwungen).
/// </summary>
public class DeviceCriterion
{
    public bool Exclude { get; set; }
    public string? ProductName { get; set; }
    public string? Manufacturer { get; set; }
    public string? Category { get; set; }
    public string? Model { get; set; }
    public string? SizeText { get; set; }
    public string? Coating { get; set; }
    public string? Composition { get; set; }
    public string? Generation { get; set; }
    public string? RefNo { get; set; }
    public string? LotNo { get; set; }
    public string? Udi { get; set; }
    public double? DiameterMin { get; set; }
    public double? DiameterMax { get; set; }
    public double? LengthMin { get; set; }
    public double? LengthMax { get; set; }
    public double? InnerMin { get; set; }
    public double? InnerMax { get; set; }
    public double? OuterMin { get; set; }
    public double? OuterMax { get; set; }
    public List<long> UsageStatusIds { get; set; } = new();
    public int? Implanted { get; set; }
    public long? PropertyFieldId { get; set; }
    public string? PropertyValue { get; set; }
    /// <summary>Mindestanzahl (Summe der Stückzahlen) passender Positionen innerhalb der Intervention.</summary>
    public int? MinCount { get; set; }
    public bool IsEmpty =>
        ProductName is null && Manufacturer is null && Category is null && Model is null && SizeText is null && Coating is null &&
        Composition is null && Generation is null && RefNo is null && LotNo is null && Udi is null && DiameterMin is null &&
        DiameterMax is null && LengthMin is null && LengthMax is null && InnerMin is null && InnerMax is null && OuterMin is null &&
        OuterMax is null && UsageStatusIds.Count == 0 && Implanted is null && PropertyFieldId is null && MinCount is null;
}

public class Condition
{
    public string Field { get; set; } = "";
    /// <summary>eq, ne, contains, notcontains, gt, lt, ge, le, between, empty, notempty, in</summary>
    public string Op { get; set; } = "eq";
    public string? Value { get; set; }
    public string? Value2 { get; set; }
    public List<string> Values { get; set; } = new();
}

public class ConditionGroup
{
    public string Logic { get; set; } = "AND";
    public bool Negate { get; set; }
    /// <summary>Device-Bedingungen dieser Gruppe müssen von derselben Materialposition erfüllt werden.</summary>
    public bool SameDevice { get; set; }
    public List<Condition> Conditions { get; set; } = new();
    public List<ConditionGroup> Groups { get; set; } = new();
    public bool IsEmpty => Conditions.Count == 0 && Groups.All(g => g.IsEmpty);
}

public class ResultColumn
{
    public string Key { get; set; } = "";
    public string Label { get; set; } = "";
    /// <summary>text | num | date | bool</summary>
    public string Type { get; set; } = "text";
    public string? Description { get; set; }
}

/// <summary>Kompakte Fakten je Intervention für Kennzahlen, Statistik und Diagramme.</summary>
public class InterventionFact
{
    public long Id { get; set; }
    public string Date { get; set; } = "";
    public long? PatientId { get; set; }
    public long? CaseId { get; set; }
    public int? Age { get; set; }
    public string? Sex { get; set; }
    public int? Duration { get; set; }
    public string? Types { get; set; }
    public string? Status { get; set; }
    public string? Station { get; set; }
    public string? Workarea { get; set; }
    public string? Anesthesia { get; set; }
    public string? Urgency { get; set; }
    public int? Emergency { get; set; }
    public int? Itn { get; set; }
    public string? MainOperator { get; set; }
    public string? Responsible { get; set; }
    public string? Diagnosis { get; set; }
}

public class MaterialFact
{
    public long Id { get; set; }
    public long InterventionId { get; set; }
    public string? Product { get; set; }
    public string? Manufacturer { get; set; }
    public string? Category { get; set; }
    public string? SizeText { get; set; }
    public double? Diameter { get; set; }
    public double? Length { get; set; }
    public string? Coating { get; set; }
    public string? Generation { get; set; }
    public string? Usage { get; set; }
    public int Implanted { get; set; }
    public int Consumed { get; set; }
    public int Quantity { get; set; }
}

public class ParticipationFact
{
    public long InterventionId { get; set; }
    public string? Staff { get; set; }
    public string? Role { get; set; }
}

public class Kpis
{
    public int Interventions { get; set; }
    public int Patients { get; set; }
    public int Cases { get; set; }
    public int InterventionsWithoutCase { get; set; }
    public int DevicePositions { get; set; }
    public int DevicesUsed { get; set; }
    public int DevicesImplanted { get; set; }
    public int Male { get; set; }
    public int Female { get; set; }
    public int Diverse { get; set; }
    public int SexMissing { get; set; }
    public Descriptive Age { get; set; } = new();
    public Descriptive Duration { get; set; } = new();
    public int Emergency { get; set; }
    public int Elective { get; set; }
    public int UrgencyMissing { get; set; }
    public int ItnYes { get; set; }
    public int ItnNo { get; set; }
    public int ItnMissing { get; set; }
    /// <summary>Bezugsgröße: Patientensex/-alter beziehen sich auf Patienten (je Patient erste Intervention im Zeitraum).</summary>
    public string Reference { get; set; } = "";
}

public class QueryResult
{
    public string Level { get; set; } = Levels.Intervention;
    public List<ResultColumn> Columns { get; set; } = new();
    public List<List<string?>> Rows { get; set; } = new();
    /// <summary>Interner Schlüssel je Zeile (Interventions-, Patienten-, Material-ID ...), für Direktaufruf.</summary>
    public List<long> RowKeys { get; set; } = new();
    public List<long> RowInterventionIds { get; set; } = new();
    public Kpis Kpis { get; set; } = new();
    public List<InterventionFact> Facts { get; set; } = new();
    public List<MaterialFact> MaterialFacts { get; set; } = new();
    public List<ParticipationFact> ParticipationFacts { get; set; } = new();
    public bool Truncated { get; set; }
    public double ElapsedMs { get; set; }
    public List<string> Notes { get; set; } = new();
    public bool IdentifyingRemoved { get; set; }
    public string Description { get; set; } = "";
}

public class ExportOptions
{
    /// <summary>identifying | pseudonymized | aggregated</summary>
    public string Mode { get; set; } = "pseudonymized";
    public string? Project { get; set; }
    public List<string> Columns { get; set; } = new();
    public List<long> OnlyKeys { get; set; } = new();
    public string Format { get; set; } = "xlsx";
}

public class ExportTable
{
    public List<ResultColumn> Columns { get; set; } = new();
    public List<List<string?>> Rows { get; set; } = new();
    /// <summary>Dokumentation (Abschnitt, Schlüssel, Wert): Filter, Exportdatum, Ebene, Feldbedeutungen.</summary>
    public List<string[]> DocRows { get; set; } = new();
    public string Title { get; set; } = "";
    public string Mode { get; set; } = "";
    public string Level { get; set; } = "";
}
