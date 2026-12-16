namespace NEOS.Core.Models;

/// <summary>Stammdaten-Kategorien der generischen Tabelle lookups.</summary>
public static class Cat
{
    public const string Station = "station";
    public const string Status = "status";
    public const string Workarea = "workarea";
    public const string Exam = "exam";
    public const string InterventionType = "intervention_type";
    public const string Role = "role";
    public const string Anesthesia = "anesthesia";
    public const string Urgency = "urgency";
    public const string ConsentStatus = "consent_status";
    public const string ConsentCategory = "consent_category";
    public const string Priority = "priority";
    public const string TaskStatus = "task_status";
    public const string DutyType = "duty_type";
    public const string Manufacturer = "manufacturer";
    public const string DeviceCategory = "device_category";
    public const string UsageStatus = "usage_status";
    public const string Coating = "coating";
    public const string Modality = "modality";
    public const string Room = "room";

    public static readonly (string key, string label, string description)[] All =
    {
        (Station, "Stationen", "Stationen mit Farbkennzeichnung"),
        (Status, "Termin-/Interventionsstatus", "Status mit Farben; Kennzeichen 'durchgeführt' steuert Auswertungen"),
        (Workarea, "Arbeitsbereiche", "Arbeitsbereiche/Räume der Übersicht (DSA, CT, MRT ...)"),
        (Room, "Raumbezeichnungen", "Zusätzliche Raumbezeichnungen (z. B. für Aufklärungen)"),
        (Modality, "Modalitäten", "Modalitäten"),
        (Exam, "Untersuchungen", "Untersuchungsarten (Autovervollständigung)"),
        (InterventionType, "Interventionsarten", "Interventionsarten / Teilprozeduren"),
        (Role, "Beteiligungsrollen", "Rollen der beteiligten Mitarbeiter"),
        (Anesthesia, "Anästhesieverfahren", "Anästhesieverfahren; Kennzeichen 'ITN' für Allgemeinanästhesie"),
        (Urgency, "Dringlichkeit", "Dringlichkeitskategorien; Kennzeichen 'Notfall'"),
        (ConsentStatus, "Aufklärungsstatus", "Status der Aufklärung"),
        (ConsentCategory, "Aufklärungskategorien", "Kategorien von Aufklärungsgesprächen"),
        (Priority, "Prioritäten", "Prioritäten der Aufgaben"),
        (TaskStatus, "Aufgabenstatus", "Status der Aufgaben"),
        (DutyType, "Diensttypen", "Dienstlinien, Rufbereitschaften und Abwesenheiten"),
        (Manufacturer, "Hersteller", "Hersteller von Materialien/Devices"),
        (DeviceCategory, "Device-Kategorien", "Produktkategorien"),
        (UsageStatus, "Verwendungsstatus Material", "Geplant, geöffnet, verwendet, implantiert ..."),
        (Coating, "Oberflächenbeschichtungen", "Beschichtungen (Autovervollständigung)"),
    };
}

[Flags]
public enum LookupFlags
{
    None = 0,
    Performed = 1,      // Status: zählt als durchgeführt
    Cancelled = 2,      // Status: abgesagt
    Emergency = 4,      // Dringlichkeit: Notfall
    Absence = 8,        // Diensttyp: Abwesenheit
    Exclusive = 16,     // Diensttyp: nur ein Mitarbeiter je Tag
    RequiredDaily = 32, // Diensttyp: tägliche Besetzung erforderlich (24/7)
    Itn = 64,           // Anästhesie: Allgemeinanästhesie/ITN
    Done = 128,         // Aufgaben-/Aufklärungsstatus: erledigt
    Running = 256,      // Status: läuft
    ShowInOverview = 512, // Arbeitsbereich: in Übersicht anzeigen
    Pending = 1024,     // offen
    Implanted = 2048,   // Verwendungsstatus: implantiert
    Used = 4096,        // Verwendungsstatus: verwendet (zählt als Verbrauch)
    Planned = 8192,     // Status/Verwendung: geplant
    MainOperator = 16384, // Rolle: Hauptinterventionalist
    Supervisor = 32768,   // Rolle: Supervisor
    Assistant = 65536,    // Rolle: assistierender Arzt
}

