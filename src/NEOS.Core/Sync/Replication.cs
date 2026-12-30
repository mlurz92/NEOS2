using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Dapper;
using Microsoft.Data.Sqlite;

namespace NEOS.Core.Sync;

/// <summary>
/// Prozessweiter Replikationszustand dieses Clients (Knotens): Knotennummer, Hybrid Logical Clock, ID- und Sequenzzähler.
///
/// Prinzip (serverlos, jeder Client hält die vollständige Datenbank):
/// • Jede Änderung an einer fachlichen Tabelle wird per SQLite-Trigger als Protokolleintrag (repl_log) mit Ursprungsknoten,
///   fortlaufender Ursprungssequenz und HLC-Zeitstempel erfasst – unabhängig davon, über welchen Programmpfad geschrieben wurde.
/// • Clients tauschen fehlende Protokolleinträge aus (Versionsvektor je Ursprungsknoten); Einträge werden weitergereicht,
///   so dass auch nicht direkt verbundene Clients konvergieren.
/// • Zusammenführung feldweise nach „letzte Änderung gewinnt“ (HLC); der unterlegene, abweichende Wert wird in repl_conflicts
///   aufbewahrt (kein Datenverlust) und kann in den Einstellungen geprüft und übernommen werden.
/// </summary>
public static class ReplState
{
    /// <summary>Größe eines Knoten-ID-Bereichs (2^40). Knoten 0 = Bestandsdaten vor Einrichtung der Replikation.</summary>
    public const long RangeSize = 1L << 40;
    public const long MaxNode = (1L << 20) - 1;

    private static readonly object Lock = new();
    private static long _node;
    private static long _idCounter;
    private static long _oseq;
    private static long _hlcMs, _hlcCt;
    private static readonly Dictionary<long, long> _detGuard = new();

    [ThreadStatic] private static bool _applying;
    [ThreadStatic] private static string? _lastHlc;

    public static long Node => _node;
    public static bool Initialized { get; private set; }

    /// <summary>Während der Übernahme fremder Änderungen keine eigenen Protokolleinträge erzeugen.</summary>
    public static bool Applying { get => _applying; set => _applying = value; }

    public static void Init(SqliteConnection c)
    {
        lock (Lock)
        {
            var nodeStr = c.ExecuteScalar<string?>("SELECT value FROM meta WHERE key='repl_node'");
            if (!long.TryParse(nodeStr, out var node) || node <= 0)
            {
                node = NewNodeNumber(c);
                c.Execute("INSERT INTO meta(key,value) VALUES('repl_node',@v) ON CONFLICT(key) DO UPDATE SET value=excluded.value", new { v = node.ToString(CultureInfo.InvariantCulture) });
            }
            _node = node;
            ReloadCounters(c);
            Initialized = true;
        }
    }

    /// <summary>Zufällige, im Netz noch nicht verwendete Knotennummer.</summary>
    public static long NewNodeNumber(SqliteConnection c)
    {
        var used = new HashSet<long>();
        try { foreach (var o in c.Query<long>("SELECT DISTINCT origin FROM repl_log")) used.Add(o); } catch { }
        try { foreach (var o in c.Query<long>("SELECT node FROM repl_peers WHERE node IS NOT NULL")) used.Add(o); } catch { }
        long n;
        do n = RandomNumberGenerator.GetInt32(1, (int)MaxNode); while (used.Contains(n));
        return n;
    }

    /// <summary>Setzt eine neue Knotennummer (nach Übernahme einer vollständigen Kopie eines anderen Clients).</summary>
    public static void SetNode(SqliteConnection c, long node)
    {
        lock (Lock)
        {
            c.Execute("INSERT INTO meta(key,value) VALUES('repl_node',@v) ON CONFLICT(key) DO UPDATE SET value=excluded.value", new { v = node.ToString(CultureInfo.InvariantCulture) });
            _node = node;
            ReloadCounters(c);
        }
    }

    private static void ReloadCounters(SqliteConnection c)
    {
        long lo = _node * RangeSize, hi = lo + RangeSize;
        long max = 0;
        foreach (var t in ReplSchema.IdTables(c))
        {
            var m = c.ExecuteScalar<long?>($"SELECT max(id) FROM \"{t}\" WHERE id >= @lo AND id < @hi", new { lo, hi });
            if (m is { } v && v - lo > max) max = v - lo;
        }
        // Auch IDs inzwischen gelöschter Datensätze dürfen nie erneut vergeben werden → Journal und Löschmarker einbeziehen
        foreach (var sql in new[] {
            "SELECT max(CAST(pk AS INTEGER)) FROM repl_log WHERE origin=@n AND CAST(pk AS INTEGER) >= @lo AND CAST(pk AS INTEGER) < @hi",
            "SELECT max(CAST(pk AS INTEGER)) FROM repl_tomb WHERE CAST(pk AS INTEGER) >= @lo AND CAST(pk AS INTEGER) < @hi",
            "SELECT CAST(value AS INTEGER) FROM meta WHERE key='repl_idmax'" })
        {
            var m = c.ExecuteScalar<long?>(sql, new { n = _node, lo, hi });
            if (m is { } v && v >= lo && v < hi && v - lo > max) max = v - lo;
        }
        _idCounter = max;
        _oseq = c.ExecuteScalar<long?>("SELECT max(oseq) FROM repl_log WHERE origin=@n", new { n = _node }) ?? 0;
        var last = c.ExecuteScalar<string?>("SELECT max(hlc) FROM repl_log");
        if (last != null) Observe(last);
    }

