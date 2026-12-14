using System.Data;
using Dapper;
using Microsoft.Data.Sqlite;
using NEOS.Core.Util;

namespace NEOS.Core.Data;

/// <summary>SQLite-Datenbankzugriff (WAL, Fremdschlüssel, Busy-Timeout) inkl. Schemamigration.</summary>
public sealed class Db
{
    public string Path { get; }
    private readonly string _cs;
    static Db()
    {
        DefaultTypeMap.MatchNamesWithUnderscores = true;
        SqlMapper.AddTypeHandler(new BoolHandler());
    }

    public Db(string path)
    {
        Path = System.IO.Path.GetFullPath(path);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        _cs = new SqliteConnectionStringBuilder
        {
            DataSource = Path,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Default,
            Pooling = true,
            DefaultTimeout = 30,
        }.ToString();
    }

    public SqliteConnection Open()
    {
        var c = new SqliteConnection(_cs);
        c.Open();
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "PRAGMA foreign_keys=ON; PRAGMA busy_timeout=10000; PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL;";
            cmd.ExecuteNonQuery();
        }
        RegisterFunctions(c);
        return c;
    }

    public static void RegisterFunctions(SqliteConnection c)
    {
        NEOS.Core.Sync.ReplState.Register(c);
        c.CreateFunction("neos_fold", (string? s) => Text.Fold(s), isDeterministic: true);
        c.CreateFunction("neos_age", (string? birthDate, long? birthYear, string? at) =>
        {
            var d = DateUtil.ParseDate(at);
            if (d is null) return (long?)null;
            var bd = DateUtil.ParseDate(birthDate);
            var a = DateUtil.AgeAt(bd, birthYear is null ? null : (int)birthYear, d.Value);
            return a is null ? null : (long?)a;
        }, isDeterministic: true);
        c.CreateFunction("neos_contains", (string? hay, string? needle) =>
            needle is null ? 0L : Text.Fold(hay).Contains(Text.Fold(needle), StringComparison.Ordinal) ? 1L : 0L, isDeterministic: true);
        c.CreateFunction("neos_word", (string? hay, string? needle) =>
        {
            if (string.IsNullOrEmpty(hay) || string.IsNullOrEmpty(needle)) return 0L;
            var rx = new System.Text.RegularExpressions.Regex(@"(?<![\p{L}\p{N}])" + System.Text.RegularExpressions.Regex.Escape(needle.Trim()) + @"(?![\p{L}\p{N}])",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
            return rx.IsMatch(hay) ? 1L : 0L;
        }, isDeterministic: true);
    }

    public int SchemaVersion()
    {
        using var c = Open();
        c.Execute("CREATE TABLE IF NOT EXISTS meta(key TEXT PRIMARY KEY, value TEXT)");
        var v = c.ExecuteScalar<string?>("SELECT value FROM meta WHERE key='schema_version'");
        return int.TryParse(v, out var i) ? i : 0;
    }

    /// <summary>Führt ausstehende Migrationen aus. Vor einer Migration bestehender Daten wird eine Sicherung angelegt.</summary>
    public (int from, int to) Migrate(Action<string>? backupBeforeMigration = null)
    {
        int from = SchemaVersion();
        if (from > Schema.CurrentVersion)
            throw new InvalidOperationException($"Die Datenbank (Schema {from}) ist neuer als dieses Programm (Schema {Schema.CurrentVersion}). Bitte aktuelle NEOS-Version verwenden.");
        if (from > 0 && from < Schema.CurrentVersion) backupBeforeMigration?.Invoke($"vor_migration_{from}_zu_{Schema.CurrentVersion}");
        for (int v = from; v < Schema.CurrentVersion; v++)
        {
            using var c = Open();
            using var tx = c.BeginTransaction();
            c.Execute(Schema.Migrations[v], transaction: tx);
            c.Execute("INSERT INTO meta(key,value) VALUES('schema_version',@v) ON CONFLICT(key) DO UPDATE SET value=excluded.value",
                new { v = (v + 1).ToString() }, tx);
            tx.Commit();
        }
        return (from, Schema.CurrentVersion);
    }

    /// <summary>Konsistente Online-Sicherung über die SQLite-Backup-API.</summary>
    public void BackupTo(string file)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(file))!);
        if (File.Exists(file)) throw new IOException("Sicherungsdatei existiert bereits: " + file);
        using var src = Open();
        using var dst = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = file, Pooling = false }.ToString());
        dst.Open();
        src.BackupDatabase(dst);
        dst.Close();
    }

    public static string VerifyFile(string file)
    {
        using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = file, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        c.Open();
        var r = c.ExecuteScalar<string>("PRAGMA integrity_check");
        var v = c.ExecuteScalar<string?>("SELECT value FROM meta WHERE key='schema_version'");
        var n = c.ExecuteScalar<long>("SELECT count(*) FROM appointments");
        return $"{r}; Schema {v}; {n} Termine";
    }

    private sealed class BoolHandler : SqlMapper.TypeHandler<bool>
    {
        public override bool Parse(object value) => value switch { long l => l != 0, int i => i != 0, bool b => b, string s => s == "1" || s.Equals("true", StringComparison.OrdinalIgnoreCase), _ => false };
        public override void SetValue(IDbDataParameter parameter, bool value) => parameter.Value = value ? 1 : 0;
    }
}
