using System.Collections.Concurrent;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Dapper;
using Microsoft.Data.Sqlite;
using NEOS.Core.Data;
using NEOS.Core.Net;
using NEOS.Core.Services;

namespace NEOS.Core.Sync;

public sealed class PeerInfo
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string Host { get; set; } = "";
    public int Port { get; set; }
    public string Fingerprint { get; set; } = "";
    public long? Node { get; set; }
    public bool Enabled { get; set; } = true;
    public string? LastOk { get; set; }
    public string? LastError { get; set; }
    public string? LastAttempt { get; set; }
    public long Received { get; set; }
    public string? AddedAt { get; set; }
    public string? AddedBy { get; set; }
    /// <summary>Höchste eigene Änderungsnummer, deren dauerhafte Übernahme dieser Client bestätigt hat (ACK).</summary>
    public long Acked { get; set; }
    public string? PeerVersion { get; set; }
    public string? DisabledAt { get; set; }
}

public sealed class SyncStatus
{
    public bool Enabled { get; set; }
    public string? Network { get; set; }
    public long Node { get; set; }
    public string Name { get; set; } = "";
    public int Port { get; set; }
    public string Fingerprint { get; set; } = "";
    public bool Listening { get; set; }
    public string? ListenError { get; set; }
    public long LogEntries { get; set; }
    public int Pending { get; set; }
    public int OpenConflicts { get; set; }
    public string? LastSync { get; set; }
    public bool Syncing { get; set; }
    /// <summary>Eigene Änderungen (Journal-Nr.), lokal dauerhaft gespeichert.</summary>
    public long LocalSeq { get; set; }
    /// <summary>Eigene Änderungen, die noch von keinem anderen Client bestätigt sind (nur lokal vorhanden).</summary>
    public long UnconfirmedAnywhere { get; set; }
    /// <summary>Eigene Änderungen, die noch nicht von allen eingetragenen Clients bestätigt sind.</summary>
    public long UnconfirmedAll { get; set; }
    public int Reachable { get; set; }
    public List<PeerInfo> Peers { get; set; } = new();
}

internal sealed class PeerMsg
{
    public string M { get; set; } = "";
    public string? Network { get; set; }
    public long Node { get; set; }
    public string? Name { get; set; }
    public int Version { get; set; } = 1;
    public Dictionary<long, long>? Vector { get; set; }
    public int Schema { get; set; }
    public string? AppVersion { get; set; }
    public List<ReplEntry>? Entries { get; set; }
    public bool More { get; set; }
    public string? Error { get; set; }
    public long Size { get; set; }
}

/// <summary>
/// Serverloser Abgleich: Jeder Client lauscht (TLS 1.2/1.3) auf einem Port und verbindet sich mit allen bei ihm eingetragenen Clients.
/// Beide Seiten weisen sich mit eigenem Zertifikat aus; akzeptiert werden ausschließlich Gegenstellen, deren Fingerabdruck lokal
/// eingetragen ist (gegenseitige Eintragung erforderlich). Es werden nur Replikationsprotokolleinträge bzw. – beim Beitritt –
/// eine vollständige Datenbankkopie übertragen, niemals an Dritte.
/// </summary>
public sealed class PeerNode : IDisposable
{
    public const int ProtocolVersion = 1;
    private readonly ServiceContext _ctx;
    private readonly X509Certificate2 _cert;
    private readonly Action<string> _log;
    private TcpListener? _listener;
    private readonly CancellationTokenSource _cts = new();
    private readonly SemaphoreSlim _syncGate = new(1, 1);
    private readonly ConcurrentDictionary<long, DateTime> _backoff = new();
    /// <summary>Höchstzahl gleichzeitig angenommener Verbindungen (Schutz vor Überlastung durch fremde Gegenstellen).</summary>
    private readonly SemaphoreSlim _inbound = new(32, 32);
    private volatile bool _kick;
    public int Port { get; }
    public string Name { get; }
    public string Fingerprint => Certificates.Fingerprint(_cert);
    public bool Listening { get; private set; }
    public string? ListenError { get; private set; }
    public string? LastSync { get; private set; }
    /// <summary>Wird nach Übernahme fremder Änderungen ausgelöst (Tabellen).</summary>
    public event Action<IReadOnlyCollection<string>>? Applied;

    public static PeerNode? Current { get; private set; }
    public static string AppVersion { get; set; } = typeof(PeerNode).Assembly.GetName().Version?.ToString(3) ?? "?";
    public bool Syncing { get; private set; }
    /// <summary>Statusänderung (Abgleich begonnen/beendet, Fehler).</summary>
    public event Action? StatusChanged;

