using System.Text.Json;
using Avalonia.Threading;
using NEOS.Core.Models;
using NEOS.Core.Net;
using NEOS.Core.Sync;
using NEOS.Core.Services;

namespace NEOS.App.Shell;

/// <summary>Globaler Sitzungszustand des Clients: Dienstzugang, Stammdaten, Änderungsabgleich, Speicherstatus.</summary>
public static class AppState
{
    public static INeosService Svc { get; private set; } = null!;
    public static ServiceContext? LocalContext { get; private set; }
    public static NeosService? LocalService { get; private set; }
    public static SessionInfo Session { get; set; } = null!;
    public static MasterData Md { get; private set; } = new();

    public static event Action? MasterDataChanged;
    public static event Action<IReadOnlyList<ChangeInfo>>? DataChanged;
    public static event Action? ConnectionChanged;
    public static event Action? SaveStateChanged;

    public static bool Online { get; private set; } = true;
    public static string? OfflineReason { get; private set; }
    public static int PendingSaves;
    public static string? LastSaveError { get; private set; }
    public static DateTime? LastSaved { get; private set; }
    public static DateTime LastActivity { get; set; } = DateTime.Now;

    private static long _seq;
    private static DispatcherTimer? _poll;
    private static bool _polling;
    private static DateTime _lastBackupCheck = DateTime.Now.AddMinutes(-4);

    public static PeerNode? Peer { get; private set; }
    public static string? SnapshotInstalled { get; private set; }
    /// <summary>Startabgleich abgeschlossen (oder kein Netz eingerichtet / keine Gegenstelle erreichbar → gekennzeichneter Offline-Betrieb).</summary>
    public static bool StartSyncDone { get; private set; }
    public static string? StartSyncResult { get; private set; }
    public static event Action? PeerStatusChanged;

    /// <summary>Öffnet die lokale Datenbank (vorher ggf. heruntergeladene Beitrittskopie übernehmen) und startet die Peer-Synchronisation. Hintergrund-Thread.</summary>
    public static void Connect(AppConfig cfg)
    {
        var dir = AppConfig.DataDirectory;
        Directory.CreateDirectory(dir);
        // Schreibtest: portabler Betrieb erfordert einen beschreibbaren Programmordner
        var probe = Path.Combine(dir, ".schreibtest");
        try { File.WriteAllText(probe, "ok"); File.Delete(probe); }
        catch (Exception ex) { throw new NeosException($"Der Datenordner „{dir}“ ist nicht beschreibbar ({ex.GetType().Name}). Bitte NEOS in einen Ordner mit Schreibrechten entpacken (z. B. Eigene Dateien) oder den Installer verwenden.", "config"); }
        StopPeer();
        SnapshotInstalled = PeerNode.InstallPendingSnapshot(dir);
        var ctx = Bootstrap.Initialize(dir, "local", cfg.DemoDataOnFirstStart && SnapshotInstalled == null, cfg.TestUsersOnFirstStart && SnapshotInstalled == null);
        LocalContext = ctx;
        LocalService = new NeosService(ctx);
        Svc = LocalService;
        StartSyncDone = false; StartSyncResult = null;
        StartPeer(cfg);
    }

    /// <summary>Peer-Knoten starten, sofern dieser Client einem NEOS-Netz angehört.</summary>
    public static void StartPeer(AppConfig cfg)
    {
        if (LocalContext is null) return;
        StopPeer();
        string? net;
        using (var c = LocalContext.Db.Open()) net = PeerNode.NetworkId(c);
        if (!cfg.PeerEnabled || net == null) { StartSyncDone = true; StartSyncResult = null; return; }
        var node = new PeerNode(LocalContext, cfg.PeerPort, cfg.EffectivePeerName, m => ErrorLog.Info("Peer: " + m));
        node.Applied += tables => Dispatcher.UIThread.Post(() => { _ = PollOnce(); });
        node.StatusChanged += () => Dispatcher.UIThread.Post(() => PeerStatusChanged?.Invoke());
        node.Start();
        Peer = node;
        // Startabgleich: alle erreichbaren Clients, beidseitig (Gegenstellen werden angestoßen)
        _ = Task.Run(async () =>
        {
            try { StartSyncResult = await node.SyncAll(true); }
            catch (Exception ex) { StartSyncResult = "Startabgleich fehlgeschlagen: " + ex.Message; }
            StartSyncDone = true;
            Dispatcher.UIThread.Post(() => { PeerStatusChanged?.Invoke(); _ = PollOnce(); });
        });
    }

    public static void StopPeer()
    {
        try { Peer?.Dispose(); } catch { }
        Peer = null;
    }