    public static long NewId()
    {
        lock (Lock)
        {
            if (!Initialized) throw new InvalidOperationException("Replikation nicht initialisiert.");
            _idCounter++;
            return _node * RangeSize + _idCounter;
        }
    }

    public static long NextOseq() { lock (Lock) return ++_oseq; }

    /// <summary>Deterministische ID (für natürlich eindeutige Datensätze, z. B. Wochenplanzelle Zeile/Tag) – auf allen Clients gleich.</summary>
    public static long DetId(params object?[] parts)
    {
        var s = string.Join("\u001f", parts.Select(p => p switch
        {
            null => "",
            double d => d.ToString("R", CultureInfo.InvariantCulture),
            IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
            _ => p.ToString(),
        }));
        var h = SHA256.HashData(Encoding.UTF8.GetBytes(s));
        var v = BitConverter.ToInt64(h, 0) & ((1L << 61) - 1);
        return (1L << 61) | v;
    }

    /// <summary>Hybrid Logical Clock: „MMMMMMMMMMMMMMM-CCCCC-NNNNNNN“ (lexikografisch = zeitlich sortierbar, Knoten als Gleichstandsauflösung).</summary>
    public static string NewHlc()
    {
        lock (Lock)
        {
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            if (now > _hlcMs) { _hlcMs = now; _hlcCt = 0; } else _hlcCt++;
            var s = Format(_hlcMs, _hlcCt, _node);
            _lastHlc = s;
            return s;
        }
    }

    public static string LastHlc => _lastHlc ?? NewHlc();

    public static string Format(long ms, long ct, long node) =>
        ms.ToString("D15", CultureInfo.InvariantCulture) + "-" + ct.ToString("D5", CultureInfo.InvariantCulture) + "-" + node.ToString("D7", CultureInfo.InvariantCulture);

    /// <summary>Uhr an empfangene Zeitstempel angleichen (Kausalität auch bei abweichenden Systemuhren).</summary>
    public static void Observe(string hlc)
    {
        if (hlc.Length < 21) return;
        if (!long.TryParse(hlc.AsSpan(0, 15), NumberStyles.None, CultureInfo.InvariantCulture, out var ms)) return;
        if (!long.TryParse(hlc.AsSpan(16, 5), NumberStyles.None, CultureInfo.InvariantCulture, out var ct)) return;
        lock (Lock)
        {
            // Zeitstempel weit in der Zukunft (falsche Uhr eines anderen Clients) begrenzen
            var cap = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + (long)TimeSpan.FromDays(1).TotalMilliseconds;
            if (ms > cap) return;
            if (ms > _hlcMs || (ms == _hlcMs && ct > _hlcCt)) { _hlcMs = ms; _hlcCt = ct; }
        }
    }

    /// <summary>SQL-Funktionen für Trigger und Einfügeoperationen registrieren.</summary>
    public static void Register(SqliteConnection c)
    {
        c.CreateFunction("neos_repl", () => Initialized && !_applying ? 1L : 0L);
        c.CreateFunction("neos_node", () => _node);
        c.CreateFunction("neos_oseq", () => NextOseq());
        c.CreateFunction("neos_hlc", () => NewHlc());
        c.CreateFunction("neos_lasthlc", () => LastHlc);
        c.CreateFunction("neos_newid", () => NewId());
        c.CreateFunction("neos_detid", (string a, object? b) => DetId(a, b), isDeterministic: true);
        c.CreateFunction("neos_detid", (string a, object? b, object? d) => DetId(a, b, d), isDeterministic: true);
        c.CreateFunction("neos_detid", (string a, object? b, object? d, object? e) => DetId(a, b, d, e), isDeterministic: true);
    }
}

/// <summary>Replikationstabellen und Änderungstrigger (werden bei jedem Start passend zum aktuellen Schema erzeugt).</summary>
public static class ReplSchema
{
    /// <summary>Nur lokal gehaltene Tabellen (nicht repliziert).</summary>
    public static readonly HashSet<string> LocalTables = new(StringComparer.OrdinalIgnoreCase)
    { "meta", "backup_log", "repl_log", "repl_field", "repl_tomb", "repl_conflicts", "repl_pending", "repl_peers", "sqlite_sequence", "login_attempts" };

