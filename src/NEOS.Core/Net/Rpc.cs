using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using NEOS.Core.Models;
using NEOS.Core.Services;
using NEOS.Core.Util;

namespace NEOS.Core.Net;

/// <summary>Rahmenprotokoll: 4 Byte Länge (Big Endian) + UTF-8-JSON. Maximal 64 MiB je Nachricht.</summary>
internal static class Frame
{
    public const int MaxSize = 64 * 1024 * 1024;
    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = null,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
        IncludeFields = false,
    };

    public static async Task WriteAsync(Stream s, byte[] payload, CancellationToken ct)
    {
        var len = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(len, payload.Length);
        await s.WriteAsync(len, ct);
        await s.WriteAsync(payload, ct);
        await s.FlushAsync(ct);
    }

    public static async Task<byte[]?> ReadAsync(Stream s, CancellationToken ct)
    {
        var len = new byte[4];
        if (!await ReadExact(s, len, ct)) return null;
        var n = BinaryPrimitives.ReadInt32BigEndian(len);
        if (n < 0 || n > MaxSize) throw new InvalidDataException("Ungültige Nachrichtenlänge");
        var buf = new byte[n];
        if (!await ReadExact(s, buf, ct)) return null;
        return buf;
    }

    private static async Task<bool> ReadExact(Stream s, byte[] buf, CancellationToken ct)
    {
        int off = 0;
        while (off < buf.Length)
        {
            var r = await s.ReadAsync(buf.AsMemory(off), ct);
            if (r == 0) return false;
            off += r;
        }
        return true;
    }
}

internal sealed class RpcRequest
{
    public string? T { get; set; }
    public string M { get; set; } = "";
    public List<JsonElement> A { get; set; } = new();
}

internal sealed class RpcResponse
{
    public bool Ok { get; set; }
    public JsonElement? R { get; set; }
    public string? E { get; set; }
    public string? C { get; set; }
}

public static class Certificates
{
    /// <summary>Lädt bzw. erzeugt (einmalig) das selbstsignierte Serverzertifikat (RSA 3072, 10 Jahre).</summary>
    public static X509Certificate2 LoadOrCreate(string dataDir, string hostName)
    {
        var pfx = Path.Combine(dataDir, "server-zertifikat.pfx");
        var keyFile = Path.Combine(dataDir, "server-zertifikat.key");
        if (File.Exists(pfx) && File.Exists(keyFile))
            return X509CertificateLoader.LoadPkcs12FromFile(pfx, File.ReadAllText(keyFile).Trim(), X509KeyStorageFlags.Exportable);
        using var rsa = RSA.Create(3072);
        var req = new CertificateRequest($"CN=NEOS-Server {hostName}", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, true));
        req.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new Oid("1.3.6.1.5.5.7.3.1") }, false));
        var san = new SubjectAlternativeNameBuilder();
        san.AddDnsName(hostName); san.AddDnsName("localhost");
        req.CertificateExtensions.Add(san.Build());
        using var cert = req.CreateSelfSigned(DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now.AddYears(10));
        var pw = Convert.ToBase64String(RandomNumberGenerator.GetBytes(24));
        File.WriteAllBytes(pfx, cert.Export(X509ContentType.Pfx, pw));
        File.WriteAllText(keyFile, pw);
        return X509CertificateLoader.LoadPkcs12FromFile(pfx, pw, X509KeyStorageFlags.Exportable);
    }

    public static string Fingerprint(X509Certificate cert) =>
        Convert.ToHexString(SHA256.HashData(cert.GetRawCertData()));

    public static string Pretty(string fp) => string.Join(":", Enumerable.Range(0, fp.Length / 2).Select(i => fp.Substring(i * 2, 2)));
}

/// <summary>
/// NEOS-Server: hält die zentrale Datenbank, setzt Berechtigungen durch und führt automatische Sicherungen durch –
/// unabhängig davon, ob Clients geöffnet sind. Kommunikation ausschließlich TLS 1.2/1.3.
/// </summary>
public sealed class NeosServer : IDisposable
{
    private readonly ServiceContext _ctx;
    private readonly X509Certificate2 _cert;
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private readonly ConcurrentDictionary<string, (NeosService svc, DateTime last, string remote)> _sessions = new();
    private static readonly Dictionary<string, MethodInfo> Methods = typeof(INeosService).GetMethods().ToDictionary(m => m.Name);
    private readonly Action<string> _log;
    public int Port { get; }
    public string Fingerprint => Certificates.Fingerprint(_cert);
    public int SessionCount => _sessions.Count;

