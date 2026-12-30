using System.Globalization;

namespace NEOS.App.UI;

/// <summary>Einheitliche deutschsprachige Anzeige technischer Werte (Zeitstempel, Protokollaktionen, Tabellennamen).</summary>
public static class Labels
{
    static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-DE");

    /// <summary>„2026-12-16 08:25:32“ bzw. ISO mit „T“ → „16.12.2026 08:25:32“ (ohne Sekunden bei <paramref name="seconds"/> = false).</summary>
    public static string Ts(string? iso, bool seconds = true)
    {
        if (string.IsNullOrWhiteSpace(iso)) return "";
        var s = iso.Trim().Replace('T', ' ');
        if (DateTime.TryParseExact(s.Length > 19 ? s[..19] : s, new[] { "yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd HH:mm", "yyyy-MM-dd" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
            return s.Length <= 10 ? d.ToString("dd.MM.yyyy", De) : d.ToString(seconds ? "dd.MM.yyyy HH:mm:ss" : "dd.MM.yyyy HH:mm", De);
        return iso;
    }

    public static string Action(string? a) => a switch
    {
        "insert" => "angelegt", "update" => "geändert", "delete" => "gelöscht", "move" => "verschoben", "copy" => "kopiert",
        "login" => "Anmeldung", "login_failed" => "Anmeldung fehlgeschlagen", "login_locked" => "Konto vorübergehend gesperrt", "logout" => "Abmeldung",
        "password_change" => "Passwort geändert", "password_reset" => "Passwort zurückgesetzt",
        "export" => "Export", "export_personal" => "Export (personenbezogen)", "backup" => "Sicherung", "restore" => "Wiederherstellung",
        "reassign" => "Neuzuordnung", "merge" => "Zusammenführung", "resolve" => "Konflikt gelöst", "seed" => "Erstbefüllung",
        "peer_add" => "Client eingetragen", "peer_update" => "Client geändert", "peer_remove" => "Client entfernt", "peer_network" => "Peer-Netz",
        null => "", _ => a,
    };

    public static readonly (string key, string label)[] Tables =
    {
        ("appointments", "Termine/Interventionen"), ("patients", "Patienten"), ("cases", "Behandlungsfälle"), ("consents", "Aufklärungen"),
        ("materials", "Material/Devices"), ("participants", "Beteiligte"), ("custom_values", "Zusatzfelder"),
        ("wp_weeks", "Wochenpläne (Wochen)"), ("wp_cells", "Wochenplan (Zellen)"), ("wp_templates", "Wochenplanvorlagen"),
        ("duties", "Dienste"), ("tasks", "Aufgaben"), ("lookups", "Stammdaten"), ("staff", "Mitarbeiter"), ("products", "Produkte/Devices"),
        ("users", "Benutzer"), ("settings", "Einstellungen"), ("peer", "Peer-Netz"), ("sync_conflicts", "Konflikte"),
        ("backup", "Datensicherung"), ("restore", "Wiederherstellung"), ("system", "System"), ("audit_log", "Änderungsprotokoll"),
    };

    public static string Table(string? t) => t == null ? "" : Tables.FirstOrDefault(x => x.key == t).label ?? t;
}
