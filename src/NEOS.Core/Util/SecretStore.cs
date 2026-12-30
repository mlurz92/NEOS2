using System.Security.Cryptography;
using System.Text;

namespace NEOS.Core.Util;

/// <summary>
/// Ablage lokaler Geheimnisse (Schlüsselpasswort des Gerätezertifikats). Unter Windows mit der Datenschutz-API (DPAPI,
/// Bereich „lokaler Computer“) verschlüsselt: Die Datei ist auf einem anderen Rechner – etwa aus einer Kopie des Datenordners –
/// nicht verwendbar. Bestehende Klartextdateien früherer Versionen werden beim ersten Lesen automatisch umgestellt.
/// Auf anderen Plattformen (nur Entwicklung/Tests) bleibt der Inhalt unverschlüsselt.
/// </summary>
public static class SecretStore
{
    private const string Prefix = "dpapi:";
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("NEOS-Geraeteschluessel-v1");

    public static void Write(string file, string secret)
    {
        if (OperatingSystem.IsWindows())
        {
            var enc = ProtectedData.Protect(Encoding.UTF8.GetBytes(secret), Entropy, DataProtectionScope.LocalMachine);
            File.WriteAllText(file, Prefix + Convert.ToBase64String(enc));
        }
        else File.WriteAllText(file, secret);
    }

    public static string Read(string file)
    {
        var raw = File.ReadAllText(file).Trim();
        if (raw.StartsWith(Prefix, StringComparison.Ordinal))
        {
            if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Geschützter Geräteschlüssel kann nur unter Windows gelesen werden.");
            try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(raw[Prefix.Length..]), Entropy, DataProtectionScope.LocalMachine)); }
            catch (CryptographicException ex)
            { throw new CryptographicException("Der Geräteschlüssel gehört zu einem anderen Rechner (Datenordner kopiert?). Zertifikatsdateien im Ordner „Data\\Zertifikat“ entfernen; NEOS erzeugt dann eine neue Geräteidentität, die auf den anderen Clients neu eingetragen werden muss.", ex); }
        }
        if (OperatingSystem.IsWindows()) { try { Write(file, raw); } catch { /* Umstellung beim nächsten Start erneut versuchen */ } }
        return raw;
    }
}
