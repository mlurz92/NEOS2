using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Dapper;
using NEOS.Core.Data;
using NEOS.Core.Models;
using NEOS.Core.Net;
using NEOS.Core.Query;
using NEOS.Core.Services;
using NEOS.Core.Sync;
using NEOS.Core.Util;
using Xunit;

namespace NEOS.Tests;

/// <summary>
/// Sicherheitsprüfungen (OWASP Top 10:2025) mit ausschließlich fiktiven Daten: Zugriffskontrolle, Authentifizierung,
/// Re-Identifizierung über Filter, Integritätsschutz des Datenbankschemas und Abweisung fremder Peer-Verbindungen.
/// </summary>
public class SecurityTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "neos_sec_" + Guid.NewGuid().ToString("N"));
    private readonly ServiceContext _ctx;
    private readonly string _adminPw;
    private readonly string _testPw;

    public SecurityTests()
    {
        _ctx = Bootstrap.Initialize(_dir, "local", demoData: false, testUsers: true);
        _adminPw = Seed.LastCredentials.First(x => x.user == "admin").password;
        _testPw = Seed.LastCredentials.First(x => x.user == "auswertung").password;
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    NeosService Admin()
    {
        var s = new NeosService(_ctx);
        s.Login("admin", _adminPw);
        s.ChangePassword(_adminPw, _adminPw + "-neu1");
        return s;
    }

    // ---------------------------------------------------------------- A07 Authentifizierung

    [Fact]
    public void MustChangePassword_BlocksAllActions_UntilChanged()
    {
        var s = new NeosService(_ctx);
        var session = s.Login("admin", _adminPw);
        Assert.True(session.MustChangePassword);
        Assert.Equal("auth", Assert.Throws<NeosException>(() => s.RunQuery(new QueryDefinition())).Code);
        Assert.Equal("auth", Assert.Throws<NeosException>(() => s.GetUsers()).Code);
        Assert.Throws<NeosException>(() => s.ChangePassword(_adminPw, _adminPw)); // Wiederverwendung abgelehnt
        s.ChangePassword(_adminPw, _adminPw + "-neu1");
        Assert.NotEmpty(s.GetUsers());
    }

    [Fact]
    public void LegacyHash_IsUpgraded_OnLogin()
    {
        var (h, salt, _) = LegacyHash("Alt-Passwort-1", 210_000);
        using (var c = _ctx.Db.Open())
            c.Execute("UPDATE users SET password_hash=@h, password_salt=@salt, password_iter=210000 WHERE username='lesen'", new { h, salt });
        new NeosService(_ctx).Login("lesen", "Alt-Passwort-1");
        using (var c = _ctx.Db.Open())
            Assert.Equal(PasswordHasher.Iterations, c.ExecuteScalar<long>("SELECT password_iter FROM users WHERE username='lesen'"));
        new NeosService(_ctx).Login("lesen", "Alt-Passwort-1"); // neuer Hash ist gültig
    }

    static (string, string, int) LegacyHash(string pw, int it)
    {
        var salt = System.Security.Cryptography.RandomNumberGenerator.GetBytes(16);
        var hash = System.Security.Cryptography.Rfc2898DeriveBytes.Pbkdf2(System.Text.Encoding.UTF8.GetBytes(pw), salt, it, System.Security.Cryptography.HashAlgorithmName.SHA256, 32);
        return (Convert.ToBase64String(hash), Convert.ToBase64String(salt), it);
    }

    [Fact]
    public void ManipulatedIterationCount_IsRejected()
    {
        Assert.False(PasswordHasher.Verify("x", Convert.ToBase64String(new byte[32]), Convert.ToBase64String(new byte[16]), 1));
        Assert.False(PasswordHasher.Verify("x", "kein-base64", "kein-base64", PasswordHasher.Iterations));
    }

    [Fact]
    public void FailedLogins_AreAudited_AndLockAccount()
    {
        var user = "unbekannt-" + Guid.NewGuid().ToString("N")[..8];
        for (int i = 0; i < 5; i++)
            Assert.Equal("auth", Assert.Throws<NeosException>(() => new NeosService(_ctx).Login(user, "falsch")).Code);
        var ex = Assert.Throws<NeosException>(() => new NeosService(_ctx).Login(user, "falsch"));
        Assert.Contains("gesperrt", ex.Message);
        using var c = _ctx.Db.Open();
        Assert.Equal(5, c.ExecuteScalar<long>("SELECT count(*) FROM audit_log WHERE action='login_failed' AND info LIKE @u", new { u = "%" + user + "%" }));
        Assert.Equal(1, c.ExecuteScalar<long>("SELECT count(*) FROM audit_log WHERE action='login_locked' AND info LIKE @u", new { u = "%" + user + "%" }));
    }

    // ---------------------------------------------------------------- A01 Zugriffskontrolle

    [Fact]
    public void History_OfPatientData_RequiresPatientPermission()
    {
        var admin = Admin();
        var pid = admin.Insert("patients", new() { ["last_name"] = "Fiktiv", ["first_name"] = "Test", ["sex"] = "w" });
        Assert.NotEmpty(admin.GetHistory("patients", pid));
        var a = new NeosService(_ctx);
        a.Login("auswertung", _testPw);
        Assert.Equal("forbidden", Assert.Throws<NeosException>(() => a.GetHistory("patients", pid)).Code);
        Assert.Equal("forbidden", Assert.Throws<NeosException>(() => a.GetHistory("users", 1)).Code);
    }

    [Fact]
    public void IdentifyingFilters_RequireIdentifyingPermission()
    {
        var a = new NeosService(_ctx);
        a.Login("auswertung", _testPw);
        a.RunQuery(new QueryDefinition()); // aggregierte Auswertung erlaubt
        Assert.Equal("forbidden", Assert.Throws<NeosException>(() => a.RunQuery(new QueryDefinition { PatientNo = "4711" })).Code);
        var adv = new QueryDefinition { Advanced = new ConditionGroup { Groups = { new ConditionGroup { Conditions = { new Condition { Field = "case_no", Op = "eq", Value = "1" } } } } } };
        Assert.Equal("forbidden", Assert.Throws<NeosException>(() => a.RunQuery(adv)).Code);
        Admin().RunQuery(new QueryDefinition { PatientNo = "4711" }); // mit Berechtigung zulässig
    }

    [Fact]
    public void Unprivileged_CannotWrite_Users_Or_Settings()
    {
        var a = new NeosService(_ctx);
        a.Login("auswertung", _testPw);
        Assert.Equal("forbidden", Assert.Throws<NeosException>(() => a.Patch("users", 1, new() { ["role"] = "admin" }, null)).Code);
        Assert.Equal("forbidden", Assert.Throws<NeosException>(() => a.SetSetting("windows_login", "1")).Code);
        Assert.Equal("forbidden", Assert.Throws<NeosException>(() => a.Insert("sqlite_master", new())).Code);
    }

    // ---------------------------------------------------------------- A08 Integrität

    [Fact]
    public void ForeignTriggers_AreRemoved_AuditProtectionRestored()
    {
        using (var c = _ctx.Db.Open())
        {
            c.Execute("DROP TRIGGER audit_no_delete");
            c.Execute("CREATE TRIGGER evil AFTER UPDATE ON users BEGIN UPDATE users SET role='admin'; END;");
            ReplSchema.Ensure(c);
            var triggers = c.Query<string>("SELECT name FROM sqlite_master WHERE type='trigger'").ToList();
            Assert.DoesNotContain("evil", triggers);
            Assert.Contains("audit_no_delete", triggers);
            Assert.Contains("audit_no_update", triggers);
            Assert.ThrowsAny<Exception>(() => c.Execute("DELETE FROM audit_log"));
        }
    }

    [Fact]
    public void Replication_IgnoresSqliteSystemTables()
    {
        using var c = _ctx.Db.Open();
        var r = ReplEngine.Apply(c, new[] { new ReplEntry { Origin = 999_999, Oseq = 1, Hlc = "0000000000000-0000-999999", Tbl = "sqlite_master", Pk = "1", Op = "d" } });
        Assert.Equal(0, r.Applied);
        Assert.True(c.ExecuteScalar<long>("SELECT count(*) FROM sqlite_master") > 0);
    }

    // ---------------------------------------------------------------- A06/A10 Peer-Protokoll

    [Fact]
    public async Task UnknownPeer_IsRejected_WithoutReadingRequests()
    {
        using var c0 = _ctx.Db.Open();
        PeerNode.CreateNetwork(c0);
        var port = 47_500 + Random.Shared.Next(0, 400);
        using var node = new PeerNode(_ctx, port, "TEST-NODE", _ => { });
        node.Start();
        var foreignDir = Path.Combine(_dir, "fremd"); Directory.CreateDirectory(foreignDir);
        var foreign = PeerNode.LoadOrCreateCert(foreignDir, "FREMD");
        using var tcp = new TcpClient();
        await tcp.ConnectAsync("127.0.0.1", port);
        using var ssl = new SslStream(tcp.GetStream(), false, (_, _, _, _) => true);
        await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
        {
            TargetHost = "localhost", EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
            ClientCertificates = new X509CertificateCollection { foreign }, LocalCertificateSelectionCallback = (_, _, _, _, _) => foreign,
        });
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        // Ohne eine Anfrage zu senden, antwortet der Server sofort mit der Abweisung und schließt die Verbindung
        var buf = await Frame.ReadAsync(ssl, cts.Token);
        Assert.NotNull(buf);
        Assert.Contains("nicht eingetragen", JsonSerializer.Deserialize<JsonElement>(buf!).GetProperty("Error").GetString());
        Assert.Null(await Frame.ReadAsync(ssl, cts.Token));
    }

    [Fact]
    public void DeviceKey_Roundtrip_And_LegacyMigration()
    {
        var f = Path.Combine(_dir, "geheim.key");
        SecretStore.Write(f, "Geraeteschluessel-123");
        Assert.Equal("Geraeteschluessel-123", SecretStore.Read(f));
        if (OperatingSystem.IsWindows()) Assert.StartsWith("dpapi:", File.ReadAllText(f)); // unter Windows nie im Klartext
        File.WriteAllText(f, "Alt-Klartext-1\n");                                        // Datei einer früheren Version
        Assert.Equal("Alt-Klartext-1", SecretStore.Read(f));
        if (OperatingSystem.IsWindows()) Assert.DoesNotContain("Alt-Klartext-1", File.ReadAllText(f)); // automatisch umgestellt
        Assert.Equal("Alt-Klartext-1", SecretStore.Read(f));
        // Gerätezertifikat bleibt nach der Umstellung ladbar und unverändert
        var dir = Path.Combine(_dir, "geraet"); Directory.CreateDirectory(dir);
        var fp1 = Certificates.Fingerprint(PeerNode.LoadOrCreateCert(dir, "PC-TEST"));
        var fp2 = Certificates.Fingerprint(PeerNode.LoadOrCreateCert(dir, "PC-TEST"));
        Assert.Equal(fp1, fp2);
    }

    [Fact]
    public void PeerPort_IsValidated()
    {
        Assert.Throws<ArgumentException>(() => PeerNode.ValidatePort(0));
        Assert.Throws<ArgumentException>(() => PeerNode.ValidatePort(70000));
        PeerNode.ValidatePort(47120);
    }

    [Fact]
    public void CsvExport_NeutralizesFormulas()
    {
        var f = Path.Combine(_dir, "t.csv");
        NEOS.Core.Export.Tabular.WriteCsv(f, new NEOS.Core.Export.Sheet { Headers = { "A" }, Rows = { new() { "=HYPERLINK(\"http://x\")" }, new() { "-5" } } });
        var lines = File.ReadAllLines(f);
        Assert.StartsWith("\"'=", lines[1]);
        Assert.Equal("-5", lines[2]);
    }
}
