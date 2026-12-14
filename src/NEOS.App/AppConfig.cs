using System.Text.Json;

namespace NEOS.App;

/// <summary>
/// Client-Konfiguration (NEOS.config.json neben NEOS.exe). Keine Zugangsdaten: Benutzername/Passwort werden nie gespeichert.
/// Mode "local": Einzelplatz/Testbetrieb mit Datenbank im Ordner Data. Mode "server": zentraler NEOS-Server im Kliniknetz.
/// </summary>
public sealed class AppConfig
{
    public string Mode { get; set; } = "local";
    public string? ServerHost { get; set; }
    public int ServerPort { get; set; } = 47110;
    public string? ServerFingerprint { get; set; }
    public string DataDir { get; set; } = "Data";
    public bool DemoDataOnFirstStart { get; set; } = true;
    public bool TestUsersOnFirstStart { get; set; } = true;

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
