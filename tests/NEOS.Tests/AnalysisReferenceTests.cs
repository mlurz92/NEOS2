using Dapper;
using NEOS.Core.Data;
using NEOS.Core.Models;
using NEOS.Core.Query;
using NEOS.Core.Services;
using Xunit;

namespace NEOS.Tests;

/// <summary>
/// Pflichtenheft 29.6: Prüfung der Auswertungsfunktionen anhand eines definierten fiktiven Testdatenbestands mit vorab bekannten
/// korrekten Ergebnissen. Ausgangsbestand: Produktiv-Erstbefüllung (nur Stammdaten, keine Demodaten) plus folgende Fälle:
///
///  Patient   Geburt       Geschl.  Intervention                 Datum        Status        Dauer  ITN   Material (Menge)
///  P1        15.06.1950   m        A1 MT (Thrombektomie)        14.06.2025   durchgeführt  60     ja    Solitaire X (2), Headway 17 (1)
///  P1                              A2 DSA                       15.06.2025   durchgeführt  30     nein  Headway 17 (1)
///  P2        01.01.1980   w        A3 MT                        01.07.2025   durchgeführt  –      –     Solitaire X (1)
///  P3        –            –        A4 MT                        02.07.2025   geplant       –      –     –
///
/// Alter zum Interventionszeitpunkt: A1 = 74 (Tag vor dem 75. Geburtstag), A2 = 75 (Geburtstag), A3 = 45.
/// </summary>
public class AnalysisReferenceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "neos_ref_" + Guid.NewGuid().ToString("N"));
    private readonly NeosService _s;

    public AnalysisReferenceTests()
    {
        var ctx = Bootstrap.Initialize(_dir, "local", demoData: false, testUsers: false);
        _s = new NeosService(ctx);
        var adminPw = Seed.LastCredentials.First(x => x.user == "admin").password;
        _s.Login("admin", adminPw);
        _s.ChangePassword(adminPw, adminPw + "-neu1");
        var md = _s.GetMasterData();
        long L(string cat, Func<Lookup, bool> f) => md.Of(cat, true).First(f).Id;
        var done = L(Cat.Status, l => l.Has(LookupFlags.Performed));
        var planned = L(Cat.Status, l => l.Has(LookupFlags.Planned));
        var used = L(Cat.UsageStatus, l => l.Has(LookupFlags.Used));
        var dsa = L(Cat.Workarea, l => l.ShortCode == "DSA");
        var mt = md.Of(Cat.InterventionType, true).First(x => x.ShortCode == "MT");
        var diag = md.Of(Cat.InterventionType, true).First(x => x.ShortCode == "DSA");
        using var c = ctx.Db.Open();
        using var tx = c.BeginTransaction();
        long Ins(string sql, object p) => c.ExecuteScalar<long>(sql + "; SELECT last_insert_rowid();", p, tx);
        long Pat(string ln, string? birth, string? sex) => Ins("INSERT INTO patients(last_name,first_name,birth_date,birth_year,sex) VALUES(@ln,'Test',@b,@y,@sex)",
            new { ln, b = birth, y = birth == null ? (int?)null : int.Parse(birth[..4]), sex });
        long App(long pat, string date, long status, int? dur, int? itn, Lookup type)
        {
            var a = Ins("INSERT INTO appointments(date,time,workarea_id,patient_id,kind,status_id,duration_actual,itn) VALUES(@date,'08:00',@w,@pat,'intervention',@status,@dur,@itn)",
                new { date, w = dsa, pat, status, dur, itn });
            c.Execute("INSERT INTO procedures(appointment_id,type_id,type_name,sort_order) VALUES(@a,@t,@n,0)", new { a, t = type.Id, n = type.Name }, tx);
            return a;
        }
        void Mat(long app, string product, int qty) =>
            c.Execute("INSERT INTO materials(appointment_id,product_name,category,quantity,usage_status_id,implanted,sort_order) VALUES(@app,@product,'Test',@qty,@used,0,1)", new { app, product, qty, used }, tx);
        var p1 = Pat("Referenz-A", "1950-06-15", "m");
        var p2 = Pat("Referenz-B", "1980-01-01", "w");
        var p3 = Pat("Referenz-C", null, null);
        var a1 = App(p1, "2025-06-14", done, 60, 1, mt); Mat(a1, "Solitaire X", 2); Mat(a1, "Headway 17", 1);
        var a2 = App(p1, "2025-06-15", done, 30, 0, diag); Mat(a2, "Headway 17", 1);
        var a3 = App(p2, "2025-07-01", done, null, null, mt); Mat(a3, "Solitaire X", 1);
        App(p3, "2025-07-02", planned, null, null, mt);
        tx.Commit();
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    QueryResult Run(Action<QueryDefinition>? f = null)
    {
        var q = new QueryDefinition { DateFrom = "01.01.2025", DateTo = "31.12.2025" };
        f?.Invoke(q);
        return _s.RunQuery(q);
    }

    [Fact]
    public void Counts_WithoutDoubleCountingByMaterial()
    {
        var r = Run();
        Assert.Equal(3, r.Rows.Count);              // nur durchgeführte; A1 trotz zwei Materialpositionen nur einmal
        Assert.Equal(3, r.Kpis.Interventions);
        Assert.Equal(2, r.Kpis.Patients);
    }

    [Fact]
    public void PerformedFilter_All_IncludesPlanned() => Assert.Equal(4, Run(q => q.PerformedFilter = "all").Kpis.Interventions);

    [Theory]
    [InlineData(75, null, 1)]   // nur A2 (75 am Geburtstag); A1 = 74 am Vortag
    [InlineData(null, 74, 2)]   // A1 (74) und A3 (45)
    [InlineData(45, 45, 1)]     // A3
    public void AgeAtIntervention(int? min, int? max, int expected) =>
        Assert.Equal(expected, Run(q => { q.AgeMin = min; q.AgeMax = max; }).Rows.Count);

    [Fact]
    public void DeviceCriteria_Include_Exclude_Combination()
    {
        Assert.Equal(2, Run(q => q.Devices.Add(new DeviceCriterion { ProductName = "Solitaire X" })).Rows.Count);                       // A1, A3
        Assert.Single(Run(q => q.Devices.Add(new DeviceCriterion { ProductName = "Solitaire X", Exclude = true })).Rows);       // A2
        Assert.Single(Run(q => { q.Devices.Add(new DeviceCriterion { ProductName = "Solitaire X" }); q.Devices.Add(new DeviceCriterion { ProductName = "Headway 17" }); }).Rows); // A1
    }

    [Fact]
    public void Keyword_SearchesMaterial() => Assert.Equal(2, Run(q => q.Keyword = "Headway").Rows.Count); // A1, A2

    [Fact]
    public void Descriptives_HandleMissingValues()
    {
        var k = Run().Kpis;
        Assert.Equal(2, k.Duration.N);
        Assert.Equal(1, k.Duration.Missing);
        Assert.Equal(45, k.Duration.Mean!.Value, 6);
        Assert.Equal(1, k.ItnYes);
        Assert.Equal(1, k.ItnNo);
        Assert.Equal(1, k.ItnMissing);
        Assert.Equal(1, k.Male);
        Assert.Equal(1, k.Female);
    }

    [Fact]
    public void DeviceCounts_UseQuantity()
    {
        var k = Run().Kpis;
        Assert.Equal(4, k.DevicePositions);   // 2 + 1 + 1 Positionen
        Assert.Equal(5, k.DevicesUsed);       // 2 + 1 + 1 + 1 Stück
    }

    [Fact]
    public void Levels_Patient_And_Material()
    {
        Assert.Equal(2, Run(q => q.Level = Levels.Patient).Rows.Count);
        Assert.Equal(4, Run(q => q.Level = Levels.Material).Rows.Count);
    }
}