    public PeerNode(ServiceContext ctx, int port, string name, Action<string> log)
    {
        _ctx = ctx; Port = port; Name = name; _log = log;
        _cert = LoadOrCreateCert(ctx.DataDir, name);
        Current = this;
    }

    /// <summary>Client-Zertifikat (RSA 3072, 10 Jahre, Server- und Client-Authentifizierung). Liegt nur im Datenordner dieses Clients.</summary>
    public static X509Certificate2 LoadOrCreateCert(string dataDir, string name)
    {
        var dir = Path.Combine(dataDir, "Zertifikat");
        Directory.CreateDirectory(dir);
        var pfx = Path.Combine(dir, "client.pfx");
        var keyFile = Path.Combine(dir, "client.key");
        if (File.Exists(pfx) && File.Exists(keyFile))
            return X509CertificateLoader.LoadPkcs12FromFile(pfx, NEOS.Core.Util.SecretStore.Read(keyFile), X509KeyStorageFlags.Exportable);
        using var rsa = RSA.Create(3072);
        var req = new CertificateRequest($"CN=NEOS-Client {name}", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, true));
        req.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new Oid("1.3.6.1.5.5.7.3.1"), new Oid("1.3.6.1.5.5.7.3.2") }, false));
        using var cert = req.CreateSelfSigned(DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now.AddYears(10));
        var pw = Convert.ToBase64String(RandomNumberGenerator.GetBytes(24));
        File.WriteAllBytes(pfx, cert.Export(X509ContentType.Pfx, pw));
        NEOS.Core.Util.SecretStore.Write(keyFile, pw);
        return X509CertificateLoader.LoadPkcs12FromFile(pfx, pw, X509KeyStorageFlags.Exportable);
    }

    // ------------------------------------------------------------ Netzwerk-Identität
    public static string? NetworkId(SqliteConnection c) => c.ExecuteScalar<string?>("SELECT value FROM meta WHERE key='repl_network'");

    /// <summary>Neues NEOS-Netz mit diesem Client als erstem Mitglied gründen (bestehender Datenbestand wird Ausgangsstand).</summary>
    public static string CreateNetwork(SqliteConnection c)
    {
        var id = NetworkId(c);
        if (id != null) return id;
        id = Guid.NewGuid().ToString("N");
        c.Execute("INSERT INTO meta(key,value) VALUES('repl_network',@id) ON CONFLICT(key) DO UPDATE SET value=excluded.value", new { id });
        return id;
    }

    public static List<PeerInfo> Peers(SqliteConnection c) =>
        c.Query<PeerInfo>("SELECT * FROM repl_peers ORDER BY name").ToList();

    public static long AddPeer(SqliteConnection c, PeerInfo p, string user)
    {
        var fp = NormalizeFp(p.Fingerprint);
        if (fp.Length != 64) throw new ArgumentException("Der Fingerabdruck muss aus 64 Hexadezimalzeichen bestehen (SHA-256).");
        p.Host = NormalizeHost(p.Host);
        ValidatePort(p.Port);
        if (c.ExecuteScalar<long>("SELECT count(*) FROM repl_peers WHERE fingerprint=@fp", new { fp }) > 0) throw new ArgumentException("Dieser Client ist bereits eingetragen.");
        return c.ExecuteScalar<long>(@"INSERT INTO repl_peers(name,host,port,fingerprint,enabled,added_at,added_by) VALUES(@n,@h,@p,@fp,1,datetime('now','localtime'),@u); SELECT last_insert_rowid();",
            new { n = string.IsNullOrWhiteSpace(p.Name) ? p.Host.Trim() : p.Name.Trim(), h = p.Host.Trim(), p = p.Port, fp, u = user });
    }

    /// <summary>
    /// PC-Name (NetBIOS/Kurzname, z. B. NR-ARZT-01), vollqualifizierter Name (nr-arzt-01.klinik.local) oder IPv4/IPv6-Adresse.
    /// Eingaben wie „\\NR-ARZT-01“, „http://nr-arzt-01/“ oder mit Leerzeichen werden bereinigt; Ungültiges wird abgewiesen.
    /// </summary>
    public static string NormalizeHost(string? host)
    {
        var h = (host ?? "").Trim();
        foreach (var pre in new[] { "https://", "http://", "\\\\", "//" })
            if (h.StartsWith(pre, StringComparison.OrdinalIgnoreCase)) h = h[pre.Length..];
        h = h.TrimEnd('/', '\\', '.').Trim();
        if (h.Length == 0) throw new ArgumentException("Bitte PC-Namen oder IP-Adresse angeben.");
        if (IPAddress.TryParse(h.Trim('[', ']'), out var ip)) return ip.ToString();
        if (h.Length > 253 || !System.Text.RegularExpressions.Regex.IsMatch(h, @"^[A-Za-z0-9](?:[A-Za-z0-9_\-]{0,62})(?:\.[A-Za-z0-9](?:[A-Za-z0-9_\-]{0,62}))*$"))
            throw new ArgumentException($"„{host}“ ist kein gültiger PC-Name. Erlaubt sind Buchstaben, Ziffern und Bindestrich, optional mit Domäne (z. B. NR-ARZT-01 oder nr-arzt-01.klinik.local).");
        return h.Contains('.') ? h.ToLowerInvariant() : h.ToUpperInvariant();
    }

    /// <summary>Löst einen PC-Namen im Kliniknetz auf (DNS bzw. Windows-Namensauflösung). IPv4 wird bevorzugt, Link-Local-IPv6 zuletzt versucht.</summary>
    public static async Task<IPAddress[]> Resolve(string host, CancellationToken ct = default)
    {
        if (IPAddress.TryParse(host.Trim('[', ']'), out var ip)) return new[] { ip };
        IPAddress[] all;
        try { all = await Dns.GetHostAddressesAsync(host, ct); }
        catch (SocketException ex) when (ex.SocketErrorCode is SocketError.HostNotFound or SocketError.NoData or SocketError.TryAgain)
        { throw new PeerAddressException($"PC-Name „{host}“ ist im Netzwerk nicht auflösbar (DNS). Schreibweise prüfen, Rechner eingeschaltet und im Kliniknetz? Ggf. vollqualifizierten Namen (z. B. {host.ToLowerInvariant()}.<domäne>) oder IP-Adresse verwenden.", ex); }
        var ordered = all.Where(a => !IPAddress.IsLoopback(a) || host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || host.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase))
            .OrderBy(a => a.AddressFamily == AddressFamily.InterNetwork ? 0 : a.IsIPv6LinkLocal ? 2 : 1).ToArray();
        if (ordered.Length == 0) throw new PeerAddressException($"PC-Name „{host}“ liefert keine verwendbare Adresse.");
        return ordered;
    }

    /// <summary>Verbindungsaufbau per PC-Name: alle aufgelösten Adressen nacheinander (je 5 s), IPv4 zuerst.</summary>
    internal static async Task<TcpClient> ConnectTcp(string host, int port, CancellationToken ct)
    {
        var addrs = await Resolve(host, ct);
        Exception? last = null;
        foreach (var a in addrs)
        {
            var tcp = new TcpClient(a.AddressFamily) { NoDelay = true };
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(5));
            try { await tcp.ConnectAsync(a, port, cts.Token); return tcp; }
            catch (Exception ex) when (ex is SocketException or OperationCanceledException && !ct.IsCancellationRequested) { last = ex; tcp.Dispose(); }
        }
        throw last is SocketException se ? se : new SocketException((int)SocketError.TimedOut);
    }

    /// <summary>Netzwerkidentität dieses Rechners für die Eintragung auf anderen Clients (PC-Name, vollqualifizierter Name, IPv4-Adressen).</summary>
    public static (string pc, string fqdn, string ips) LocalIdentity()
    {
        var pc = Environment.MachineName;
        string fqdn = pc, ips = "–";
        try
        {
            var dom = System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties().DomainName;
            if (!string.IsNullOrWhiteSpace(dom)) fqdn = $"{pc}.{dom}".ToLowerInvariant();
            ips = string.Join(", ", System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up && n.NetworkInterfaceType != System.Net.NetworkInformation.NetworkInterfaceType.Loopback)
                .SelectMany(n => n.GetIPProperties().UnicastAddresses).Select(u => u.Address)
                .Where(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a)).Select(a => a.ToString()).Distinct());
            if (ips.Length == 0) ips = "–";
        }
        catch { }
        return (pc, fqdn, ips);
    }

    public static void ValidatePort(int port)
    {
        if (port is < 1024 or > 65535) throw new ArgumentException("Der Port muss zwischen 1024 und 65535 liegen (Standard 47120).");
    }

    public static string NormalizeFp(string fp) => new string((fp ?? "").Where(Uri.IsHexDigit).ToArray()).ToUpperInvariant();

    public SyncStatus Status()
    {
        var st = StatusCore();
        using (var c = _ctx.Db.Open()) st.LocalSeq = c.ExecuteScalar<long?>("SELECT max(oseq) FROM repl_log WHERE origin=@n", new { n = ReplState.Node }) ?? 0;
        var en = st.Peers.Where(p => p.Enabled).ToList();
        st.UnconfirmedAnywhere = en.Count == 0 ? st.LocalSeq : Math.Max(0, st.LocalSeq - en.Max(p => p.Acked));
        st.UnconfirmedAll = en.Count == 0 ? st.LocalSeq : Math.Max(0, st.LocalSeq - en.Min(p => p.Acked));
        var limit = DateTime.Now.AddSeconds(-60).ToString("yyyy-MM-dd HH:mm:ss");
        st.Reachable = en.Count(p => p.LastOk != null && string.CompareOrdinal(p.LastOk, limit) >= 0 && p.LastError == null);
        return st;
    }

    private SyncStatus StatusCore()
    {
        using var c = _ctx.Db.Open();
        return new SyncStatus
        {
            Enabled = NetworkId(c) != null, Network = NetworkId(c), Node = ReplState.Node, Name = Name, Port = Port, Fingerprint = Fingerprint,
            Listening = Listening, ListenError = ListenError, LastSync = LastSync,
            LogEntries = c.ExecuteScalar<long>("SELECT count(*) FROM repl_log"),
            Pending = c.ExecuteScalar<int>("SELECT count(*) FROM repl_pending"),
            OpenConflicts = c.ExecuteScalar<int>("SELECT count(*) FROM sync_conflicts WHERE resolved=0"),
            Peers = Peers(c),
            Syncing = Syncing,
        };
    }

    // ------------------------------------------------------------ Start/Stopp
    public void Start()
    {
        try
        {
            try
            {
                _listener = new TcpListener(IPAddress.IPv6Any, Port);
                _listener.Server.DualMode = true;
                _listener.Start();
            }
            catch (System.Net.Sockets.SocketException)
            {
                _listener?.Stop();
                _listener = new TcpListener(IPAddress.Any, Port);
                _listener.Start();
            }
            Listening = true;
            _ = Task.Run(AcceptLoop);
        }
        catch (Exception ex)
        {
            Listening = false;
            ListenError = $"Port {Port} kann nicht geöffnet werden: {ex.Message}";
            _log(ListenError);
        }
        _ = Task.Run(SyncLoop);
    }

    /// <summary>Lokale Änderung: zeitnah abgleichen.</summary>
    public void Kick() => _kick = true;

    private async Task SyncLoop()
    {
        var last = DateTime.MinValue;
        while (!_cts.IsCancellationRequested)
        {
            try { await Task.Delay(1000, _cts.Token); } catch { break; }
            if (!_kick && DateTime.UtcNow - last < TimeSpan.FromSeconds(15)) continue;
            _kick = false;
            last = DateTime.UtcNow;
            try { await SyncAll(); } catch (Exception ex) { _log("Abgleich: " + ex.Message); }
        }
    }

    /// <summary>Mit allen eingetragenen Clients abgleichen (holen; Gegenstellen werden zum Holen angestoßen).</summary>
    public async Task<string> SyncAll(bool force = false)
    {
        if (!await _syncGate.WaitAsync(force ? 30000 : 0)) return "Abgleich läuft bereits.";
        try
        {
            List<PeerInfo> peers;
            string? net;
            using (var c = _ctx.Db.Open()) { peers = Peers(c).Where(p => p.Enabled).ToList(); net = NetworkId(c); }
            if (net == null || peers.Count == 0) return "Kein NEOS-Netz eingerichtet bzw. keine Clients eingetragen.";
            var msgs = new List<string>();
            Syncing = true; StatusChanged?.Invoke();
            _ctx.Gate.EnterWriteLock();
            try { using var c = _ctx.Db.Open(); if (c.ExecuteScalar<long>("SELECT count(*) FROM repl_pending") > 0) { var r = ReplEngine.RetryPending(c); if (r.Tables.Count > 0) Applied?.Invoke(r.Tables); } }
            finally { _ctx.Gate.ExitWriteLock(); }
            await Task.WhenAll(peers.Select(async p =>
            {
                if (!force && _backoff.TryGetValue(p.Id, out var until) && DateTime.UtcNow < until) return;
                var m = await SyncWith(p, net);
                lock (msgs) msgs.Add($"{p.Name}: {m}");
            }));
            LastSync = DateTime.Now.ToString("dd.MM.yyyy HH:mm:ss");
            return string.Join("\n", msgs);
        }
        finally { Syncing = false; _syncGate.Release(); StatusChanged?.Invoke(); }
    }

    private async Task<string> SyncWith(PeerInfo p, string net)
    {
        var started = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
        try
        {
            using var conn = await Connect(p.Host, p.Port, p.Fingerprint, _cts.Token);
            var hello = await conn.Call(new PeerMsg { M = "hello", Network = net, Node = ReplState.Node, Name = Name, Version = ProtocolVersion, Schema = Schema.CurrentVersion, AppVersion = AppVersion });
            if (hello.Error != null) throw new InvalidOperationException(hello.Error);
            if (hello.Network != net) throw new InvalidOperationException("Gegenstelle gehört zu einem anderen NEOS-Netz.");
            if (hello.Version != ProtocolVersion || hello.Schema != Schema.CurrentVersion)
                throw new InvalidOperationException($"Inkompatible Programmversion (Gegenstelle {hello.AppVersion ?? "?"}, Datenbankschema {hello.Schema}, hier {Schema.CurrentVersion}) – kein Abgleich bis zur Aktualisierung aller Clients.");
            var acked = hello.Vector != null && hello.Vector.TryGetValue(ReplState.Node, out var ak) ? ak : 0;
            int total = 0; var tables = new HashSet<string>();
            for (int round = 0; round < 1000; round++)
            {
                Dictionary<long, long> vec;
                using (var c = _ctx.Db.Open()) vec = ReplEngine.Vector(c);
                var resp = await conn.Call(new PeerMsg { M = "pull", Network = net, Node = ReplState.Node, Vector = vec });
                if (resp.Error != null) throw new InvalidOperationException(resp.Error);
                if (resp.Entries is { Count: > 0 } list)
                {
                    ReplEngine.ApplyResult r;
                    _ctx.Gate.EnterWriteLock();
                    try { using var c = _ctx.Db.Open(); r = ReplEngine.Apply(c, list); }
                    finally { _ctx.Gate.ExitWriteLock(); }
                    total += r.Applied;
                    foreach (var t in r.Tables) tables.Add(t);
                    if (r.Conflicts > 0) _log($"{p.Name}: {r.Conflicts} Konflikt(e) aufbewahrt");
                }
                if (!resp.More) break;
            }
            // Gegenstelle anstoßen, damit sie ihrerseits unsere Änderungen holt
            await conn.Call(new PeerMsg { M = "kick", Network = net, Node = ReplState.Node });
            using (var c = _ctx.Db.Open())
                c.Execute("UPDATE repl_peers SET last_ok=@t, last_attempt=@t, last_error=NULL, node=COALESCE(@node,node), received=received+@n, acked=max(acked,@acked), peer_version=@v WHERE id=@id",
                    new { t = started, node = hello.Node == 0 ? (long?)null : hello.Node, n = total, id = p.Id, acked, v = hello.AppVersion });
            _backoff.TryRemove(p.Id, out _);
            if (tables.Count > 0) Applied?.Invoke(tables);
            return total > 0 ? $"{total} Änderung(en) übernommen" : "aktuell";
        }
        catch (Exception ex)
        {
            var msg = ex switch
            {
                PeerAddressException pe => pe.Message,
                SocketException se => $"nicht erreichbar ({se.SocketErrorCode})",
                AuthenticationException => "Zertifikat/Fingerabdruck stimmt nicht oder dieser Client ist dort nicht eingetragen",
                IOException => "Verbindung abgebrochen (dieser Client ist dort evtl. nicht eingetragen)",
                OperationCanceledException => "Zeitüberschreitung",
                _ => ex.Message,
            };
            try { using var c = _ctx.Db.Open(); c.Execute("UPDATE repl_peers SET last_error=@e, last_attempt=@t WHERE id=@id", new { e = msg, t = started, id = p.Id }); } catch { }
            _backoff[p.Id] = DateTime.UtcNow.AddSeconds(30);
            return "FEHLER: " + msg;
        }
    }

    // ------------------------------------------------------------ Verbindung
    internal sealed class Conn : IDisposable
    {
        public TcpClient Tcp = null!;
        public SslStream Ssl = null!;
        public CancellationToken Ct;
        public async Task<PeerMsg> Call(PeerMsg m)
        {
            await Frame.WriteAsync(Ssl, JsonSerializer.SerializeToUtf8Bytes(m, Frame.Json), Ct);
            var buf = await Frame.ReadAsync(Ssl, Ct) ?? throw new IOException("Verbindung geschlossen");
            return JsonSerializer.Deserialize<PeerMsg>(buf, Frame.Json)!;
        }
        public void Dispose() { Ssl?.Dispose(); Tcp?.Dispose(); }
    }

    private async Task<Conn> Connect(string host, int port, string fingerprint, CancellationToken ct)
    {
        var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(120));
        var tcp = await ConnectTcp(host, port, ct);
        var want = NormalizeFp(fingerprint);
        var ssl = new SslStream(tcp.GetStream(), false, (_, cert, _, _) => cert != null && Certificates.Fingerprint(cert) == want);
        await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
        {
            TargetHost = host,
            EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
            ClientCertificates = new X509CertificateCollection { _cert },
            LocalCertificateSelectionCallback = (_, _, _, _, _) => _cert,
        }, cts.Token);
        return new Conn { Tcp = tcp, Ssl = ssl, Ct = cts.Token };
    }

    /// <summary>
    /// Prüft einen eingetragenen Client: Erreichbarkeit, Authentizität (Fingerabdruck), gegenseitige Eintragung (die Gegenstelle
    /// antwortet nur, wenn dieser Client dort eingetragen und freigegeben ist), Netzkennung sowie Programm-/Schemaversion.
    /// </summary>
    public async Task<string> Test(PeerInfo p)
    {
        string? net;
        using (var c = _ctx.Db.Open()) net = NetworkId(c);
        try
        {
            using var conn = await Connect(p.Host, p.Port, p.Fingerprint, _cts.Token);
            var hello = await conn.Call(new PeerMsg { M = "hello", Network = net, Node = ReplState.Node, Name = Name, Version = ProtocolVersion, Schema = Schema.CurrentVersion, AppVersion = AppVersion });
            if (hello.Error != null) return "Abgewiesen: " + hello.Error;
            if (hello.Network != net) return "Gegenstelle gehört zu einem anderen NEOS-Netz.";
            if (hello.Version != ProtocolVersion || hello.Schema != Schema.CurrentVersion) return $"Erreichbar, aber inkompatible Version (NEOS {hello.AppVersion}, Schema {hello.Schema}).";
            var ips = string.Join(", ", (await Resolve(p.Host)).Select(a => a.ToString()));
            return $"OK – {p.Host} → {ips}, Gerät authentifiziert, gegenseitig eingetragen, gleiches Netz, NEOS {hello.AppVersion} (Schema {hello.Schema}).";
        }
        catch (PeerAddressException ex) { return ex.Message; }
        catch (AuthenticationException) { return "Authentifizierung fehlgeschlagen: Fingerabdruck stimmt nicht oder dieser Client ist dort nicht eingetragen."; }
        catch (IOException) { return "Verbindung abgebrochen: dieser Client ist bei der Gegenstelle vermutlich nicht eingetragen oder gesperrt."; }
        catch (OperationCanceledException) { return "Zeitüberschreitung – Client nicht erreichbar (NEOS geschlossen, Firewall oder falsche Adresse)."; }
        catch (SocketException ex) { return $"Nicht erreichbar ({ex.SocketErrorCode}) – NEOS dort geöffnet? Firewall-Freigabe für Port {p.Port}?"; }
        catch (Exception ex) { return "Fehler: " + ex.Message; }
    }

    /// <summary>Fingerabdruck einer Gegenstelle ermitteln (zur Kontrolle beim Eintragen – Abgleich mit Anzeige am anderen Client!).</summary>
    public static async Task<string> Probe(string host, int port)
    {
        host = NormalizeHost(host);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        using var tcp = await ConnectTcp(host, port, cts.Token);
        string? fp = null;
        using var ssl = new SslStream(tcp.GetStream(), false, (_, cert, _, _) => { if (cert != null) fp = Certificates.Fingerprint(cert); return true; });
        try { await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = host, EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13 }, cts.Token); }
        catch when (fp != null) { }
        return fp ?? throw new IOException("Kein Zertifikat erhalten.");
    }

    private async Task AcceptLoop()
    {
        while (!_cts.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await _listener!.AcceptTcpClientAsync(_cts.Token); }
            catch (OperationCanceledException) { break; }
            catch (Exception ex) { _log("Annahmefehler: " + ex.Message); continue; }
            if (!_inbound.Wait(0)) { client.Dispose(); continue; } // überlastet: Verbindung sofort schließen
            _ = Task.Run(async () => { try { await Handle(client); } finally { _inbound.Release(); } });
        }
    }

    private async Task Handle(TcpClient client)
    {
        string? peerFp = null;
        try
        {
            client.NoDelay = true;
            // Zertifikat der Gegenstelle wird unten gegen die eingetragenen Fingerabdrücke geprüft (ohne Eintrag: keine Daten)
            using var ssl = new SslStream(client.GetStream(), false);
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
            cts.CancelAfter(TimeSpan.FromSeconds(20)); // TLS-Handshake muss zügig erfolgen
            await ssl.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
            {
                ServerCertificate = _cert,
                ClientCertificateRequired = true,
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                RemoteCertificateValidationCallback = (_, cert, _, _) => { if (cert != null) peerFp = Certificates.Fingerprint(cert); return true; },
            }, cts.Token);
            PeerInfo? peer;
            using (var c = _ctx.Db.Open()) peer = peerFp == null ? null : Peers(c).FirstOrDefault(p => p.Fingerprint == peerFp && p.Enabled);
            if (peer == null)
            {   // Nicht eingetragene oder gesperrte Gegenstelle: Hinweis senden und schließen, ohne eine Anfrage zu lesen
                await Send(ssl, new PeerMsg { Error = "Dieser Client ist bei der Gegenstelle nicht eingetragen (Fingerabdruck unbekannt)." }, cts.Token);
                _log($"Abgewiesen: unbekannter Client {client.Client.RemoteEndPoint} {(peerFp is { Length: >= 16 } f ? f[..16] : "ohne Zertifikat")}…");
                return;
            }
            cts.CancelAfter(TimeSpan.FromMinutes(10));
            while (!cts.IsCancellationRequested)
            {
                var buf = await Frame.ReadAsync(ssl, cts.Token);
                if (buf is null) break;
                var req = JsonSerializer.Deserialize<PeerMsg>(buf, Frame.Json) ?? throw new InvalidDataException("Leere Anfrage");
                string? net; using (var c = _ctx.Db.Open()) net = NetworkId(c);
                if (req.M != "snapshot" && req.Network != net) { await Send(ssl, new PeerMsg { Error = "Anderes NEOS-Netz." }, cts.Token); break; }
                switch (req.M)
                {
                    case "hello":
                        Dictionary<long, long> myVec; using (var c = _ctx.Db.Open()) myVec = ReplEngine.Vector(c);
                        await Send(ssl, new PeerMsg { M = "hello", Network = net, Node = ReplState.Node, Name = Name, Version = ProtocolVersion, Schema = Schema.CurrentVersion, AppVersion = AppVersion, Vector = myVec }, cts.Token);
                        if (req.Version != ProtocolVersion || req.Schema != Schema.CurrentVersion) return;
                        break;
                    case "pull":
                        (List<ReplEntry> list, bool more) r;
                        using (var c = _ctx.Db.Open()) r = ReplEngine.Missing(c, req.Vector ?? new(), 2000);
                        await Send(ssl, new PeerMsg { M = "entries", Entries = r.list, More = r.more }, cts.Token);
                        break;
                    case "kick":
                        Kick();
                        await Send(ssl, new PeerMsg { M = "ok" }, cts.Token);
                        break;
                    case "snapshot":
                        if (net == null) { await Send(ssl, new PeerMsg { Error = "Dieser Client gehört noch keinem NEOS-Netz an." }, cts.Token); break; }
                        await SendSnapshot(ssl, net, cts.Token);
                        _log($"Vollständige Datenkopie an {peer.Name} übertragen.");
                        return;
                    default:
                        await Send(ssl, new PeerMsg { Error = "Unbekannte Anfrage." }, cts.Token);
                        break;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or AuthenticationException or OperationCanceledException or SocketException) { }
        catch (Exception ex) { _log("Verbindungsfehler: " + ex.Message); }
        finally { client.Dispose(); }
    }

    private static Task Send(SslStream s, PeerMsg m, CancellationToken ct) => Frame.WriteAsync(s, JsonSerializer.SerializeToUtf8Bytes(m, Frame.Json), ct);

    private async Task SendSnapshot(SslStream ssl, string net, CancellationToken ct)
    {
        var tmp = Path.Combine(_ctx.DataDir, "Temp", $"snapshot_{Guid.NewGuid():N}.db");
        Directory.CreateDirectory(Path.GetDirectoryName(tmp)!);
        try
        {
            _ctx.Db.BackupTo(tmp);
            var size = new FileInfo(tmp).Length;
            await Send(ssl, new PeerMsg { M = "snapshot", Network = net, Node = ReplState.Node, Name = Name, Size = size }, ct);
            await using var fs = File.OpenRead(tmp);
            var buf = new byte[4 * 1024 * 1024];
            int n;
            while ((n = await fs.ReadAsync(buf, ct)) > 0) await Frame.WriteAsync(ssl, buf[..n], ct);
            await Frame.WriteAsync(ssl, Array.Empty<byte>(), ct);
        }
        finally { try { File.Delete(tmp); } catch { } }
    }

    /// <summary>
    /// Beitritt: vollständige Datenbankkopie von einem eingetragenen Client holen (dieser Client muss dort ebenfalls eingetragen sein).
    /// Liefert den Pfad der heruntergeladenen, geprüften Datenbank; das Ersetzen erfolgt beim nächsten Programmstart.
    /// </summary>
    public async Task<string> FetchSnapshot(string host, int port, string fingerprint, IProgress<double>? progress = null)
    {
        using var conn = await Connect(host, port, fingerprint, _cts.Token);
        await Frame.WriteAsync(conn.Ssl, JsonSerializer.SerializeToUtf8Bytes(new PeerMsg { M = "snapshot", Node = ReplState.Node, Name = Name }, Frame.Json), conn.Ct);
        var head = JsonSerializer.Deserialize<PeerMsg>(await Frame.ReadAsync(conn.Ssl, conn.Ct) ?? throw new IOException("Keine Antwort"), Frame.Json)!;
        if (head.Error != null) throw new InvalidOperationException(head.Error);
        var target = Path.Combine(_ctx.DataDir, "beitritt.db");
        if (File.Exists(target)) File.Delete(target);
        long got = 0;
        await using (var fs = File.Create(target))
        {
            while (true)
            {
                var chunk = await Frame.ReadAsync(conn.Ssl, conn.Ct) ?? throw new IOException("Übertragung abgebrochen");
                if (chunk.Length == 0) break;
                await fs.WriteAsync(chunk, conn.Ct);
                got += chunk.Length;
                if (head.Size > 0) progress?.Report(Math.Min(1, (double)got / head.Size));
            }
        }
        if (got != head.Size) throw new IOException($"Unvollständige Übertragung ({got} von {head.Size} Bytes).");
        var check = Db.VerifyFile(target);
        if (!check.StartsWith("ok", StringComparison.OrdinalIgnoreCase)) throw new IOException("Kopie fehlerhaft: " + check);
        // Gegenstelle als ersten Partner in die Kopie übernehmen
        var src = new SqliteConnectionStringBuilder { DataSource = target, Pooling = false }.ToString();
        using (var c = new SqliteConnection(src))
        {
            c.Open();
            if (c.ExecuteScalar<string?>("SELECT value FROM meta WHERE key='repl_network'") != head.Network) throw new IOException("Netzkennung der Kopie ungültig.");
            c.Execute("DELETE FROM repl_peers");
            c.Execute(@"INSERT INTO repl_peers(name,host,port,fingerprint,node,enabled,added_at,added_by) VALUES(@n,@h,@p,@fp,@node,1,datetime('now','localtime'),'Beitritt')",
                new { n = head.Name ?? host, h = host, p = port, fp = NormalizeFp(fingerprint), node = head.Node });
            c.Execute("DELETE FROM meta WHERE key='repl_node'"); // neue Knotennummer beim Start
            c.Execute("DELETE FROM repl_pending");
        }
        return target;
    }

    /// <summary>Beim Programmstart vor dem Öffnen der Datenbank: heruntergeladene Kopie übernehmen (alte Datenbank wird gesichert).</summary>
    public static string? InstallPendingSnapshot(string dataDir)
    {
        var target = Path.Combine(dataDir, "beitritt.db");
        if (!File.Exists(target)) return null;
        var db = Path.Combine(dataDir, "neos.db");
        var keep = Path.Combine(dataDir, "Backups", $"vor_beitritt_{DateTime.Now:yyyyMMdd_HHmmss}.db");
        Directory.CreateDirectory(Path.GetDirectoryName(keep)!);
        SqliteConnection.ClearAllPools();
        if (File.Exists(db)) File.Move(db, keep);
        foreach (var ext in new[] { "-wal", "-shm" }) if (File.Exists(db + ext)) File.Move(db + ext, keep + ext);
        File.Move(target, db);
        return keep;
    }

    public void Dispose()
    {
        _cts.Cancel();
        try { _listener?.Stop(); } catch { }
        if (Current == this) Current = null;
    }
}

/// <summary>PC-Name nicht auflösbar bzw. ungültige Adresse.</summary>
public sealed class PeerAddressException(string message, Exception? inner = null) : Exception(message, inner);
