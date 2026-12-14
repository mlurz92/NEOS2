using NEOS.Core.Models;
using NEOS.Core.Query;

namespace NEOS.Core.Services;

/// <summary>
/// Zentrale Fachschnittstelle. Im Einzelplatzbetrieb direkt gegen die lokale SQLite-Datenbank ausgeführt,
/// im Mehrbenutzerbetrieb transparent per TLS-verschlüsseltem RPC auf dem NEOS-Server.
/// Sämtliche Berechtigungsprüfungen erfolgen in der Implementierung (d. h. serverseitig).
/// Methodennamen sind eindeutig (keine Überladungen), da sie als RPC-Bezeichner dienen.
/// </summary>
public interface INeosService
{
    // ---- Sitzung ----
    SessionInfo Login(string username, string password);
    SessionInfo? LoginWindows(string windowsUser);
    void Logout();
    void ChangePassword(string oldPassword, string newPassword);
    SystemStatus GetSystemStatus();
    long GetChangeSeq();
    List<ChangeInfo> GetChangesSince(long seq, int max);

    // ---- Stammdaten & generische Bearbeitung ----
    MasterData GetMasterData();
    long Insert(string table, Dictionary<string, object?> values);
    void Patch(string table, long id, Dictionary<string, object?> changes, Dictionary<string, object?>? originals);
    void Delete(string table, long id);
    void Reorder(string table, List<long> ids);
    void SetSetting(string key, string? value);

    // ---- Termine / Interventionen ----
    List<Appointment> GetAppointments(string from, string to);
    Appointment? GetAppointment(long id);
    List<Appointment> GetInterventions(string from, string to);
    long CreateAppointment(Appointment a);
    void MoveAppointment(long id, string date, string? time, long? workareaId);
    long CopyAppointment(long id, string date, string? time, long? workareaId);
    void SetProcedures(long appointmentId, List<long> typeIds);
    void SetActivityText(long appointmentId, string? text);
    long? SetPatientByText(long appointmentId, string? nameText, bool renameExisting);
    void SetPatientLink(long appointmentId, long? patientId, string? reason);
    void SetPatientBirth(long appointmentId, string? birthText);
    void SetCaseNo(long appointmentId, string? caseNo);
    void SetStaffText(long appointmentId, string? text);
    List<Conflict> GetConflicts(string from, string to);
    List<Participant> GetParticipants(long appointmentId);
    List<Procedure> GetProcedures(long appointmentId);
    List<Material> GetMaterials(long appointmentId);
    long AddMaterialFromProduct(long appointmentId, long productId, string? sizeText, long? usageStatusId);
    int CopyMaterials(long fromAppointmentId, long toAppointmentId, bool asPlanned);
    Dictionary<long, string?> GetCustomValues(long entityId);
    void SetCustomValue(long fieldId, long entityId, string? value);
    List<AuditEntry> GetHistory(string entity, long id);

    // ---- Patienten ----
    List<Patient> SearchPatients(string? text, int max);
    Patient? GetPatient(long id);
    List<Patient> FindDuplicates(string lastName, string? firstName, string? birthDate, string? patientNo);
    long CreatePatient(Patient p, bool ignoreDuplicates);
    List<Case> GetCases(long patientId);
    List<Appointment> GetPatientAppointments(long patientId);
    List<Material> GetPatientMaterials(long patientId);
    void MergePatients(long keepId, long removeId, string reason);

    // ---- Aufklärungen ----
    List<Consent> GetConsents(string from, string to, bool onlyPending);
    long CreateConsent(Consent c);
    long CreateConsentForAppointment(long appointmentId);
    void SetConsentPatientByText(long consentId, string? nameText);

    // ---- Wochenplan ----
    WeekPlan GetWeek(int isoYear, int isoWeek);
    long EnsureWeek(int isoYear, int isoWeek, long? templateId);
    void SetWeekCells(long weekId, List<WpCell> cells, bool force);
    int CopyWeek(int srcYear, int srcWeek, int dstYear, int dstWeek, bool overwrite);
    List<WeekRef> ListWeeks();
    List<WpRow> GetTemplateRows(long templateId);
    long CopyTemplate(long templateId, string name);
    void SetDefaultTemplate(long templateId);
    List<WpRecurring> GetRecurring();
    DutyTransferResult TransferDutiesToWeek(long weekId, bool overwriteManual);
    void ReplaceWeekRows(long weekId, long templateId);

    // ---- Dienstplanung ----
    List<Duty> GetDuties(string from, string to);
    void SetDuties(string date, long staffId, List<long> dutyTypeIds);
    int CopyDuties(string srcFrom, string srcTo, string dstFrom, bool overwrite);

    // ---- Aufgaben ----
    List<TaskItem> GetTasks(bool includeArchived);
    long CreateTask(TaskItem t);
    void SetTaskAssignees(long taskId, List<long> staffIds);
    long? CompleteTask(long taskId);
    int ArchiveDoneTasks();

    // ---- Auswertungen ----
    QueryResult RunQuery(QueryDefinition q);
    ExportTable PrepareExport(QueryDefinition q, ExportOptions options);
    List<SavedQuery> GetSavedQueries();
    long SaveQuery(SavedQuery q);
    List<ReportDef> GetReports();
    long SaveReport(ReportDef r);
    void LogExport(string what, string info, bool personal);

    // ---- Administration ----
    List<UserAccount> GetUsers();
    long CreateUser(UserAccount u, string password);
    void SetUserPassword(long userId, string newPassword);
    List<AuditEntry> GetAudit(AuditFilter f);
    string VerifyAuditChain();
    BackupInfo CreateBackup(string? label);
    List<BackupInfo> ListBackups();
    string VerifyBackup(string file);
    void RestoreBackup(string file);
    string RunIntegrityCheck();
    // ---- Peer-Synchronisation ----
    List<NEOS.Core.Sync.ReplConflict> GetSyncConflicts(bool includeResolved);
    void ResolveSyncConflict(long conflictId, bool takeOther, string? note);
    void LogPeerChange(string action, string info);
}

public class WeekRef
{
    public long Id { get; set; }
    public int IsoYear { get; set; }
    public int IsoWeek { get; set; }
    public string? TemplateName { get; set; }
    public int FilledCells { get; set; }
    public string? ModifiedAt { get; set; }
    public override string ToString() => $"KW {IsoWeek:00} / {IsoYear}" + (FilledCells > 0 ? $"  ({FilledCells} Einträge)" : "");
}

public class DutyTransferResult
{
    public int Written { get; set; }
    public List<string> Skipped { get; set; } = new();
}

public class AuditFilter
{
    public string? From { get; set; }
    public string? To { get; set; }
    public string? User { get; set; }
    public string? Entity { get; set; }
    public string? Action { get; set; }
    public string? Text { get; set; }
    public int Max { get; set; } = 2000;
}
