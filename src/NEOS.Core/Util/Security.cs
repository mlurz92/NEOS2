using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace NEOS.Core.Util;

public static class PasswordHasher
{
    /// <summary>PBKDF2-HMAC-SHA256 mit 600 000 Iterationen (OWASP Password Storage Cheat Sheet). Ältere Hashes werden bei der nächsten Anmeldung neu berechnet.</summary>
    public const int Iterations = 600_000;
    /// <summary>Zulässiger Bereich gespeicherter Iterationszahlen (Schutz vor manipulierten bzw. unsinnigen Werten).</summary>
    public const int MinIterations = 100_000, MaxIterations = 5_000_000;
    private static readonly byte[] DummySalt = RandomNumberGenerator.GetBytes(16);

    public static (string hash, string salt, int iterations) Hash(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var h = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, Iterations, HashAlgorithmName.SHA256, 32);
        return (Convert.ToBase64String(h), Convert.ToBase64String(salt), Iterations);
    }

    public static bool Verify(string password, string hash, string salt, int iterations)
    {
        if (string.IsNullOrEmpty(hash) || string.IsNullOrEmpty(salt) || iterations < MinIterations || iterations > MaxIterations) { Dummy(password); return false; }
        byte[] saltBytes, expected;
        try { saltBytes = Convert.FromBase64String(salt); expected = Convert.FromBase64String(hash); }
        catch (FormatException) { Dummy(password); return false; }
        var h = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), saltBytes, iterations, HashAlgorithmName.SHA256, 32);
        return CryptographicOperations.FixedTimeEquals(h, expected);
    }

    /// <summary>Gleicher Rechenaufwand wie eine echte Prüfung (unbekannter Benutzer): verhindert das Erkennen gültiger Benutzernamen über die Antwortzeit.</summary>
    public static void Dummy(string password) =>
        Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), DummySalt, Iterations, HashAlgorithmName.SHA256, 32);

    public static bool NeedsRehash(long? iterations) => (iterations ?? 0) < Iterations;
}

public static class Text
{
    /// <summary>Normalisiert für Suche: Kleinschreibung (kulturunabhängig), Umlaute bleiben erhalten, Bindestriche/Leerzeichen vereinheitlicht.</summary>
    public static string Fold(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var sb = new StringBuilder(s.Length);
        foreach (var ch in s)
        {
            var c = char.ToLowerInvariant(ch);
            sb.Append(c switch { '–' or '—' => '-', ' ' => ' ', _ => c });
        }
        return sb.ToString();
    }

    public static string Sha256Hex(string s) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s)));

    public static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    public static double? ParseNum(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        s = s.Trim().Replace(" ", "");
        if (double.TryParse(s.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) return d;
        return null;
    }

    public static string Num(double? d, int digits = 1) =>
        d is null || double.IsNaN(d.Value) ? "–" : d.Value.ToString("0." + new string('#', Math.Max(digits, 0)), DateUtil.De);
}
