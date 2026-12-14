using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace NEOS.Core.Util;

public static class PasswordHasher
{
    public const int Iterations = 210_000;

    public static (string hash, string salt, int iterations) Hash(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var h = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, Iterations, HashAlgorithmName.SHA256, 32);
        return (Convert.ToBase64String(h), Convert.ToBase64String(salt), Iterations);
    }

    public static bool Verify(string password, string hash, string salt, int iterations)
    {
        if (string.IsNullOrEmpty(hash) || string.IsNullOrEmpty(salt)) return false;
        var h = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), Convert.FromBase64String(salt),
            iterations, HashAlgorithmName.SHA256, 32);
        return CryptographicOperations.FixedTimeEquals(h, Convert.FromBase64String(hash));
    }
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