public class Lookup
{
    public long Id { get; set; }
    public string Category { get; set; } = "";
    public string Name { get; set; } = "";
    public string? ShortCode { get; set; }
    public string? Color { get; set; }
    public string? TextColor { get; set; }
    public string? Icon { get; set; }
    public int SortOrder { get; set; }
    public bool Active { get; set; } = true;
    public int Flags { get; set; }
    public string? Extra { get; set; }
    public int Version { get; set; }
    public bool Has(LookupFlags f) => (Flags & (int)f) != 0;
    public string Display => string.IsNullOrWhiteSpace(ShortCode) ? Name : ShortCode!;
    public override string ToString() => Name;
}

public class Staff
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string? FirstName { get; set; }
    public string? Title { get; set; }
    public string? ShortCode { get; set; }
    public string? Function { get; set; }
    public string? Color { get; set; }
    public int SortOrder { get; set; }
    public bool Active { get; set; } = true;
    public int Version { get; set; }
    public string Display => !string.IsNullOrWhiteSpace(ShortCode) ? ShortCode! : FullName;
    public string FullName => string.Join(" ", new[] { Title, FirstName, Name }.Where(s => !string.IsNullOrWhiteSpace(s)));
    public override string ToString() => Display;
}

/// <summary>Standard-Funktionsbezeichnungen der Klinik (Auswahlliste für Mitarbeiter und Benutzer; freie Eingabe bleibt möglich).</summary>
public static class StaffFunctions
{
    public static readonly string[] Standard =
    {
        "Chefarzt", "Chefärztin", "Kommissarischer Chefarzt", "Kommissarische Chefärztin",
        "Leitender Oberarzt", "Leitende Oberärztin", "Oberarzt", "Oberärztin", "Funktionsoberarzt", "Funktionsoberärztin",
        "Facharzt", "Fachärztin", "Assistenzarzt", "Assistenzärztin", "Arzt in Weiterbildung", "Ärztin in Weiterbildung",
        "MTR", "MTRA", "Leitende MTR", "Pflege", "Pflegefachkraft Angiographie", "Sekretariat", "Medizinphysik", "Studienassistenz",
    };