    public const string Tables = """
        CREATE TABLE IF NOT EXISTS repl_log(
          lseq INTEGER PRIMARY KEY AUTOINCREMENT,
          origin INTEGER NOT NULL, oseq INTEGER NOT NULL, hlc TEXT NOT NULL,
          tbl TEXT NOT NULL, pk TEXT NOT NULL, op TEXT NOT NULL, cols TEXT, data TEXT,
          received_at TEXT, UNIQUE(origin, oseq));
        CREATE INDEX IF NOT EXISTS ix_repl_log_tbl ON repl_log(tbl, lseq);
        CREATE INDEX IF NOT EXISTS ix_repl_log_pk ON repl_log(tbl, pk);
        CREATE TABLE IF NOT EXISTS repl_field(tbl TEXT NOT NULL, pk TEXT NOT NULL, col TEXT NOT NULL, hlc TEXT NOT NULL, PRIMARY KEY(tbl, pk, col)) WITHOUT ROWID;
        CREATE TABLE IF NOT EXISTS repl_tomb(tbl TEXT NOT NULL, pk TEXT NOT NULL, hlc TEXT NOT NULL, PRIMARY KEY(tbl, pk)) WITHOUT ROWID;
        CREATE TABLE IF NOT EXISTS repl_conflicts(
          id INTEGER PRIMARY KEY AUTOINCREMENT, ts TEXT NOT NULL, tbl TEXT NOT NULL, pk TEXT NOT NULL, col TEXT,
          kept_value TEXT, other_value TEXT, kept_hlc TEXT, other_hlc TEXT, other_origin INTEGER, kind TEXT NOT NULL,
          resolved INTEGER NOT NULL DEFAULT 0, resolved_by TEXT, resolved_at TEXT);
        CREATE TABLE IF NOT EXISTS repl_pending(origin INTEGER NOT NULL, oseq INTEGER NOT NULL, entry TEXT NOT NULL, tries INTEGER NOT NULL DEFAULT 0, reason TEXT, PRIMARY KEY(origin, oseq));
        CREATE TABLE IF NOT EXISTS repl_peers(
          id INTEGER PRIMARY KEY AUTOINCREMENT, name TEXT NOT NULL, host TEXT NOT NULL, port INTEGER NOT NULL,
          fingerprint TEXT NOT NULL, node INTEGER, enabled INTEGER NOT NULL DEFAULT 1,
          last_ok TEXT, last_error TEXT, last_attempt TEXT, received INTEGER NOT NULL DEFAULT 0, added_at TEXT, added_by TEXT);
        """;

    public static IEnumerable<string> ReplicatedTables(SqliteConnection c) =>
        c.Query<string>("SELECT name FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%'").Where(t => !LocalTables.Contains(t)).ToList();

    public static IEnumerable<string> IdTables(SqliteConnection c) =>
        ReplicatedTables(c).Where(t => Columns(c, t).Any(x => x.name == "id" && x.pk == 1)).ToList();

    public static List<(string name, int pk)> Columns(SqliteConnection c, string table) =>
        c.Query<(long cid, string name, string type, long notnull, object? dflt, long pk)>($"PRAGMA table_info(\"{table}\")").Select(x => (x.name, (int)x.pk)).ToList();

    /// <summary>Primärschlüssel als Textausdruck für NEW/OLD.</summary>
    public static List<string> PkCols(SqliteConnection c, string table) =>
        Columns(c, table).Where(x => x.pk > 0).OrderBy(x => x.pk).Select(x => x.name).ToList();

    static string PkExpr(List<string> pk, string alias) =>
        pk.Count == 1 ? $"CAST({alias}.\"{pk[0]}\" AS TEXT)" : string.Join(" || '|' || ", pk.Select(p => $"CAST({alias}.\"{p}\" AS TEXT)"));

