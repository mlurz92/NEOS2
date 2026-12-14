using Dapper;
using NEOS.Core.Data;
using NEOS.Core.Util;

namespace NEOS.Core.Services;

/// <summary>Initialisiert Datenverzeichnis, Schema (Migration mit vorheriger Sicherung) und Erstbefüllung.</summary>
public static class Bootstrap
{
    public static ServiceContext Initialize(string dataDir, string mode, bool demoData, bool testUsers)
    {
        var ctx = new ServiceContext(dataDir, mode);
        var svc = new NeosService(ctx);
        ctx.Db.Migrate(label => svc.BackupInternalBeforeMigration(label));
        using var c = ctx.Db.Open();
        NEOS.Core.Sync.ReplSchema.Ensure(c);
        NEOS.Core.Sync.ReplState.Init(c);
        if (Seed.IsEmpty(c))
        {
            using var tx = c.BeginTransaction(deferred: false);
            Seed.Run(c, tx, testUsers);
            if (demoData) DemoData.Generate(c, tx, DateUtil.Today);
            svc.Audit(c, tx, "seed", "system", null, info: demoData ? "Erstbefüllung inkl. fiktiver Testdaten" : "Erstbefüllung");
            tx.Commit();
        }
        c.Execute("PRAGMA optimize;");
        return ctx;
    }
}