    /// <summary>Standardliste ergänzt um alle bereits verwendeten Bezeichnungen (Reihenfolge: Hierarchie, dann alphabetisch).</summary>
    public static List<string> With(IEnumerable<string?> used) =>
        Standard.Concat(used.Where(u => !string.IsNullOrWhiteSpace(u)).Select(u => u!.Trim()).Where(u => !Standard.Contains(u, StringComparer.OrdinalIgnoreCase)).OrderBy(u => u, StringComparer.CurrentCultureIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
}

public class Product
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public long? ManufacturerId { get; set; }
    public long? CategoryId { get; set; }
    public string? Model { get; set; }
    public string? Sizes { get; set; }
    public string? RefNo { get; set; }
    public string? Aliases { get; set; }
    public string? Coating { get; set; }
    public string? Composition { get; set; }
    public string? Generation { get; set; }
    public string? InnerDiameter { get; set; }
    public string? OuterDiameter { get; set; }
    public string? Properties { get; set; }
    public bool Favorite { get; set; }
    public bool Active { get; set; } = true;
    public string? Notes { get; set; }
    public int Version { get; set; }
    public override string ToString() => Name;
}

public class CustomField
{
    public long Id { get; set; }
    public string Module { get; set; } = "intervention";
    public long? ScopeId { get; set; }
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public string FieldType { get; set; } = "text"; // text,int,decimal,date,time,bool,choice,multichoice,range
    public string? Unit { get; set; }
    public string? Options { get; set; }
    public double? MinValue { get; set; }
    public double? MaxValue { get; set; }
    public bool Required { get; set; }
    public bool Visible { get; set; } = true;
    public bool InQuery { get; set; } = true;
    public bool InExport { get; set; } = true;
    public int SortOrder { get; set; }
    public bool Active { get; set; } = true;
    public int Version { get; set; }
    public string[] OptionList => (Options ?? "").Split(new[] { ';', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    public bool IsNumeric => FieldType is "int" or "decimal" or "range";
    public static readonly (string key, string label)[] Types =
    {
        ("text","Freitext"),("int","Ganzzahl"),("decimal","Dezimalzahl"),("date","Datum"),("time","Uhrzeit"),
        ("bool","Ja/Nein"),("choice","Einzelauswahl"),("multichoice","Mehrfachauswahl"),("range","Numerischer Wertebereich")
    };
}

public class WpTemplate
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public bool IsDefault { get; set; }
    public string? Notes { get; set; }
    public int Version { get; set; }
    public override string ToString() => Name + (IsDefault ? " (Standard)" : "");
}

public class WpRow
{
    public long Id { get; set; }
    public long ParentId { get; set; } // template_id bzw. week_id
    public int SortOrder { get; set; }
    public string? GroupLabel { get; set; }
    public string Label { get; set; } = "";
    public string? TimeText { get; set; }
    public string? Color { get; set; }
    public string? Icon { get; set; }
    public int? MinHeight { get; set; }
    public string? RowKey { get; set; }
    public int Version { get; set; }
}

public class WpCell
{
    public long Id { get; set; }
    public long RowId { get; set; }
    public int Day { get; set; }
    public string? Text { get; set; }
    public string Source { get; set; } = "manual";
    public int Version { get; set; }
    public string? ModifiedBy { get; set; }
    public string? ModifiedAt { get; set; }
}

public class WeekPlan
{
    public long Id { get; set; } // 0 = noch nicht angelegt (Vorschau aus Standardvorlage)
    public int IsoYear { get; set; }
    public int IsoWeek { get; set; }
    public string? TemplateName { get; set; }
    public string? Notes { get; set; }
    public List<WpRow> Rows { get; set; } = new();
    public List<WpCell> Cells { get; set; } = new();
    public bool Exists => Id > 0;
}

public class WpRecurring
{
    public long Id { get; set; }
    public string RowKey { get; set; } = "";
    public int Weekday { get; set; }
    public string Text { get; set; } = "";
    public int IntervalWeeks { get; set; } = 1;
    public string? StartDate { get; set; }
    public string? EndDate { get; set; }
    public bool Active { get; set; } = true;
    public int Version { get; set; }
}

public class Patient
{
    public long Id { get; set; }
    public string LastName { get; set; } = "";
    public string? FirstName { get; set; }
    public string? BirthDate { get; set; }
    public int? BirthYear { get; set; }
    public string? Sex { get; set; }
    public string? PatientNo { get; set; }
    public long? StationId { get; set; }
    public string? Diagnosis { get; set; }
    public string? Notes { get; set; }
    public int Version { get; set; }
    public string? CreatedAt { get; set; }
    public string? CreatedBy { get; set; }
    public int AppointmentCount { get; set; }
    public int InterventionCount { get; set; }
    public string? LastDate { get; set; }
    public string FullName => string.IsNullOrWhiteSpace(FirstName) ? LastName : $"{LastName}, {FirstName}";
    public string BirthDisplay => BirthDate is { Length: 10 } b ? $"{b[8..10]}.{b[5..7]}.{b[..4]}" : BirthYear?.ToString() ?? "";
    public override string ToString() => FullName + (BirthDisplay.Length > 0 ? $" ({BirthDisplay})" : "") + (PatientNo is { Length: > 0 } ? $" · PID {PatientNo}" : "");
}

public class Case
{
    public long Id { get; set; }
    public long PatientId { get; set; }
    public string? CaseNo { get; set; }
    public string? AdmissionDate { get; set; }
    public string? DischargeDate { get; set; }
    public long? StationId { get; set; }
    public string? Diagnosis { get; set; }
    public string? Notes { get; set; }
    public int Version { get; set; }
}

/// <summary>Termin bzw. Intervention inkl. aufgelöster Anzeigefelder.</summary>
public class Appointment
{
    public long Id { get; set; }
    public int Version { get; set; }
    public string Date { get; set; } = "";
    public string? Time { get; set; }
    public int? DurationPlanned { get; set; }
    public int? DurationActual { get; set; }
    public string? StartActual { get; set; }
    public string? EndActual { get; set; }
    public long? WorkareaId { get; set; }
    public long? PatientId { get; set; }
    public long? CaseId { get; set; }
    public string Kind { get; set; } = "exam";
    public string? ExamLabel { get; set; }
    public long? StationId { get; set; }
    public long? StatusId { get; set; }
    public int? Itn { get; set; }
    public long? UrgencyId { get; set; }
    public long? AnesthesiaPlannedId { get; set; }
    public long? AnesthesiaActualId { get; set; }
    public string? Diagnosis { get; set; }
    public string? Indication { get; set; }
    public long? ConsentStatusId { get; set; }
    public string? MaterialNeed { get; set; }
    public string? Specifics { get; set; }
    public long? ResponsibleStaffId { get; set; }
    public string? StaffText { get; set; }
    public string? Notes { get; set; }
    public string? CreatedBy { get; set; }
    public string? CreatedAt { get; set; }
    public string? ModifiedBy { get; set; }
    public string? ModifiedAt { get; set; }
    // Aufgelöste Felder (nur lesend)
    public string? LastName { get; set; }
    public string? FirstName { get; set; }
    public string? BirthDate { get; set; }
    public int? BirthYear { get; set; }
    public string? Sex { get; set; }
    public string? PatientNo { get; set; }
    public string? CaseNo { get; set; }
    public string? ProcedureText { get; set; }
    public string? ProcedureIds { get; set; }
    public string? ParticipantText { get; set; }
    public int MaterialCount { get; set; }
    public long? ConsentId { get; set; }