    public static void AfterLogin(SessionInfo s)
    {
        Session = s;
        Md = Svc.GetMasterData();
        _seq = Svc.GetChangeSeq();
        Prefs.Load(s.Username);
        UI.Look.FontScale = double.TryParse(Md.Setting("font_scale", "1.0"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var fs) ? Math.Clamp(fs, 0.8, 1.5) : 1.0;
    }

    public static void StartPolling()
    {
        _poll?.Stop();
        var secs = int.TryParse(Md.Setting("poll_seconds", "3"), out var s) ? Math.Clamp(s, 1, 60) : 3;
        _poll = new DispatcherTimer { Interval = TimeSpan.FromSeconds(secs) };
        _poll.Tick += async (_, _) => await PollOnce();
        _poll.Start();
    }

    public static void StopPolling() { _poll?.Stop(); _poll = null; }

    /// <summary>Abgleich mit dem zentralen Datenbestand: lädt Änderungen anderer Benutzer nach.</summary>
    public static async Task PollOnce()
    {
        if (_polling || Session is null) return;
        _polling = true;
        try
        {
            var (seq, changes, md, err) = await Task.Run(() =>
            {
                try
                {
                    var cur = Svc.GetChangeSeq();
                    if (cur == _seq) return (cur, (List<ChangeInfo>?)null, (MasterData?)null, (Exception?)null);
                    var ch = Svc.GetChangesSince(_seq, 500);
                    MasterData? m = null;
                    if (ch.Any(c => c.Entity is "lookups" or "staff" or "products" or "custom_fields" or "wp_templates" or "wp_template_rows" or "settings" or "restore" or "users"))
                        m = Svc.GetMasterData();
                    return (cur, ch, m, (Exception?)null);
                }
                catch (Exception ex) { return (_seq, null, null, ex); }
            });
            if (err != null)
            {
                SetOnline(false, err is NeosException ne ? ne.Message : "Keine Verbindung zum Datenbestand.");
                if (err is NeosException { Code: "auth" }) MainWindow.Instance?.SessionExpired();
                return;
            }
            SetOnline(true, null);
            if (changes is null) return;
            _seq = seq;
            if (md != null) { Md = md; MasterDataChanged?.Invoke(); }
            if (changes.Count > 0) DataChanged?.Invoke(changes);
        }
        finally { _polling = false; }
        if (LocalContext != null && LocalService != null && DateTime.Now - _lastBackupCheck > TimeSpan.FromMinutes(5))
        {
            _lastBackupCheck = DateTime.Now;
            // Automatische lokale Sicherung (jeder Client sichert seine vollständige Kopie inkl. noch nicht replizierter Änderungen)
            _ = Task.Run(() => { try { BackupScheduler.RunIfDue(LocalContext, LocalService); } catch (Exception ex) { ErrorLog.Write("Automatische Sicherung", ex); } });
        }
    }

    public static void SetOnline(bool online, string? reason)
    {
        if (Online == online && OfflineReason == reason) return;
        Online = online; OfflineReason = reason;
        ConnectionChanged?.Invoke();
    }

    public static void ReloadMasterData()
    {
        _ = Task.Run(() => Svc.GetMasterData()).ContinueWith(t =>
        {
            if (t.IsCompletedSuccessfully) { Md = t.Result; MasterDataChanged?.Invoke(); }
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    internal static void SaveStarted() { PendingSaves++; SaveStateChanged?.Invoke(); }
    internal static void SaveFinished(bool ok, string? error)
    {
        PendingSaves = Math.Max(0, PendingSaves - 1);
        if (ok) { LastSaved = DateTime.Now; LastSaveError = null; }
        else LastSaveError = error;
        SaveStateChanged?.Invoke();
    }

    public static bool Can(string perm) => Session?.Can(perm) == true;
}

/// <summary>Benutzerbezogene Anzeigeeinstellungen (Spaltenbreiten, sichtbare Spalten, Filter) lokal im Datenordner.</summary>
public static class Prefs
{
    private static Dictionary<string, string> _d = new();
    private static string _file = "";
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static void Load(string user)
    {
        var dir = Path.Combine(AppConfig.DataDirectory, "Benutzereinstellungen");
        Directory.CreateDirectory(dir);
        _file = Path.Combine(dir, string.Concat(user.Where(char.IsLetterOrDigit)) + ".json");
        try { _d = File.Exists(_file) ? JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(_file)) ?? new() : new(); }
        catch { _d = new(); }
    }

    public static string? Get(string key) => _d.TryGetValue(key, out var v) ? v : null;
    public static IReadOnlyList<string> Keys => _d.Keys.ToList();
    public static int RemovePrefix(string prefix)
    {
        var keys = _d.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal)).ToList();
        foreach (var k in keys) _d.Remove(k);
        if (keys.Count > 0) Set("__touch", null);
        return keys.Count;
    }
    public static void Set(string key, string? value)
    {
        if (value is null) _d.Remove(key); else _d[key] = value;
        try { if (_file.Length > 0) File.WriteAllText(_file, JsonSerializer.Serialize(_d, Json)); } catch (Exception ex) { ErrorLog.Write("Benutzereinstellungen speichern", ex); }
    }
}
