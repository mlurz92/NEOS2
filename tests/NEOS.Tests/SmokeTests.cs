using NEOS.Core.Data;
using NEOS.Core.Models;
using NEOS.Core.Query;
using NEOS.Core.Services;
using Xunit;
using Xunit.Abstractions;

namespace NEOS.Tests;

public class SmokeTests
{
    private readonly ITestOutputHelper _o;
    public SmokeTests(ITestOutputHelper o) { _o = o; }

    [Fact]
    public void Bootstrap_Demo_And_Query()
    {
        var dir = Path.Combine(Path.GetTempPath(), "neos_smoke_" + Guid.NewGuid().ToString("N"));
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var ctx = Bootstrap.Initialize(dir, "local", true, true);
        _o.WriteLine($"bootstrap {sw.ElapsedMilliseconds} ms");
        var s = new NeosService(ctx);
        var adminPw = Seed.LastCredentials.First(x => x.user == "admin").password;
        s.Login("admin", adminPw);
        s.ChangePassword(adminPw, adminPw + "-neu1");
        var md = s.GetMasterData();
        var st = s.GetSystemStatus();
        foreach (var kv in st.Counts) _o.WriteLine($"{kv.Key}: {kv.Value}");
        sw.Restart();
        var r = s.RunQuery(new QueryDefinition { Columns = new() });
        _o.WriteLine($"query {sw.ElapsedMilliseconds} ms, rows {r.Rows.Count}, kpi int {r.Kpis.Interventions}, pat {r.Kpis.Patients}, dev {r.Kpis.DevicesUsed}");
        Assert.True(r.Rows.Count > 100);
        var q = new QueryDefinition { Keyword = "SOFIA", AgeMin = 80 };
        q.TypeIds.Add(md.Of(Cat.InterventionType).First(x => x.ShortCode == "MT").Id);
        r = s.RunQuery(q);
        _o.WriteLine($"sofia>80 MT: {r.Rows.Count}");
        foreach (var lvl in Levels.All) { var x = s.RunQuery(new QueryDefinition { Level = lvl.key }); _o.WriteLine($"{lvl.key}: {x.Rows.Count}"); }
        _o.WriteLine(s.VerifyAuditChain());
        var today = NEOS.Core.Util.DateUtil.Iso(NEOS.Core.Util.DateUtil.Today);
        sw.Restart();
        var apps = s.GetAppointments(today, today);
        var conf = s.GetConflicts(today, today);
        _o.WriteLine($"apps today {apps.Count}, conflicts {conf.Count}, {sw.ElapsedMilliseconds} ms");
        var w = s.GetWeek(2026, 51);
        _o.WriteLine($"week rows {w.Rows.Count}");
    }
}