    public bool IsIntervention => Kind == "intervention";
    public string PatientName => string.IsNullOrWhiteSpace(LastName) ? "" : string.IsNullOrWhiteSpace(FirstName) ? LastName! : $"{LastName}, {FirstName}";
    public string PatientShort => string.IsNullOrWhiteSpace(LastName) ? "" :
        (string.IsNullOrWhiteSpace(FirstName) ? LastName! : $"{LastName}, {FirstName![0]}.") + (BirthShort.Length > 0 ? $" ({BirthShort})" : "");
    public string BirthShort => BirthDate is { Length: >= 4 } b ? b[..4] : BirthYear?.ToString() ?? "";
    public string BirthDisplay => BirthDate is { Length: 10 } b ? $"{b[8..10]}.{b[5..7]}.{b[..4]}" : BirthYear?.ToString() ?? "";
    public string Label => IsIntervention ? (ProcedureText ?? ExamLabel ?? "Intervention") : (ExamLabel ?? "");
    public DateOnly DateValue => DateOnly.ParseExact(Date, "yyyy-MM-dd");
    public int? StartMinutes => Time is { Length: >= 4 } t && TimeOnly.TryParse(t, out var x) ? x.Hour * 60 + x.Minute : null;
}

public class Procedure
{
    public long Id { get; set; }
    public long AppointmentId { get; set; }
    public long TypeId { get; set; }
    public string? TypeName { get; set; }
    public int SortOrder { get; set; }
}

public class Participant
{
    public long Id { get; set; }
    public long AppointmentId { get; set; }
    public long StaffId { get; set; }
    public long? RoleId { get; set; }
    public int SortOrder { get; set; }
    public int Version { get; set; }
}

public class Material
{
    public long Id { get; set; }
    public long AppointmentId { get; set; }
    public long? ProductId { get; set; }
    public string? ProductName { get; set; }
    public string? Manufacturer { get; set; }
    public string? Category { get; set; }
    public string? Model { get; set; }
    public double? Diameter { get; set; }
    public double? Length { get; set; }
    public double? InnerDiameter { get; set; }
    public double? OuterDiameter { get; set; }
    public string? SizeText { get; set; }
    public int Quantity { get; set; } = 1;
    public string? RefNo { get; set; }
    public string? LotNo { get; set; }
    public string? Udi { get; set; }
    public string? Coating { get; set; }
    public string? Composition { get; set; }
    public string? Generation { get; set; }
    public long? UsageStatusId { get; set; }
    public int? Implanted { get; set; }
    public string? Properties { get; set; }
    public string? Notes { get; set; }
    public int SortOrder { get; set; }
    public int Version { get; set; }
    // für Patientenübersicht
    public string? Date { get; set; }
}

public class Consent
{
    public long Id { get; set; }
    public int Version { get; set; }
    public string Date { get; set; } = "";
    public string? Time { get; set; }
    public long? PatientId { get; set; }
    public long? AppointmentId { get; set; }
    public long? StationId { get; set; }
    public string? PlannedIntervention { get; set; }
    public long? WorkareaId { get; set; }
    public long? StaffId { get; set; }
    public long? StatusId { get; set; }
    public long? CategoryId { get; set; }
    public string? Notes { get; set; }
    public string? LastName { get; set; }
    public string? FirstName { get; set; }
    public string? BirthDate { get; set; }
    public int? BirthYear { get; set; }
    public string? AppointmentDate { get; set; }
    public string? AppointmentTime { get; set; }
    public string PatientName => string.IsNullOrWhiteSpace(LastName) ? "" : string.IsNullOrWhiteSpace(FirstName) ? LastName! : $"{LastName}, {FirstName}";
    public string BirthShort => BirthDate is { Length: >= 4 } b ? b[..4] : BirthYear?.ToString() ?? "";
}

public class Duty
{
    public long Id { get; set; }
    public string Date { get; set; } = "";
    public long StaffId { get; set; }
    public long DutyTypeId { get; set; }
    public string? StartTime { get; set; }
    public string? EndTime { get; set; }
    public string? Notes { get; set; }
    public int Version { get; set; }
}

public class TaskItem
{
    public long Id { get; set; }
    public int Version { get; set; }
    public string Title { get; set; } = "";
    public string? Description { get; set; }
    public long? PriorityId { get; set; }
    public string? CreatedDate { get; set; }
    public string? DueDate { get; set; }
    public long? StatusId { get; set; }
    public string? FollowupDate { get; set; }
    public string? DoneDate { get; set; }
    public string? Recurrence { get; set; }
    public string? Notes { get; set; }
    public bool Archived { get; set; }
    public string? AssigneeIds { get; set; }
    public string? CreatedBy { get; set; }
    public long? SeriesId { get; set; }
}

public class SavedQuery
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public string? Owner { get; set; }
    public bool Shared { get; set; }
    public string Definition { get; set; } = "{}";
    public string? ModifiedAt { get; set; }
    public int Version { get; set; }
    public override string ToString() => Name;
}

public class ReportDef
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public long? QueryId { get; set; }
    public string? Config { get; set; }
    public string? Owner { get; set; }
    public bool Shared { get; set; }
    public int Version { get; set; }
}