    public NeosServer(ServiceContext ctx, int port, X509Certificate2 cert, Action<string> log, IPAddress? bind = null)
    {
        _ctx = ctx; _cert = cert; Port = port; _log = log;
        _listener = new TcpListener(bind ?? IPAddress.Any, port);
    }

    public void Start()
    {
        _listener.Start();
        _ = Task.Run(AcceptLoop);
        _ = Task.Run(HousekeepingLoop);
        _log($"NEOS-Server lauscht auf Port {Port} (TLS). Zertifikat-Fingerabdruck SHA-256: {Certificates.Pretty(Fingerprint)}");
    }

    private async Task AcceptLoop()
    {
        while (!_cts.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await _listener.AcceptTcpClientAsync(_cts.Token); }
            catch (OperationCanceledException) { break; }
            catch (Exception ex) { _log("Accept-Fehler: " + ex.Message); continue; }
            _ = Task.Run(() => Handle(client));
        }
    }

    private async Task Handle(TcpClient client)
    {
        var remote = client.Client.RemoteEndPoint?.ToString() ?? "?";
        try
        {
            client.NoDelay = true;
            using var ssl = new SslStream(client.GetStream(), false);
            await ssl.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
            {
                ServerCertificate = _cert,
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                ClientCertificateRequired = false,
            }, _cts.Token);
            while (!_cts.IsCancellationRequested)
            {
                var buf = await Frame.ReadAsync(ssl, _cts.Token);
                if (buf is null) break;
                var resp = Dispatch(buf, remote);
                await Frame.WriteAsync(ssl, JsonSerializer.SerializeToUtf8Bytes(resp, Frame.Json), _cts.Token);
            }
        }
        catch (Exception ex) when (ex is IOException or AuthenticationException or OperationCanceledException or SocketException) { }
        catch (Exception ex) { _log($"Verbindungsfehler {remote}: {ex.GetType().Name}: {ex.Message}"); }
        finally { client.Dispose(); }
    }

    private RpcResponse Dispatch(byte[] buf, string remote)
    {
        RpcRequest? req;
        try { req = JsonSerializer.Deserialize<RpcRequest>(buf, Frame.Json); }
        catch { return new RpcResponse { Ok = false, E = "Ungültige Anfrage", C = "protocol" }; }
        if (req is null || !Methods.TryGetValue(req.M, out var mi)) return new RpcResponse { Ok = false, E = "Unbekannte Methode", C = "protocol" };
        try
        {
            NeosService svc;
            if (req.M is nameof(INeosService.Login))
                svc = new NeosService(_ctx);
            else if (req.M is nameof(INeosService.LoginWindows))
                return new RpcResponse { Ok = true, R = JsonSerializer.SerializeToElement<SessionInfo?>(null, Frame.Json) }; // nicht über Netzwerk vertrauenswürdig
            else
            {
                if (req.T is null || !_sessions.TryGetValue(req.T, out var s))
                    return new RpcResponse { Ok = false, E = "Sitzung abgelaufen. Bitte erneut anmelden.", C = "auth" };
                svc = s.svc;
                _sessions[req.T] = (s.svc, DateTime.UtcNow, s.remote);
            }
            var ps = mi.GetParameters();
            if (req.A.Count != ps.Length) return new RpcResponse { Ok = false, E = "Parameteranzahl ungültig", C = "protocol" };
            var args = new object?[ps.Length];
            for (int i = 0; i < ps.Length; i++) args[i] = req.A[i].Deserialize(ps[i].ParameterType, Frame.Json);
            object? result;
            try { result = mi.Invoke(svc, args); }
            catch (TargetInvocationException tie) when (tie.InnerException != null) { throw tie.InnerException; }
            if (req.M == nameof(INeosService.Login) && result is SessionInfo si)
            {
                _sessions[si.Token] = (svc, DateTime.UtcNow, remote);
                _log($"Anmeldung {si.Username} von {remote}");
            }
            if (req.M == nameof(INeosService.Logout) && req.T != null) _sessions.TryRemove(req.T, out _);
            return new RpcResponse { Ok = true, R = mi.ReturnType == typeof(void) ? null : JsonSerializer.SerializeToElement(result, mi.ReturnType, Frame.Json) };
        }
        catch (NeosException ne) { return new RpcResponse { Ok = false, E = ne.Message, C = ne.Code }; }
        catch (Exception ex)
        {
            _log($"Serverfehler in {req.M}: {ex.GetType().Name}: {ex.Message}");
            return new RpcResponse { Ok = false, E = "Interner Serverfehler (" + ex.GetType().Name + "). Details im Serverprotokoll.", C = "server" };
        }
    }

    private async Task HousekeepingLoop()
    {
        var svc = new NeosService(_ctx);
        DateTime lastBackupCheck = DateTime.MinValue;
        while (!_cts.IsCancellationRequested)
        {
            try { await Task.Delay(TimeSpan.FromSeconds(30), _cts.Token); } catch { break; }
            foreach (var kv in _sessions.Where(s => DateTime.UtcNow - s.Value.last > TimeSpan.FromHours(12)).ToList()) _sessions.TryRemove(kv.Key, out _);
            if (DateTime.Now - lastBackupCheck < TimeSpan.FromMinutes(1)) continue;
            lastBackupCheck = DateTime.Now;
            try
            {
                var r = BackupScheduler.RunIfDue(_ctx, svc);
                if (r != null) _log($"Automatische Sicherung: {(r.Ok ? "erfolgreich" : "FEHLGESCHLAGEN")} {r.File} {r.Message}");
            }
            catch (Exception ex) { _log("Fehler bei automatischer Sicherung: " + ex.Message); }
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        try { _listener.Stop(); } catch { }
    }
}