    /// <summary>Legt Replikationstabellen an und erzeugt die Änderungstrigger für alle fachlichen Tabellen neu.</summary>
    public static void Ensure(SqliteConnection c)
    {
        c.Execute(Tables);
        var peerCols = Columns(c, "repl_peers").Select(x => x.name).ToHashSet();
        if (!peerCols.Contains("acked")) c.Execute("ALTER TABLE repl_peers ADD COLUMN acked INTEGER NOT NULL DEFAULT 0");
        if (!peerCols.Contains("peer_version")) c.Execute("ALTER TABLE repl_peers ADD COLUMN peer_version TEXT");
        if (!peerCols.Contains("disabled_at")) c.Execute("ALTER TABLE repl_peers ADD COLUMN disabled_at TEXT");
        using var tx = c.BeginTransaction();
        // Integritätsschutz (z. B. nach Wiederherstellung oder Beitritt per Datenkopie): Es bleiben ausschließlich die von NEOS
        // selbst erzeugten Trigger bestehen. Alle Trigger werden entfernt; Schreibschutz des Änderungsprotokolls und
        // Replikationstrigger werden anschließend aus dem Programmcode neu angelegt.
        foreach (var name in c.Query<string>("SELECT name FROM sqlite_master WHERE type='trigger'", transaction: tx).ToList())
            c.Execute($"DROP TRIGGER \"{name.Replace("\"", "\"\"")}\"", transaction: tx);
        if (c.ExecuteScalar<long>("SELECT count(*) FROM sqlite_master WHERE type='table' AND name='audit_log'", transaction: tx) > 0)
            c.Execute(@"CREATE TRIGGER audit_no_update BEFORE UPDATE ON audit_log BEGIN SELECT RAISE(ABORT, 'Änderungsprotokoll ist schreibgeschützt'); END;
                        CREATE TRIGGER audit_no_delete BEFORE DELETE ON audit_log BEGIN SELECT RAISE(ABORT, 'Änderungsprotokoll ist schreibgeschützt'); END;", transaction: tx);
        foreach (var t in ReplicatedTables(c))
        {
            var cols = Columns(c, t).Select(x => x.name).ToList();
            var pk = PkCols(c, t);
            if (pk.Count == 0) continue;
            var obj = (string a) => "json_object(" + string.Join(",", cols.Select(x => $"'{x}',{a}.\"{x}\"")) + ")";
            var allCols = "'" + string.Join(",", cols) + "'";
            // Einfügen
            var sb = new StringBuilder();
            sb.Append($"CREATE TRIGGER \"repl_{t}_i\" AFTER INSERT ON \"{t}\" WHEN neos_repl()=1 BEGIN ");
            sb.Append($"INSERT INTO repl_log(origin,oseq,hlc,tbl,pk,op,cols,data,received_at) VALUES(neos_node(),neos_oseq(),neos_hlc(),'{t}',{PkExpr(pk, "NEW")},'u','*',{obj("NEW")},datetime('now','localtime')); ");
            sb.Append($"INSERT OR REPLACE INTO repl_field(tbl,pk,col,hlc) SELECT '{t}',{PkExpr(pk, "NEW")},value,neos_lasthlc() FROM json_each('[\"' || replace({allCols}, ',', '\",\"') || '\"]'); ");
            sb.Append($"DELETE FROM repl_tomb WHERE tbl='{t}' AND pk={PkExpr(pk, "NEW")}; END;");
            c.Execute(sb.ToString(), transaction: tx);
            // Ändern
            sb.Clear();
            var changed = string.Join(" OR ", cols.Select(x => $"NEW.\"{x}\" IS NOT OLD.\"{x}\""));
            var colList = "rtrim(" + string.Join(" || ", cols.Select(x => $"CASE WHEN NEW.\"{x}\" IS NOT OLD.\"{x}\" THEN '{x},' ELSE '' END")) + ", ',')";
            sb.Append($"CREATE TRIGGER \"repl_{t}_u\" AFTER UPDATE ON \"{t}\" WHEN neos_repl()=1 AND ({changed}) BEGIN ");
            sb.Append($"INSERT INTO repl_log(origin,oseq,hlc,tbl,pk,op,cols,data,received_at) VALUES(neos_node(),neos_oseq(),neos_hlc(),'{t}',{PkExpr(pk, "NEW")},'u',{colList},{obj("NEW")},datetime('now','localtime')); ");
            sb.Append($"INSERT OR REPLACE INTO repl_field(tbl,pk,col,hlc) SELECT '{t}',{PkExpr(pk, "NEW")},value,neos_lasthlc() FROM json_each('[\"' || replace({colList}, ',', '\",\"') || '\"]'); END;");
            c.Execute(sb.ToString(), transaction: tx);
            // Löschen
            sb.Clear();
            sb.Append($"CREATE TRIGGER \"repl_{t}_d\" AFTER DELETE ON \"{t}\" WHEN neos_repl()=1 BEGIN ");
            sb.Append($"INSERT INTO repl_log(origin,oseq,hlc,tbl,pk,op,cols,data,received_at) VALUES(neos_node(),neos_oseq(),neos_hlc(),'{t}',{PkExpr(pk, "OLD")},'d','',{obj("OLD")},datetime('now','localtime')); ");
            sb.Append($"INSERT OR REPLACE INTO repl_tomb(tbl,pk,hlc) VALUES('{t}',{PkExpr(pk, "OLD")},neos_lasthlc()); ");
            sb.Append($"DELETE FROM repl_field WHERE tbl='{t}' AND pk={PkExpr(pk, "OLD")}; END;");
            c.Execute(sb.ToString(), transaction: tx);
        }
        tx.Commit();
    }
}

/// <summary>Protokolleintrag für den Austausch zwischen Clients.</summary>
public sealed class ReplEntry
{
    public long Origin { get; set; }
    public long Oseq { get; set; }
    public string Hlc { get; set; } = "";
    public string Tbl { get; set; } = "";
    public string Pk { get; set; } = "";
    public string Op { get; set; } = "u";
    public string? Cols { get; set; }
    public string? Data { get; set; }
}