public class UserAccount
{
    public long Id { get; set; }
    public string Username { get; set; } = "";
    public string? DisplayName { get; set; }
    public string? Position { get; set; }
    public long? StaffId { get; set; }
    public string Role { get; set; } = "lesen";
    public string? Permissions { get; set; }
    public bool WindowsLogin { get; set; }
    public bool Active { get; set; } = true;
    public bool MustChangePassword { get; set; }
    public string? LastLogin { get; set; }
    public int Version { get; set; }
}

public class AuditEntry
{
    public long Id { get; set; }
    public string Ts { get; set; } = "";
    public string? UserName { get; set; }
    public string Action { get; set; } = "";
    public string? Entity { get; set; }
    public long? EntityId { get; set; }
    public string? Field { get; set; }
    public string? OldValue { get; set; }
    public string? NewValue { get; set; }
    public string? Info { get; set; }
}

public class BackupInfo
{
    public string File { get; set; } = "";
    public string Ts { get; set; } = "";
    public long SizeBytes { get; set; }
    public bool Ok { get; set; }
    public string? Message { get; set; }
}

/// <summary>Komplettes Stammdatenpaket für den Client (wird bei Änderungen neu geladen).</summary>
public class MasterData
{
    public List<Lookup> Lookups { get; set; } = new();
    public List<Staff> Staff { get; set; } = new();
    public List<Product> Products { get; set; } = new();
    public List<CustomField> CustomFields { get; set; } = new();
    public List<WpTemplate> Templates { get; set; } = new();
    public Dictionary<string, string> Settings { get; set; } = new();
    public List<string> ExamSuggestions { get; set; } = new();

