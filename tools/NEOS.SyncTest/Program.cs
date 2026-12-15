using System.Security.Cryptography;
using System.Text;
using Dapper;
using NEOS.Core.Data;
using NEOS.Core.Models;
using NEOS.Core.Services;
using NEOS.Core.Sync;
using NEOS.Core.Util;

// Aufruf: setup <dir> founder|fresh | fp <dir> | addpeer <dir> <name> <port> <fp> | join <dir> <port> <fp>
//         run <dir> <port> <seconds> <seed> | digest <dir>
var cmd = args[0]; var dir = Path.GetFullPath(args[1]);
void Log(string s) => Console.WriteLine($"[{Path.GetFileName(dir)}] {s}");
switch (cmd)
{
    case "setup":
    {
        var ctx = Bootstrap.Initialize(dir, "local", args[2] == "founder", true);
        if (args[2] == "founder") { using var c = ctx.Db.Open(); PeerNode.CreateNetwork(c); }
        Log($"Knoten {ReplState.Node}");
        break;
    }
    case "fp":
        Console.WriteLine(NEOS.Core.Net.Certificates.Fingerprint(PeerNode.LoadOrCreateCert(dir, Path.GetFileName(dir))));
        break;
    case "addpeer":
    {
        var ctx = Bootstrap.Initialize(dir, "local", false, true);
        using var c = ctx.Db.Open();
        PeerNode.AddPeer(c, new PeerInfo { Name = args[2], Host = Environment.MachineName, Port = int.Parse(args[3]), Fingerprint = args[4] }, "test");
        break;
    }
    case "join":
    {
        var ctx = Bootstrap.Initialize(dir, "local", false, true);
        using (var node = new PeerNode(ctx, 0, Path.GetFileName(dir), Log))
            await node.FetchSnapshot(Environment.MachineName, int.Parse(args[2]), args[3]);
        var old = PeerNode.InstallPendingSnapshot(dir);
        ctx = Bootstrap.Initialize(dir, "local", false, true);
        Log($"beigetreten, neuer Knoten {ReplState.Node}, alte DB gesichert: {Path.GetFileName(old)}");
        break;
    }
    case "run":
    {
        var ctx = Bootstrap.Initialize(dir, "local", false, true);
        var node = new PeerNode(ctx, int.Parse(args[2]), Path.GetFileName(dir), Log);
        node.Start();
        var secs = int.Parse(args[3]); var rnd = new Random(int.Parse(args[4]));
        var svc = new NeosService(ctx);
        svc.Login("planung", Environment.GetEnvironmentVariable("NEOS_TEST_PASSWORD")!);
        var end = DateTime.UtcNow.AddSeconds(secs);
        int edits = 0, errors = 0;
        // Arbeitsphase: gleichzeitige Änderungen auf allen Clients (inkl. gleicher Felder → Konflikte)
        var workEnd = args[4] == "0" ? DateTime.UtcNow : DateTime.UtcNow.AddSeconds(secs / 2.0);
        var day = DateUtil.Iso(DateUtil.Today);
        while (DateTime.UtcNow < workEnd)
        {
            try
            {
                var apps = svc.GetAppointments(day, DateUtil.Iso(DateUtil.Today.AddDays(7)));
                switch (rnd.Next(5))
                {
                    case 0:
                        var a = apps[rnd.Next(apps.Count)];
                        svc.Patch("appointments", a.Id, new() { ["notes"] = $"Notiz {Path.GetFileName(dir)} {edits}" }, null);
                        break;
                    case 1:
                        svc.CreateAppointment(new Appointment { Date = day, Time = $"{rnd.Next(7, 18):00}:{rnd.Next(0, 4) * 15:00}", Kind = "exam", ExamLabel = "Testuntersuchung " + Path.GetFileName(dir), WorkareaId = apps[0].WorkareaId });
                        break;
                    case 2:
                        var md = svc.GetMasterData();
                        var staff = md.Staff[rnd.Next(md.Staff.Count)];
                        var dt = md.Of(Cat.DutyType).ToList();
                        svc.SetDuties(DateUtil.Iso(DateUtil.Today.AddDays(rnd.Next(3))), staff.Id, new() { dt[rnd.Next(dt.Count)].Id });
                        break;
                    case 3:
                        var w = svc.GetWeek(DateUtil.IsoWeekYear(DateUtil.Today), DateUtil.IsoWeek(DateUtil.Today));
                        var wid = w.Exists ? w.Id : svc.EnsureWeek(w.IsoYear, w.IsoWeek, null);
                        w = svc.GetWeek(w.IsoYear, w.IsoWeek);
                        var row = w.Rows[rnd.Next(w.Rows.Count)];
                        svc.SetWeekCells(wid, new() { new WpCell { RowId = row.Id, Day = rnd.Next(5), Text = "Eintrag " + Path.GetFileName(dir) + " " + edits } }, true);
                        break;
                    case 4:
                        var own = apps.Where(x => x.ExamLabel?.StartsWith("Testuntersuchung") == true).ToList();
                        if (own.Count > 0) svc.Delete("appointments", own[rnd.Next(own.Count)].Id);
                        break;
                }
                edits++;
            }
            catch (NeosException ex) when (ex.Code is "conflict" or "constraint" or "validation" or "forbidden") { errors++; }
            await Task.Delay(rnd.Next(5, 60));
        }
        Log($"{edits} Änderungen, {errors} abgewiesene (Konflikt/Validierung)");
        while (DateTime.UtcNow < end) { await Task.Delay(1000); }
        Console.WriteLine(await node.SyncAll(true));
        await Task.Delay(1500);
        Console.WriteLine(await node.SyncAll(true));
        var st = node.Status();
        Log($"Protokoll {st.LogEntries}, zurückgestellt {st.Pending}, Konflikte {st.OpenConflicts}");
        node.Dispose();
        goto case "digest";
    }
    case "digest":
    {
        var db = new Db(Path.Combine(dir, "neos.db"));
        ReplState.Init(db.Open());
        using var c = db.Open();
        var sb = new StringBuilder();
        foreach (var t in ReplSchema.ReplicatedTables(c).OrderBy(x => x))
        {
            if (t == "audit_log") { sb.Append(t).Append(c.ExecuteScalar<long>("SELECT count(*) FROM audit_log")); continue; }
            var pk = ReplSchema.PkCols(c, t);
            if (pk.Count == 0) continue;
            foreach (var r in c.Query($"SELECT * FROM \"{t}\" ORDER BY {string.Join(",", pk.Select(p => $"\"{p}\""))}"))
                sb.Append(t).Append(string.Join("|", ((IDictionary<string, object?>)r).Values)).Append('\n');
        }
        var h = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())))[..16];
        Console.WriteLine($"DIGEST {Path.GetFileName(dir)} {h} appts={c.ExecuteScalar<long>("SELECT count(*) FROM appointments")} duties={c.ExecuteScalar<long>("SELECT count(*) FROM duties")} cells={c.ExecuteScalar<long>("SELECT count(*) FROM wp_cells")} audit={c.ExecuteScalar<long>("SELECT count(*) FROM audit_log")}");

        break;
    }
}