/// <summary>Zeitgesteuerte automatische Sicherung (Intervall bzw. täglicher Zeitpunkt laut Einstellungen).</summary>
public static class BackupScheduler
{
    public static BackupInfo? RunIfDue(ServiceContext ctx, NeosService svc)
    {
        using var c = ctx.Db.Open();
        string? S(string k) => Dapper.SqlMapper.ExecuteScalar<string?>(c, "SELECT value FROM settings WHERE key=@k", new { k });
        if (S("backup_auto") != "1") return null;
        var last = Dapper.SqlMapper.ExecuteScalar<string?>(c, "SELECT max(ts) FROM backup_log WHERE ok=1");
        var interval = double.TryParse(S("backup_interval_hours"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var h) && h >= 1 ? h : 24;
        var time = DateUtil.ParseTime(S("backup_time"));
        var lastDt = last is null ? DateTime.MinValue : DateTime.Parse(last, System.Globalization.CultureInfo.InvariantCulture);
        bool due = DateTime.Now - lastDt >= TimeSpan.FromHours(interval);
        if (due && time is { } t && interval >= 24)
        {
            // täglicher Zeitpunkt: erst nach Erreichen der Uhrzeit (oder wenn die letzte Sicherung > Intervall + 6 h zurückliegt)
            var todayAt = DateTime.Today + t.ToTimeSpan();
            due = DateTime.Now >= todayAt || DateTime.Now - lastDt >= TimeSpan.FromHours(interval + 6);
            if (lastDt >= todayAt) due = false;
        }
        c.Close();
        return due ? svc.BackupInternal("auto") : null;
    }
}

/// <summary>
/// Client-Seite: transparenter Proxy auf <see cref="INeosService"/>. Prüft das Serverzertifikat gegen den
/// gespeicherten SHA-256-Fingerabdruck (Zertifikat-Pinning). Bei Netzwerkunterbrechung wird einmal neu verbunden;
/// schlägt auch dies fehl, wird eine NeosException (Code „offline“) ausgelöst – nichts wird als gespeichert dargestellt.
/// </summary>
public class RemoteService : DispatchProxy
{
    private string _host = "";
    private int _port;
    private string? _pin;
    private string? _token;
    private TcpClient? _tcp;
    private SslStream? _ssl;
    private readonly SemaphoreSlim _lock = new(1, 1);
    public string? LastSeenFingerprint { get; private set; }
    public static TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(60);

    public static INeosService Create(string host, int port, string? pinnedFingerprint)
    {
        var p = Create<INeosService, RemoteService>();
        var r = (RemoteService)(object)p;
        r._host = host; r._port = port; r._pin = pinnedFingerprint?.Replace(":", "").ToUpperInvariant();
        return p;
    }

    public static RemoteService Of(INeosService s) => (RemoteService)(object)s;