public sealed class ReplConflict
{
    public string? Resolution { get; set; }
    public long Id { get; set; }
    public string Ts { get; set; } = "";
    public string Tbl { get; set; } = "";
    public string Pk { get; set; } = "";
    public string? Col { get; set; }
    public string? KeptValue { get; set; }
    public string? OtherValue { get; set; }
    public string? KeptHlc { get; set; }
    public string? OtherHlc { get; set; }
    public long? OtherOrigin { get; set; }
    public string Kind { get; set; } = "";
    public bool Resolved { get; set; }
    public string? ResolvedBy { get; set; }
    public string? ResolvedAt { get; set; }
}

/// <summary>Austausch und Zusammenführung von Protokolleinträgen.</summary>
public static class ReplEngine
{
    /// <summary>Versionsvektor: höchste bekannte Ursprungssequenz je Knoten (inkl. zurückgestellter Einträge).</summary>
    public static Dictionary<long, long> Vector(SqliteConnection c)
    {
        var v = c.Query<(long o, long s)>("SELECT origin, max(oseq) FROM repl_log GROUP BY origin").ToDictionary(x => x.o, x => x.s);
        foreach (var (o, s) in c.Query<(long o, long s)>("SELECT origin, max(oseq) FROM repl_pending GROUP BY origin"))
            if (!v.TryGetValue(o, out var cur) || s > cur) v[o] = s;
        return v;
    }

    /// <summary>Einträge, die der Gegenstelle laut ihrem Vektor fehlen (in Ursprungsreihenfolge, begrenzt).</summary>
    public static (List<ReplEntry> entries, bool more) Missing(SqliteConnection c, Dictionary<long, long> remote, int max)
    {
        var list = new List<ReplEntry>();
        bool more = false;
        foreach (var origin in c.Query<long>("SELECT origin FROM repl_log UNION SELECT origin FROM repl_pending ORDER BY 1"))
        {
            var after = remote.TryGetValue(origin, out var s) ? s : 0;
            var rest = max - list.Count;
            if (rest <= 0) { more = true; break; }
            var part = c.Query<ReplEntry>("SELECT origin, oseq, hlc, tbl, pk, op, cols, data FROM repl_log WHERE origin=@origin AND oseq>@after ORDER BY oseq LIMIT @n",
                new { origin, after, n = rest + 1 }).ToList();
            // Zurückgestellte (hier noch nicht anwendbare) Einträge ebenfalls weitergeben → lückenloser Versionsvektor beim Empfänger
            var pend = c.Query<string>("SELECT entry FROM repl_pending WHERE origin=@origin AND oseq>@after ORDER BY oseq LIMIT @n", new { origin, after, n = rest + 1 })
                .Select(j => JsonSerializer.Deserialize<ReplEntry>(j)!).ToList();
            if (pend.Count > 0) part = part.Concat(pend).OrderBy(x => x.Oseq).Take(rest + 1).ToList();
            if (part.Count > rest) { more = true; part.RemoveAt(part.Count - 1); }
            list.AddRange(part);
        }
        return (list, more);
    }

    public sealed class ApplyResult
    {
        public int Applied, Skipped, Conflicts, Pending;
        public HashSet<string> Tables = new();
    }

    /// <summary>Übernimmt Einträge anderer Clients in einer Transaktion; nicht anwendbare (z. B. Elterndatensatz fehlt) werden zurückgestellt.</summary>
    public static ApplyResult Apply(SqliteConnection c, IEnumerable<ReplEntry> entries)
    {
        var res = new ApplyResult();
        var prev = ReplState.Applying;
        ReplState.Applying = true;
        try
        {
            using var tx = c.BeginTransaction(deferred: false);
            var schema = new Dictionary<string, (HashSet<string> cols, List<string> pk)>();
            foreach (var e in entries)
            {
                if (e.Origin == ReplState.Node) { res.Skipped++; continue; }
                if (c.ExecuteScalar<long>("SELECT count(*) FROM repl_log WHERE origin=@Origin AND oseq=@Oseq", e, tx) > 0) { res.Skipped++; continue; }
                TryApply(c, tx, e, schema, res, fromPending: false);
            }
            // Zurückgestellte Einträge erneut versuchen, solange Fortschritt erzielt wird
            for (int round = 0; round < 20; round++)
            {
                var pend = c.Query<(long origin, long oseq, string entry)>("SELECT origin, oseq, entry FROM repl_pending ORDER BY origin, oseq", transaction: tx).ToList();
                if (pend.Count == 0) break;
                int before = res.Applied;
                foreach (var p in pend)
                {
                    var e = JsonSerializer.Deserialize<ReplEntry>(p.entry)!;
                    TryApply(c, tx, e, schema, res, fromPending: true);
                }
                if (res.Applied == before) break;
            }
            res.Pending = c.ExecuteScalar<int>("SELECT count(*) FROM repl_pending", transaction: tx);
            tx.Commit();
        }
        finally { ReplState.Applying = prev; }
        return res;
    }

