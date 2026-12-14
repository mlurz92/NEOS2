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