    public IEnumerable<Lookup> Of(string cat, bool includeInactive = false) =>
        Lookups.Where(l => l.Category == cat && (includeInactive || l.Active)).OrderBy(l => l.SortOrder).ThenBy(l => l.Name);
    public Lookup? L(long? id) => id is null ? null : Lookups.FirstOrDefault(l => l.Id == id);
    public Staff? S(long? id) => id is null ? null : Staff.FirstOrDefault(s => s.Id == id);
    public string Setting(string key, string def = "") => Settings.TryGetValue(key, out var v) && v != null ? v : def;
    public Lookup? FindByName(string cat, string? name) => string.IsNullOrWhiteSpace(name) ? null :
        Lookups.FirstOrDefault(l => l.Category == cat && (string.Equals(l.Name, name.Trim(), StringComparison.OrdinalIgnoreCase) || string.Equals(l.ShortCode, name.Trim(), StringComparison.OrdinalIgnoreCase)));
    public Staff? FindStaff(string? token)
    {
        if (string.IsNullOrWhiteSpace(token)) return null;
        var t = token.Trim();
        return Staff.FirstOrDefault(s => string.Equals(s.ShortCode, t, StringComparison.OrdinalIgnoreCase))
            ?? Staff.FirstOrDefault(s => string.Equals(s.Name, t, StringComparison.OrdinalIgnoreCase))
            ?? Staff.FirstOrDefault(s => string.Equals(s.FullName, t, StringComparison.OrdinalIgnoreCase))
            ?? Staff.FirstOrDefault(s => string.Equals((s.Title + " " + s.Name).Trim(), t, StringComparison.OrdinalIgnoreCase));
    }
}