    static void TryApply(SqliteConnection c, SqliteTransaction tx, ReplEntry e, Dictionary<string, (HashSet<string> cols, List<string> pk)> schema, ApplyResult res, bool fromPending)
    {
        ReplState.Observe(e.Hlc);
        if (ReplSchema.LocalTables.Contains(e.Tbl) || e.Tbl.StartsWith("sqlite_", StringComparison.OrdinalIgnoreCase) || !System.Text.RegularExpressions.Regex.IsMatch(e.Tbl, "^[a-z_][a-z0-9_]*$"))
        { Record(c, tx, e); res.Skipped++; return; }
        if (!schema.TryGetValue(e.Tbl, out var sc))
        {
            var cols = ReplSchema.Columns(c, e.Tbl);
            sc = (cols.Select(x => x.name).ToHashSet(), cols.Where(x => x.pk > 0).OrderBy(x => x.pk).Select(x => x.name).ToList());
            schema[e.Tbl] = sc;
        }
        if (sc.cols.Count == 0 || sc.pk.Count == 0)
        {   // Tabelle in dieser Programmversion unbekannt → zurückstellen (wird nach Update angewendet)
            Pend(c, tx, e, "Tabelle unbekannt (neuere Programmversion?)", fromPending); res.Pending++; return;
        }
        c.Execute("SAVEPOINT e");
        try
        {
            var ok = e.Op == "d" ? ApplyDelete(c, tx, e, sc.pk, res) : ApplyUpsert(c, tx, e, sc.cols, sc.pk, res);
            if (!ok) { c.Execute("ROLLBACK TO e; RELEASE e"); Pend(c, tx, e, "Bezugsdatensatz fehlt noch", fromPending); return; }
            Record(c, tx, e);
            if (fromPending) c.Execute("DELETE FROM repl_pending WHERE origin=@Origin AND oseq=@Oseq", e, tx);
            c.Execute("RELEASE e");
            res.Applied++;
            res.Tables.Add(e.Tbl);
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode == 19) // Constraint
        {
            c.Execute("ROLLBACK TO e; RELEASE e");
            if (ex.Message.Contains("FOREIGN KEY", StringComparison.OrdinalIgnoreCase) && ParentDeleted(c, tx, e) is string why)
            {   // Bezugsdatensatz wurde gelöscht: Eintrag nicht anwenden, sondern als Konflikt sichtbar aufbewahren
                Conflict(c, tx, e, null, null, e.Data, null, why);
                Record(c, tx, e);
                if (fromPending) c.Execute("DELETE FROM repl_pending WHERE origin=@Origin AND oseq=@Oseq", e, tx);
                res.Conflicts++;
                return;
            }
            if (ex.Message.Contains("FOREIGN KEY", StringComparison.OrdinalIgnoreCase) || ex.Message.Contains("NOT NULL", StringComparison.OrdinalIgnoreCase))
            { Pend(c, tx, e, ex.Message, fromPending); return; }
            // Eindeutigkeitsverletzung (z. B. gleicher Benutzername auf zwei Clients angelegt): als Konflikt aufbewahren
            Conflict(c, tx, e, null, null, e.Data, null, "eindeutig: " + ex.Message);
            Record(c, tx, e);
            if (fromPending) c.Execute("DELETE FROM repl_pending WHERE origin=@Origin AND oseq=@Oseq", e, tx);
            res.Conflicts++;
        }
    }

    static Dictionary<string, object?> ParseData(string? data)
    {
        var d = new Dictionary<string, object?>();
        if (string.IsNullOrEmpty(data)) return d;
        using var doc = JsonDocument.Parse(data);
        foreach (var p in doc.RootElement.EnumerateObject())
            d[p.Name] = p.Value.ValueKind switch
            {
                JsonValueKind.Null => null,
                JsonValueKind.Number => p.Value.TryGetInt64(out var l) ? (object)l : p.Value.GetDouble(),
                JsonValueKind.String => p.Value.GetString(),
                JsonValueKind.True => 1L,
                JsonValueKind.False => 0L,
                _ => p.Value.GetRawText(),
            };
        return d;
    }

    static (string sql, DynamicParameters p) PkWhere(List<string> pk, string pkText, DynamicParameters? p = null)
    {
        p ??= new DynamicParameters();
        var parts = pk.Count == 1 ? new[] { pkText } : pkText.Split('|');
        var sql = string.Join(" AND ", pk.Select((k, i) => $"\"{k}\"=@__pk{i}"));
        for (int i = 0; i < pk.Count; i++)
        {
            var v = i < parts.Length ? parts[i] : null;
            p.Add("@__pk" + i, long.TryParse(v, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var l) ? l : v);
        }
        return (sql, p);
    }

