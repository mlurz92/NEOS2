using System.Net;
using System.Text.Json;
using NEOS.Core.Net;
using NEOS.Core.Services;

namespace NEOS.Server;

/// <summary>
/// NEOS-Server (portable Konsolenanwendung). Hält die zentrale Datenbank im Ordner „Data“ neben der EXE,
/// prüft sämtliche Berechtigungen serverseitig, protokolliert Änderungen und erstellt automatische Sicherungen.
/// Konfiguration: NEOS.Server.config.json (Port, Bind-Adresse, Datenpfad, Backupziel).
/// </summary>
public static class Program
{
    public sealed class Config
    {
        public int Port { get; set; } = 47110;
        public string Bind { get; set; } = "0.0.0.0";
        public string DataDir { get; set; } = "Data";
        public string? HostName { get; set; }
        public bool DemoData { get; set; }
        public bool TestUsers { get; set; }
    }

    private static readonly object LogLock = new();
    private static string _logDir = "";

    public static int Main(string[] args)
    {
        var baseDir = AppContext.BaseDirectory;
        var cfgPath = Path.Combine(baseDir, "NEOS.Server.config.json");
        var json = new JsonSerializerOptions { WriteIndented = true, PropertyNameCaseInsensitive = true };
        Config cfg;
        try
        {
            if (!File.Exists(cfgPath)) File.WriteAllText(cfgPath, JsonSerializer.Serialize(new Config(), json));
            cfg = JsonSerializer.Deserialize<Config>(File.ReadAllText(cfgPath), json) ?? new Config();
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("Konfigurationsdatei fehlerhaft: " + ex.Message);
            return 2;
        }
        if (args.Contains("--demo")) { cfg.DemoData = true; cfg.TestUsers = true; }
        var portArg = args.SkipWhile(a => a != "--port").Skip(1).FirstOrDefault();
        if (int.TryParse(portArg, out var p)) cfg.Port = p;

        var dataDir = Path.IsPathRooted(cfg.DataDir) ? cfg.DataDir : Path.Combine(baseDir, cfg.DataDir);
        Directory.CreateDirectory(dataDir);
        _logDir = Path.Combine(dataDir, "Logs");
        Directory.CreateDirectory(_logDir);

        Console.Title = "NEOS-Server";
        Log($"NEOS-Server {typeof(Program).Assembly.GetName().Version} startet – Datenverzeichnis: {dataDir}");
        using var mutex = new Mutex(true, "NEOS.Server." + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(dataDir.ToLowerInvariant())))[..16], out var first);
        if (!first)
        {
            Log("Für dieses Datenverzeichnis läuft bereits ein NEOS-Server. Abbruch.");
            return 3;
        }
        try
        {
            var ctx = Bootstrap.Initialize(dataDir, "server", cfg.DemoData, cfg.TestUsers);
            var cert = Certificates.LoadOrCreate(dataDir, cfg.HostName ?? Dns.GetHostName());
            using var server = new NeosServer(ctx, cfg.Port, cert, Log, IPAddress.Parse(cfg.Bind));
            server.Start();
            Log("Fingerabdruck für die Client-Einrichtung (in NEOS unter Einstellungen → Datenbank eintragen):");
            Log("  " + Certificates.Pretty(server.Fingerprint));
            var stop = new ManualResetEventSlim();
            Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Set(); };
            AppDomain.CurrentDomain.ProcessExit += (_, _) => stop.Set();
            Log("Server läuft. Beenden mit Strg+C.");
            stop.Wait();
            Log("Server wird beendet …");
            return 0;
        }
        catch (Exception ex)
        {
            Log("FEHLER: " + ex.Message);
            Log(ex.ToString());
            return 1;
        }
    }

    public static void Log(string msg)
    {
        var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {msg}";
        lock (LogLock)
        {
            Console.WriteLine(line);
            try { File.AppendAllText(Path.Combine(_logDir, $"server_{DateTime.Now:yyyy-MM}.log"), line + Environment.NewLine); } catch { }
        }
    }
}
