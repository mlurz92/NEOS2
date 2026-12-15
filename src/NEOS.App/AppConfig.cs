using System.Text.Json;

namespace NEOS.App;

/// <summary>
/// Client-Konfiguration (NEOS.config.json neben NEOS.exe). Keine Zugangsdaten: Benutzername/Passwort werden nie gespeichert.
/// Jeder Client hält die vollständige Datenbank lokal im Ordner Data. Gehört er einem NEOS-Peer-Netz an (Einstellungen →
/// Datenbank und Peer-Synchronisation), gleicht er sich bei geöffneter Anwendung direkt mit den eingetragenen Clients ab.
/// Es gibt keinen zentralen Server und keinen Hintergrunddienst.
/// </summary>
public sealed class AppConfig
{
    /// <summary>Gerätespezifisch: TCP-Port für eingehende Peer-Verbindungen (Firewall-Freigabe durch Klinik-IT).</summary>
    public int PeerPort { get; set; } = 47120;
    /// <summary>Gerätespezifisch: Anzeigename dieses Clients im Peer-Netz (Standard: Rechnername).</summary>
    public string? PeerName { get; set; }
    /// <summary>Peer-Synchronisation in dieser Instanz zulassen (false = reiner Einzelplatz-/Testbetrieb).</summary>
    public bool PeerEnabled { get; set; } = true;
    public string DataDir { get; set; } = "Data";
    /// <summary>Nur Test-/Schulungsbestand: fiktive Patienten/Termine beim Erststart erzeugen. Produktivbetrieb: false.</summary>
    public bool DemoDataOnFirstStart { get; set; }
    /// <summary>Nur Test-/Schulungsbestand: fiktive Mitarbeiter und Testbenutzer anlegen. Produktivbetrieb: false.</summary>
    public bool TestUsersOnFirstStart { get; set; }
    /// <summary>Ersteinrichtung (Betriebsart) wurde auf diesem Gerät abgeschlossen.</summary>
    public bool SetupDone { get; set; }

    public string EffectivePeerName => string.IsNullOrWhiteSpace(PeerName) ? Environment.MachineName : PeerName!.Trim();
    public static string BaseDirectory => AppContext.BaseDirectory;
    public static string ConfigPath => Path.Combine(BaseDirectory, "NEOS.config.json");
    private static AppConfig? _current;
    public static AppConfig Current => _current ??= Load();
    public static string DataDirectory => Path.IsPathRooted(Current.DataDir) ? Current.DataDir : Path.Combine(BaseDirectory, Current.DataDir);

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };

    public static AppConfig Load()
    {
        try
        {
            if (File.Exists(ConfigPath)) return JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(ConfigPath), Json) ?? new AppConfig();
        }
        catch (Exception ex) { ErrorLog.Write("Konfiguration fehlerhaft – Standardwerte werden verwendet", ex); }
        return new AppConfig();
    }

    public void Save()
    {
        File.WriteAllText(ConfigPath, JsonSerializer.Serialize(this, Json));
        _current = this;
    }
}
