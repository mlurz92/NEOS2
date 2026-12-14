namespace NEOS.App;

/// <summary>Lokales Fehlerprotokoll (Data/Logs). Enthält technische Angaben, keine Patientendaten-Exporte.</summary>
public static class ErrorLog
{
    private static readonly object Lock = new();
    public static string Dir => Path.Combine(AppConfig.DataDirectory, "Logs");
    public static string FilePath => Path.Combine(Dir, $"neos_{DateTime.Now:yyyy-MM}.log");

    public static void Write(string context, Exception? ex)
    {
        try
        {
            lock (Lock)
            {
                Directory.CreateDirectory(Dir);
                File.AppendAllText(FilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{Environment.MachineName}] {context}: {ex?.GetType().Name}: {Scrub(ex?.Message)}{Environment.NewLine}{ex?.StackTrace}{Environment.NewLine}{(ex?.InnerException is { } ie ? "  -> " + ie.GetType().Name + ": " + Scrub(ie.Message) + Environment.NewLine : "")}");
            }
        }
        catch { /* Protokollierung darf die Anwendung nie beenden */ }
    }

    public static void Info(string msg)
    {
        try
        {
            lock (Lock)
            {
                Directory.CreateDirectory(Dir);
                File.AppendAllText(FilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{Environment.MachineName}] {msg}{Environment.NewLine}");
            }
        }
        catch { }
    }

    /// <summary>Entfernt Inhalte in Anführungszeichen (mögliche Feldwerte) aus Fehlermeldungen – Datenminimierung.</summary>
    public static string Scrub(string? s) => s is null ? "" : System.Text.RegularExpressions.Regex.Replace(s, "[„\"'][^“\"']{0,200}[“\"']", "„…“");

    public static string ReadRecent(int maxChars = 60000)
    {
        try
        {
            if (!Directory.Exists(Dir)) return "";
            var files = Directory.GetFiles(Dir, "neos_*.log").OrderByDescending(f => f).Take(2).Reverse();
            var all = string.Join(Environment.NewLine, files.Select(File.ReadAllText));
            return all.Length > maxChars ? all[^maxChars..] : all;
        }
        catch (Exception ex) { return "Fehlerprotokoll nicht lesbar: " + ex.Message; }
    }
}