public class SessionInfo
{
    public string Token { get; set; } = "";
    public long UserId { get; set; }
    public string Username { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string? Position { get; set; }
    public string Role { get; set; } = "";
    public List<string> Permissions { get; set; } = new();
    public bool MustChangePassword { get; set; }
    public long? StaffId { get; set; }
    public bool Can(string p) => Permissions.Contains(p) || Permissions.Contains(Perm.Admin);
}

public class ChangeInfo
{
    public long Seq { get; set; }
    public string? Entity { get; set; }
    public string? UserName { get; set; }
    public string Action { get; set; } = "";
}

public class Conflict
{
    public string Severity { get; set; } = "warn"; // warn|info
    public string Message { get; set; } = "";
    public long? AppointmentId { get; set; }
}

public class SystemStatus
{
    public string Mode { get; set; } = "local";
    public string DatabasePath { get; set; } = "";
    public int SchemaVersion { get; set; }
    public long DatabaseSize { get; set; }
    public Dictionary<string, long> Counts { get; set; } = new();
    public string ServerVersion { get; set; } = "";
    public string? IntegrityCheck { get; set; }
    public string? LastBackup { get; set; }
}

/// <summary>Berechtigungsschlüssel.</summary>
public static class Perm
{
    public const string View = "view";
    public const string PatientsView = "patients_view";
    public const string Plan = "plan";
    public const string Interventions = "interventions";
    public const string WeekplanEdit = "weekplan_edit";
    public const string DutyEdit = "duty_edit";
    public const string TasksEdit = "tasks_edit";
    public const string MasterData = "masterdata";
    public const string MaterialMasterData = "material_masterdata";
    public const string Analysis = "analysis";
    public const string AnalysisIdentifying = "analysis_identifying";
    public const string ExportAggregated = "export_aggregated";
    public const string ExportPseudonymized = "export_pseudonymized";
    public const string ExportIdentifying = "export_identifying";
    public const string AuditView = "audit_view";
    public const string Backup = "backup";
    public const string Admin = "admin";

    public static readonly (string key, string label)[] All =
    {
        (View, "Grundlegender Lesezugriff"),
        (PatientsView, "Patientenbezogene Planungsdaten einsehen"),
        (Plan, "Termine, Patienten, Aufklärungen planen/bearbeiten"),
        (Interventions, "Interventionen und Material dokumentieren"),
        (WeekplanEdit, "Wochenplan bearbeiten"),
        (DutyEdit, "Dienstplan bearbeiten"),
        (TasksEdit, "Aufgaben bearbeiten"),
        (MasterData, "Stammdaten/Vorlagen bearbeiten"),
        (MaterialMasterData, "Materialstammdaten bearbeiten"),
        (Analysis, "Auswertungen (aggregiert)"),
        (AnalysisIdentifying, "Identifizierende Daten in Auswertungen"),
        (ExportAggregated, "Aggregierte Exporte"),
        (ExportPseudonymized, "Pseudonymisierte Exporte"),
        (ExportIdentifying, "Personenbezogene Exporte"),
        (AuditView, "Änderungsprotokoll einsehen"),
        (Backup, "Datensicherung/Wiederherstellung"),
        (Admin, "Administration (alle Rechte)"),
    };

    public static readonly Dictionary<string, (string label, string[] perms)> Roles = new()
    {
        ["admin"] = ("Administrator", new[] { Admin }),
        ["arzt"] = ("Ärztlicher Benutzer", new[] { View, PatientsView, Plan, Interventions, WeekplanEdit, TasksEdit, Analysis, AnalysisIdentifying, ExportAggregated, ExportPseudonymized }),
        ["planung"] = ("Planungsberechtigter Benutzer", new[] { View, PatientsView, Plan, WeekplanEdit, DutyEdit, TasksEdit }),
        ["lesen"] = ("Nur lesender Zugriff", new[] { View, PatientsView }),
        ["auswertung"] = ("Auswertungsberechtigung", new[] { View, Analysis, ExportAggregated }),
        ["export"] = ("Exportberechtigung", new[] { View, PatientsView, Analysis, AnalysisIdentifying, ExportAggregated, ExportPseudonymized, ExportIdentifying }),
    };

    public static List<string> Resolve(string role, string? explicitPerms)
    {
        if (!string.IsNullOrWhiteSpace(explicitPerms))
            return explicitPerms.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        if (Roles.TryGetValue(role, out var r))
            return r.perms.Contains(Admin) ? All.Select(a => a.key).ToList() : r.perms.ToList();
        return new List<string> { View };
    }
}

public class NeosException : Exception
{
    public string Code { get; }
    public NeosException(string message, string code = "error") : base(message) { Code = code; }
}