    static bool ApplyUpsert(SqliteConnection c, SqliteTransaction tx, ReplEntry e, HashSet<string> cols, List<string> pk, ApplyResult res)
    {
        var data = ParseData(e.Data);
        var changed = e.Cols == "*" ? data.Keys.ToList() : (e.Cols ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).ToList();
        changed = changed.Where(cols.Contains).ToList();
        var (where, wp) = PkWhere(pk, e.Pk);
        var cur = (IDictionary<string, object?>?)c.QueryFirstOrDefault($"SELECT * FROM \"{e.Tbl}\" WHERE {where}", wp, tx);
        if (cur == null)
        {
            var tomb = c.ExecuteScalar<string?>("SELECT hlc FROM repl_tomb WHERE tbl=@Tbl AND pk=@Pk", e, tx);
            if (tomb != null && (e.Cols != "*" || string.CompareOrdinal(tomb, e.Hlc) >= 0))
            {   // gelöscht: Teiländerung bzw. ältere Anlage nicht wiederherstellen, aber aufbewahren (deterministisch auf allen Clients)
                Conflict(c, tx, e, null, null, e.Data, tomb, "Änderung an gelöschtem Datensatz");
                res.Conflicts++;
                return true;
            }
            if (e.Cols != "*") return false; // Einfügen ist noch nicht angekommen
            var ins = data.Keys.Where(cols.Contains).ToList();
            var p = new DynamicParameters();
            foreach (var k in ins) p.Add("@" + k, data[k]);
            c.Execute($"INSERT INTO \"{e.Tbl}\"({string.Join(",", ins.Select(k => $"\"{k}\""))}) VALUES({string.Join(",", ins.Select(k => "@" + k))})", p, tx);
            c.Execute("DELETE FROM repl_tomb WHERE tbl=@Tbl AND pk=@Pk", e, tx);
            foreach (var k in ins)
                c.Execute("INSERT OR REPLACE INTO repl_field(tbl,pk,col,hlc) VALUES(@t,@pk,@k,@h)", new { t = e.Tbl, pk = e.Pk, k, h = e.Hlc }, tx);
            return true;
        }
        var win = new List<string>();
        var local = c.Query<(string col, string hlc)>("SELECT col, hlc FROM repl_field WHERE tbl=@Tbl AND pk=@Pk", e, tx).ToDictionary(x => x.col, x => x.hlc);
        foreach (var k in changed)
        {
            var have = local.TryGetValue(k, out var h) ? h : null;
            var newV = data.TryGetValue(k, out var nv) ? nv : null;
            var curV = cur.TryGetValue(k, out var cv) ? cv : null;
            if (have == null || string.CompareOrdinal(e.Hlc, have) > 0)
            {
                if (!Same(curV, newV)) win.Add(k);
                else c.Execute("INSERT OR REPLACE INTO repl_field(tbl,pk,col,hlc) VALUES(@t,@pk,@k,@h)", new { t = e.Tbl, pk = e.Pk, k, h = e.Hlc }, tx);
            }
            else if (!Same(curV, newV) && k is not ("version" or "modified_at" or "modified_by"))
            {
                Conflict(c, tx, e, k, Str(curV), Str(newV), have, "gleichzeitige Änderung");
                res.Conflicts++;
            }
        }
        if (win.Count > 0)
        {
            var p = new DynamicParameters();
            foreach (var k in win) p.Add("@" + k, data[k]);
            var (w2, p2) = PkWhere(pk, e.Pk, p);
            c.Execute($"UPDATE \"{e.Tbl}\" SET {string.Join(",", win.Select(k => $"\"{k}\"=@{k}"))} WHERE {w2}", p2, tx);
            foreach (var k in win)
                c.Execute("INSERT OR REPLACE INTO repl_field(tbl,pk,col,hlc) VALUES(@t,@pk,@k,@h)", new { t = e.Tbl, pk = e.Pk, k, h = e.Hlc }, tx);
        }
        return true;
    }

    static bool ApplyDelete(SqliteConnection c, SqliteTransaction tx, ReplEntry e, List<string> pk, ApplyResult res)
    {
        var (where, wp) = PkWhere(pk, e.Pk);
        var exists = c.ExecuteScalar<long>($"SELECT count(*) FROM \"{e.Tbl}\" WHERE {where}", wp, tx) > 0;
        if (exists)
        {
            // Entscheidend ist der Anlagezeitpunkt (ältester Feldstempel): Löschung nach Anlage gewinnt,
            // eine spätere Neuanlage (gleiche deterministische ID) bleibt erhalten → identisch auf allen Clients.
            var newer = c.ExecuteScalar<string?>("SELECT min(hlc) FROM repl_field WHERE tbl=@Tbl AND pk=@Pk", e, tx);
            if (newer != null && string.CompareOrdinal(newer, e.Hlc) > 0)
            {   // nach dem Löschzeitpunkt neu angelegt → Datensatz behalten, Löschung als Konflikt aufbewahren
                Conflict(c, tx, e, null, "(Datensatz behalten)", e.Data, newer, "Löschung nach lokaler Änderung");
                res.Conflicts++;
                return true;
            }
            var (w2, p2) = PkWhere(pk, e.Pk);
            c.Execute($"DELETE FROM \"{e.Tbl}\" WHERE {w2}", p2, tx);
        }
        c.Execute("INSERT OR REPLACE INTO repl_tomb(tbl,pk,hlc) VALUES(@Tbl,@Pk,@Hlc)", e, tx);
        c.Execute("DELETE FROM repl_field WHERE tbl=@Tbl AND pk=@Pk", e, tx);
        return true;
    }

    static string? ParentDeleted(SqliteConnection c, SqliteTransaction tx, ReplEntry e)
    {
        var data = ParseData(e.Data);
        foreach (var fk in c.Query<(long id, long seq, string table, string from, string? to)>($"SELECT id, seq, \"table\", \"from\", \"to\" FROM pragma_foreign_key_list('{e.Tbl}')", transaction: tx))
        {
            if (!data.TryGetValue(fk.from, out var v) || v == null) continue;
            var pk = Convert.ToString(v, CultureInfo.InvariantCulture);
            var col = fk.to ?? "id";
            if (c.ExecuteScalar<long>($"SELECT count(*) FROM \"{fk.table}\" WHERE \"{col}\"=@v", new { v }, tx) > 0) continue;
            if (c.ExecuteScalar<long>("SELECT count(*) FROM repl_tomb WHERE tbl=@t AND pk=@pk", new { t = fk.table, pk }, tx) > 0)
                return $"Bezugsdatensatz gelöscht ({fk.table} {pk})";
        }
        return null;
    }

    /// <summary>Zurückgestellte Einträge erneut versuchen (z. B. beim Start oder nach Abgleich ohne neue Daten).</summary>
    public static ApplyResult RetryPending(SqliteConnection c) => Apply(c, Array.Empty<ReplEntry>());

    static void Record(SqliteConnection c, SqliteTransaction tx, ReplEntry e) =>
        c.Execute("INSERT OR IGNORE INTO repl_log(origin,oseq,hlc,tbl,pk,op,cols,data,received_at) VALUES(@Origin,@Oseq,@Hlc,@Tbl,@Pk,@Op,@Cols,@Data,datetime('now','localtime'))", e, tx);

    static void Pend(SqliteConnection c, SqliteTransaction tx, ReplEntry e, string reason, bool fromPending)
    {
        if (fromPending) c.Execute("UPDATE repl_pending SET tries=tries+1, reason=@reason WHERE origin=@o AND oseq=@s", new { reason, o = e.Origin, s = e.Oseq }, tx);
        else c.Execute("INSERT OR IGNORE INTO repl_pending(origin,oseq,entry,reason) VALUES(@o,@s,@j,@reason)", new { o = e.Origin, s = e.Oseq, j = JsonSerializer.Serialize(e), reason }, tx);
    }

    /// <summary>
    /// Konflikt sichtbar aufbewahren. Die Konflikttabelle ist selbst repliziert; die deterministische ID (Datensatz, Feld,
    /// Zeitstempel des unterlegenen Werts) sorgt dafür, dass mehrere Clients denselben Konflikt nur einmal führen.
    /// </summary>
    static void Conflict(SqliteConnection c, SqliteTransaction tx, ReplEntry e, string? col, string? kept, string? other, string? keptHlc, string kind)
    {
        var id = ReplState.DetId("cfl", e.Tbl, e.Pk, col ?? "", e.Hlc);
        if (c.ExecuteScalar<long>("SELECT count(*) FROM sync_conflicts WHERE id=@id", new { id }, tx) > 0) return;
        var prev = ReplState.Applying;
        ReplState.Applying = false; // eigener Journaleintrag → Weitergabe an alle Clients
        try
        {
            c.Execute(@"INSERT INTO sync_conflicts(id,ts,tbl,pk,col,kept_value,other_value,kept_hlc,other_hlc,other_origin,kind)
                        VALUES(@id,datetime('now','localtime'),@tbl,@pk,@col,@kept,@other,@keptHlc,@hlc,@origin,@kind)",
                new { id, tbl = e.Tbl, pk = e.Pk, col, kept, other, keptHlc, hlc = e.Hlc, origin = e.Origin, kind }, tx);
        }
        finally { ReplState.Applying = prev; }
    }

    static bool Same(object? a, object? b)
    {
        if (a is null || b is null) return a is null && b is null;
        if (a is long or int or double && b is long or int or double) return Math.Abs(Convert.ToDouble(a) - Convert.ToDouble(b)) < 1e-9;
        return Str(a) == Str(b);
    }

    static string? Str(object? v) => v switch
    {
        null => null,
        double d => d.ToString("R", CultureInfo.InvariantCulture),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => v.ToString(),
    };

    internal static (string sql, DynamicParameters p) Where(List<string> pk, string pkText) => PkWhere(pk, pkText);
}