    /// <summary>Verbindungstest ohne Pinning; liefert den Fingerabdruck zur Bestätigung durch Benutzer/IT.</summary>
    public static async Task<string> ProbeFingerprint(string host, int port)
    {
        using var tcp = new TcpClient();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        await tcp.ConnectAsync(host, port, cts.Token);
        string fp = "";
        using var ssl = new SslStream(tcp.GetStream(), false, (_, cert, _, _) => { fp = cert is null ? "" : Certificates.Fingerprint(cert); return true; });
        await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = host, EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13 }, cts.Token);
        return fp;
    }

    private async Task Connect(CancellationToken ct)
    {
        Close();
        var tcp = new TcpClient { NoDelay = true };
        await tcp.ConnectAsync(_host, _port, ct);
        var ssl = new SslStream(tcp.GetStream(), false, (_, cert, _, _) =>
        {
            if (cert is null) return false;
            var fp = Certificates.Fingerprint(cert);
            LastSeenFingerprint = fp;
            return _pin is not null && string.Equals(fp, _pin, StringComparison.OrdinalIgnoreCase);
        });
        try
        {
            await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = _host, EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13 }, ct);
        }
        catch (AuthenticationException)
        {
            tcp.Dispose();
            throw new NeosException("Das Serverzertifikat stimmt nicht mit dem hinterlegten Fingerabdruck überein. Verbindung aus Sicherheitsgründen abgelehnt – bitte Klinik-IT informieren.", "certificate");
        }
        _tcp = tcp; _ssl = ssl;
    }

    private void Close()
    {
        try { _ssl?.Dispose(); } catch { }
        try { _tcp?.Dispose(); } catch { }
        _ssl = null; _tcp = null;
    }

    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        if (method is null) return null;
        var req = new RpcRequest { T = _token, M = method.Name, A = (args ?? Array.Empty<object?>()).Select((a, i) => JsonSerializer.SerializeToElement(a, method.GetParameters()[i].ParameterType, Frame.Json)).ToList() };
        var payload = JsonSerializer.SerializeToUtf8Bytes(req, Frame.Json);
        RpcResponse resp = Exchange(payload, IsReadOnly(method.Name));
        if (!resp.Ok)
        {
            if (resp.C == "auth" && method.Name != nameof(INeosService.Login)) _token = null;
            throw new NeosException(resp.E ?? "Unbekannter Fehler", resp.C ?? "error");
        }
        object? result = method.ReturnType == typeof(void) || resp.R is null ? null : resp.R.Value.Deserialize(method.ReturnType, Frame.Json);
        if (result is SessionInfo si && method.Name is nameof(INeosService.Login)) _token = si.Token;
        if (method.Name == nameof(INeosService.Logout)) _token = null;
        return result;
    }

    private static bool IsReadOnly(string m) =>
        m.StartsWith("Get") || m.StartsWith("Search") || m.StartsWith("List") || m.StartsWith("Find") || m.StartsWith("Verify") || m == nameof(INeosService.RunQuery) || m == nameof(INeosService.RunIntegrityCheck);

    /// <summary>
    /// Lesende Aufrufe werden nach Verbindungsabbruch einmal wiederholt. Schreibende Aufrufe nur dann, wenn die Anfrage
    /// nachweislich nicht gesendet wurde (Fehler beim Verbindungsaufbau) – sonst wäre eine Doppelausführung möglich.
    /// </summary>
    private RpcResponse Exchange(byte[] payload, bool readOnly)
    {
        _lock.Wait();
        try
        {
            for (int attempt = 0; ; attempt++)
            {
                using var cts = new CancellationTokenSource(Timeout);
                bool sent = false;
                try
                {
                    if (_ssl is null) Connect(cts.Token).GetAwaiter().GetResult();
                    sent = true;
                    Frame.WriteAsync(_ssl!, payload, cts.Token).GetAwaiter().GetResult();
                    var buf = Frame.ReadAsync(_ssl!, cts.Token).GetAwaiter().GetResult() ?? throw new IOException("Verbindung vom Server geschlossen");
                    return JsonSerializer.Deserialize<RpcResponse>(buf, Frame.Json)!;
                }
                catch (NeosException) { Close(); throw; }
                catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException or InvalidOperationException)
                {
                    Close();
                    if (attempt >= 1 || (sent && !readOnly))
                        throw new NeosException(sent && !readOnly
                            ? $"Verbindung zum NEOS-Server {_host}:{_port} unterbrochen. Ob die letzte Änderung gespeichert wurde, ist unklar – die Ansicht wird neu geladen, bitte Eintrag prüfen. ({ex.Message})"
                            : $"Keine Verbindung zum NEOS-Server {_host}:{_port}. Änderungen wurden NICHT gespeichert. ({ex.Message})", sent && !readOnly ? "uncertain" : "offline");
                }
            }
        }
        finally { _lock.Release(); }
    }
}
