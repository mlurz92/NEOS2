using Dapper;
using Microsoft.Data.Sqlite;
using NEOS.Core.Models;
using NEOS.Core.Util;

namespace NEOS.Core.Data;

/// <summary>
/// Erzeugt einen reproduzierbaren, vollständig FIKTIVEN Testdatenbestand (fester Zufallsstartwert).
/// Namen sind frei erfunden; jede Übereinstimmung mit realen Personen ist zufällig.
/// </summary>
public static class DemoData
{
    private static readonly string[] Last = { "Müller", "Schulze", "Krause", "Becker", "Hoffmann", "Weber", "Schmidt", "Neumann", "Fischer", "Lange", "Richter", "Lorenz", "Mayer", "Schneider", "Brandt", "Vogel", "Dietrich", "Kaiser", "Wolf", "Krüger", "Hahn", "Zimmermann", "Walter", "Peters", "Graf", "Köhler", "Sommer", "Franke", "Berger", "Ludwig", "Winkler", "Busch", "Seidel", "Engel", "Kühn", "Pohl", "Horn", "Arnold", "Vogt", "Frank" };
    private static readonly string[] FirstM = { "Jürgen", "Klaus", "Thomas", "Michael", "Andreas", "Frank", "Peter", "Uwe", "Stefan", "Ralf", "Bernd", "Heinz", "Dieter", "Karl", "Lars", "Jan" };
    private static readonly string[] FirstW = { "Sabine", "Petra", "Monika", "Andrea", "Birgit", "Karin", "Ute", "Gabriele", "Renate", "Heike", "Ingrid", "Ursula", "Anja", "Kerstin", "Lena", "Marie" };

    public static void Generate(SqliteConnection c, SqliteTransaction tx, DateOnly today)
    {
        var rnd = new Random(4711);
        var md = Services.NeosService.LoadMasterDataForSeed(c, tx);
        long L(string cat, string name) => md.Lookups.First(l => l.Category == cat && l.Name == name).Id;
        long LS(string cat, string sc) => md.Lookups.First(l => l.Category == cat && l.ShortCode == sc).Id;
        var now = DateUtil.NowIso();
        var staff = md.Staff.Where(s => s.ShortCode!.StartsWith("Dr.")).ToList();
        var seniors = staff.Take(5).ToList();
        var stations = md.Of(Cat.Station).ToList();
        long dsa = md.Of(Cat.Workarea).First(w => w.ShortCode == "DSA").Id, ct = md.Of(Cat.Workarea).First(w => w.ShortCode == "CT").Id, mrt = md.Of(Cat.Workarea).First(w => w.ShortCode == "MRT").Id;
        long stPlan = L(Cat.Status, "Geplant"), stConf = L(Cat.Status, "Bestätigt"), stRun = L(Cat.Status, "Läuft"), stOpen = L(Cat.Status, "Offen"), stDone = L(Cat.Status, "Erledigt"), stCanc = L(Cat.Status, "Abgesagt");
        long csOpen = L(Cat.ConsentStatus, "Offen"), csPlan = L(Cat.ConsentStatus, "Geplant"), csDone = L(Cat.ConsentStatus, "Erledigt");
        long uEl = L(Cat.Urgency, "Elektiv"), uDr = L(Cat.Urgency, "Dringlich"), uNf = L(Cat.Urgency, "Notfall");
        long anItn = LS(Cat.Anesthesia, "ITN"), anLa = LS(Cat.Anesthesia, "LA"), anAs = LS(Cat.Anesthesia, "AS");
        long rHi = LS(Cat.Role, "HI"), r2 = LS(Cat.Role, "2.I"), rAss = LS(Cat.Role, "Ass"), rSup = LS(Cat.Role, "Sup"), rDiag = LS(Cat.Role, "Diag");
        long usUsed = L(Cat.UsageStatus, "Verwendet"), usImpl = L(Cat.UsageStatus, "Implantiert"), usPlan = L(Cat.UsageStatus, "Geplant"), usNot = L(Cat.UsageStatus, "Nicht verwendet");
        var types = md.Of(Cat.InterventionType).ToDictionary(t => t.ShortCode!, t => t);
        var products = md.Products.ToDictionary(p => p.Name);

        T Pick<T>(IList<T> l) => l[rnd.Next(l.Count)];
        string Iso(DateOnly d) => DateUtil.Iso(d);

        // Patienten
        var patients = new List<(long id, long? station, string sex, int age)>();
        for (int i = 0; i < 520; i++)
        {
            var sex = rnd.NextDouble() < 0.52 ? "w" : "m";
            var age = (int)Math.Clamp(Math.Round(68 + 13 * NextGauss(rnd)), 19, 97);
            var bd = today.AddYears(-age).AddDays(-rnd.Next(0, 365));
            var station = Pick(stations).Id;
            var id = c.ExecuteScalar<long>(@"INSERT INTO patients(last_name,first_name,birth_date,birth_year,sex,patient_no,station_id,created_at,created_by)
                VALUES(@l,@f,@bd,@by,@sex,@no,@st,@now,'demo'); SELECT last_insert_rowid();",
                new { l = Pick(Last), f = sex == "w" ? Pick(FirstW) : Pick(FirstM), bd = Iso(bd), by = bd.Year, sex, no = (4_100_000 + i * 7).ToString(), st = station, now }, tx);
            patients.Add((id, station, sex, age));
        }
        var start = today.AddMonths(-20);
        var end = today.AddDays(28);
        int caseNo = 26_000_000;

        long Insert(string sql, object p) => c.ExecuteScalar<long>(sql + "; SELECT last_insert_rowid();", p, tx);
        void Part(long app, long staffId, long? role, int so) => c.Execute("INSERT INTO participants(appointment_id,staff_id,role_id,sort_order,created_at,created_by) VALUES(@app,@staffId,@role,@so,@now,'demo')", new { app, staffId, role, so, now }, tx);
        void Mat(long app, string name, string? size, long usage, int qty = 1, string? lot = null)
        {
            var p = products[name];
            var (d, l) = Services.NeosService.ParseSize(size);
            c.Execute(@"INSERT INTO materials(appointment_id,product_id,product_name,manufacturer,category,model,diameter,length,inner_diameter,size_text,quantity,ref_no,lot_no,coating,composition,generation,usage_status_id,implanted,sort_order,created_at,created_by)
                VALUES(@app,@pid,@name,@man,@cat,@model,@d,@l,@inner,@size,@qty,@ref,@lot,@coat,@comp,@gen,@usage,@impl,(SELECT COALESCE(max(sort_order),0)+1 FROM materials WHERE appointment_id=@app),@now,'demo')",
                new { app, pid = p.Id, name = p.Name, man = md.L(p.ManufacturerId)?.Name, cat = md.L(p.CategoryId)?.Name, model = p.Model, d, l, inner = Text.ParseNum(p.InnerDiameter), size, qty, @ref = p.RefNo, lot = lot ?? $"L{rnd.Next(100000, 999999)}", coat = p.Coating, comp = p.Composition, gen = p.Generation, usage, impl = usage == usImpl ? 1 : 0, now }, tx);
        }
        var cfByName = md.CustomFields.ToDictionary(f => f.Name, f => f.Id);
        void Cv(long ent, string field, string? text, double? num = null) =>
            c.Execute("INSERT OR REPLACE INTO custom_values(field_id,entity_id,value_text,value_num,created_at,created_by) VALUES(@f,@e,@t,@n,@now,'demo')", new { f = cfByName[field], e = ent, t = text, n = num, now }, tx);

        for (var d = start; d <= end; d = d.AddDays(1))
        {
            bool weekend = DateUtil.IsWeekend(d) || DateUtil.Holiday(d)?.legal == true;
            bool past = d < today;
            int nInt = weekend ? (rnd.NextDouble() < 0.5 ? 1 : 0) : rnd.Next(2, 5);
            var times = new[] { "08:00", "10:30", "12:30", "14:00", "16:00", "18:30" };
            for (int k = 0; k < nInt; k++)
            {
                var pt = Pick(patients);
                var roll = rnd.NextDouble();
                var (tcode, dur, anes, urg, diag) = weekend || roll < 0.30
                    ? ("MT", rnd.Next(45, 130), anItn, uNf, Pick(new[] { "Akuter Mediainfarkt links", "Akuter Mediainfarkt rechts", "Basilarisverschluss", "ICA-Verschluss (Tandem)", "M2-Verschluss links" }))
                    : roll < 0.48 ? ("DSA", rnd.Next(25, 60), anLa, uEl, Pick(new[] { "V. a. Aneurysma A. communicans anterior", "Abklärung SAB", "V. a. AVM", "V. a. Durafistel", "Verlaufskontrolle nach Coiling" }))
                    : roll < 0.60 ? ("Coil", rnd.Next(80, 180), anItn, rnd.NextDouble() < 0.3 ? uNf : uEl, Pick(new[] { "Aneurysma ACom, unrupturiert", "Rupturiertes Aneurysma ACom, SAB", "Aneurysma Basilariskopf" }))
                    : roll < 0.70 ? ("FD", rnd.Next(90, 170), anItn, uEl, Pick(new[] { "Aneurysma ICA paraophthalmisch, unrupturiert", "Aneurysma ICA kavernös", "Blister-Aneurysma ICA" }))
                    : roll < 0.80 ? ("MMA", rnd.Next(50, 110), anAs, uDr, Pick(new[] { "Chronisches SDH links", "Chronisches SDH rechts", "Chronisches SDH bds.", "Rezidiv-SDH links" }))
                    : roll < 0.86 ? ("CAS", rnd.Next(50, 100), anLa, uDr, "ACI-Stenose rechts, symptomatisch, 80 %")
                    : roll < 0.91 ? ("AVM", rnd.Next(120, 240), anItn, uEl, "AVM Spetzler-Martin II")
                    : roll < 0.95 ? ("TE", rnd.Next(60, 120), anAs, uEl, "Meningeom, präoperativ")
                    : ("ICS", rnd.Next(60, 120), anItn, uDr, "Intrakranielle Stenose A. basilaris");
                var time = weekend ? $"{rnd.Next(0, 23):00}:{rnd.Next(0, 4) * 15:00}" : times[k];
                long status = past ? (rnd.NextDouble() < 0.05 ? stCanc : stDone) : d == today ? Pick(new[] { stRun, stPlan, stConf, stOpen }) : Pick(new[] { stPlan, stPlan, stConf, stOpen });
                long cid = Insert("INSERT INTO cases(patient_id,case_no,admission_date,station_id,created_at,created_by) VALUES(@p,@no,@d,@st,@now,'demo')", new { p = pt.id, no = (caseNo++).ToString(), d = Iso(d.AddDays(-rnd.Next(0, 3))), st = pt.station, now });
                var hi = Pick(seniors);
                long app = Insert(@"INSERT INTO appointments(date,time,duration_planned,duration_actual,workarea_id,patient_id,case_id,kind,station_id,status_id,itn,urgency_id,anesthesia_planned_id,anesthesia_actual_id,diagnosis,indication,consent_status_id,responsible_staff_id,staff_text,notes,created_at,created_by)
                    VALUES(@d,@t,@dp,@da,@w,@p,@c,'intervention',@st,@status,@itn,@urg,@an,@ana,@diag,@ind,@cs,@resp,@stx,@notes,@now,'demo')",
                    new
                    {
                        d = Iso(d), t = time, dp = (dur / 30 + 1) * 30, da = status == stDone ? dur : (int?)null, w = dsa, p = pt.id, c = cid, st = pt.station, status,
                        itn = anes == anItn ? 1 : 0, urg, an = anes, ana = status == stDone ? anes : (long?)null, diag, ind = tcode == "MT" ? "Akuter Gefäßverschluss" : "Elektive Behandlung nach Boardbeschluss",
                        cs = urg == uNf ? L(Cat.ConsentStatus, "Notfall – nicht möglich") : past ? csDone : Pick(new[] { csOpen, csPlan, csDone }),
                        resp = hi.Id, stx = hi.ShortCode + (rnd.NextDouble() < 0.6 ? ", MTA" : ""), notes = tcode == "MT" ? $"NIHSS {rnd.Next(4, 24)}" : null, now
                    });
                c.Execute("INSERT INTO procedures(appointment_id,type_id,type_name,sort_order) VALUES(@a,@t,@n,0)", new { a = app, t = types[tcode].Id, n = types[tcode].Name }, tx);
                if (tcode is "Coil" or "FD" && rnd.NextDouble() < 0.4)
                    c.Execute("INSERT INTO procedures(appointment_id,type_id,type_name,sort_order) VALUES(@a,@t,@n,1)", new { a = app, t = types["DSA"].Id, n = types["DSA"].Name }, tx);
                Part(app, hi.Id, tcode == "DSA" ? rDiag : rHi, 0);
                if (rnd.NextDouble() < 0.55) Part(app, Pick(staff.Except(new[] { hi }).ToList()).Id, Pick(new[] { r2, rAss, rAss }), 1);
                if (rnd.NextDouble() < 0.15) Part(app, Pick(seniors.Except(new[] { hi }).ToList()).Id, rSup, 2);
                if (status != stDone) { if (rnd.NextDouble() < 0.5) Mat(app, "Radifocus Introducer II", "8F", usPlan, lot: null); continue; }

                Mat(app, "Radifocus Introducer II", tcode == "DSA" ? "5F" : "8F", usUsed);
                switch (tcode)
                {
                    case "MT":
                        Mat(app, Pick(new[] { "Neuron Max 088", "Benchmark 071" }), "90 cm", usUsed);
                        var asp = rnd.NextDouble();
                        if (asp < 0.75) Mat(app, Pick(new[] { "SOFIA Plus", "SOFIA Plus", "React 71", "Red 72" }), "131 cm", usUsed);
                        if (asp > 0.35) Mat(app, Pick(new[] { "Solitaire X", "Trevo NXT", "pRESET", "EmboTrap III" }), Pick(new[] { "4x20", "4x40", "6x40", "4x28" }), usUsed, rnd.Next(1, 3));
                        Mat(app, "Headway 17", "150 cm", usUsed);
                        if (rnd.NextDouble() < 0.4) Mat(app, "Angio-Seal VIP", "8F", usImpl);
                        Cv(app, "NIHSS (Aufnahme)", null, rnd.Next(4, 25));
                        Cv(app, "ASPECTS", null, rnd.Next(5, 11));
                        Cv(app, "Verschlusslokalisation", Pick(new[] { "M1", "M1", "M2", "ICA", "Carotis-T", "BA", "Tandem" }));
                        Cv(app, "Rekanalisationsergebnis (eTICI)", Pick(new[] { "3", "2c", "2b67", "2b50", "2a", "0" }));
                        Cv(app, "Anzahl Thrombektomieversuche", null, rnd.Next(1, 5));
                        Cv(app, "Technischer Erfolg", rnd.NextDouble() < 0.85 ? "ja" : "nein");
                        break;
                    case "Coil":
                        Mat(app, "Headway 17", "150 cm", usUsed);
                        Mat(app, Pick(new[] { "Target 360", "Axium Prime", "MicroPlex HydroSoft" }), Pick(new[] { "4x8", "3x6", "5x10" }), usImpl, rnd.Next(2, 7));
                        if (rnd.NextDouble() < 0.3) Mat(app, "Scepter C", "4x10", usUsed);
                        if (rnd.NextDouble() < 0.1) Mat(app, "Target 360", "2x4", usNot);
                        Cv(app, "Aneurysmagröße", null, Math.Round(3 + rnd.NextDouble() * 9, 1));
                        Cv(app, "Aneurysmalokalisation", Pick(new[] { "ACom", "MCA-Bifurkation", "Basilariskopf", "PCom" }));
                        break;
                    case "FD":
                        Mat(app, Pick(new[] { "Phenom 21", "Headway 17" }), "160 cm", usUsed);
                        Mat(app, Pick(new[] { "Pipeline Vantage", "FRED X", "p64 MW HPC", "DERIVO 2heal", "Surpass Evolve" }), Pick(new[] { "4.0x18", "3.5x16", "4.5x20" }), usImpl);
                        if (rnd.NextDouble() < 0.25) Mat(app, "Target 360", "5x10", usImpl, 2);
                        Cv(app, "Aneurysmagröße (FD)", null, Math.Round(4 + rnd.NextDouble() * 14, 1));
                        break;
                    case "MMA":
                        Mat(app, "Headway 17", "150 cm", usUsed);
                        if (rnd.NextDouble() < 0.6) { Mat(app, Pick(new[] { "Onyx 18", "Squid 12" }), "1.5 ml", usUsed); }
                        else Mat(app, "Embosphere", "300-500 µm", usUsed);
                        Cv(app, "Seite", Pick(new[] { "links", "rechts", "beidseits" }));
                        break;
                    case "CAS":
                        Mat(app, Pick(new[] { "Casper Rx", "Carotid Wallstent" }), Pick(new[] { "8x30", "7x20", "9x30" }), usImpl);
                        break;
                    case "AVM":
                        Mat(app, "Phenom 21", "160 cm", usUsed);
                        Mat(app, Pick(new[] { "Onyx 18", "Onyx 34", "PHIL 25%" }), "1.5 ml", usUsed, rnd.Next(1, 4));
                        break;
                    case "TE":
                        Mat(app, "Headway 17", "150 cm", usUsed);
                        Mat(app, "Embosphere", "300-500 µm", usUsed, rnd.Next(1, 3));
                        break;
                    case "ICS":
                        Mat(app, Pick(new[] { "Neuroform Atlas", "Credo Heal" }), "3.0x15", usImpl);
                        break;
                }
            }
            if (weekend) continue;
            // CT- und MRT-Untersuchungen
            foreach (var (area, labels, n) in new[] { (ct, new[] { "CT nativ", "CT nativ + KM", "CT Angio", "CT Perfusion", "CT Kontrolle" }, rnd.Next(3, 6)), (mrt, new[] { "MRT Schädel", "MRT Angio", "MRT Perfusion", "MRT Kontrolle", "MRT Wirbelsäule" }, rnd.Next(3, 6)) })
            {
                for (int k = 0; k < n; k++)
                {
                    var pt = Pick(patients);
                    long status = past ? (rnd.NextDouble() < 0.04 ? stCanc : stDone) : d == today ? Pick(new[] { stRun, stPlan, stConf, stOpen, stDone }) : Pick(new[] { stPlan, stConf, stOpen });
                    var r = Pick(staff);
                    c.Execute(@"INSERT INTO appointments(date,time,duration_planned,workarea_id,patient_id,kind,exam_label,station_id,status_id,itn,staff_text,responsible_staff_id,created_at,created_by)
                        VALUES(@d,@t,30,@w,@p,'exam',@lab,@st,@status,0,@stx,@resp,@now,'demo')",
                        new { d = Iso(d), t = $"{8 + k * 1 + (area == mrt ? 0 : 0):00}:{(area == mrt ? 30 : 0):00}", w = area, p = pt.id, lab = Pick(labels), st = pt.station, status, stx = "MTA, " + r.ShortCode, resp = r.Id, now }, tx);
                }
            }
        }
        // Aufklärungen für zukünftige/heutige Interventionen
        foreach (var a in c.Query<(long id, string date, long? pid, long? st, long? cs)>("SELECT id, date, patient_id, station_id, consent_status_id FROM appointments WHERE kind='intervention' AND date>=@t AND urgency_id<>@nf", new { t = Iso(today.AddDays(-1)), nf = uNf }, tx).ToList())
        {
            var dd = DateOnly.ParseExact(a.date, "yyyy-MM-dd").AddDays(-1);
            if (dd < today) dd = today;
            var label = c.ExecuteScalar<string>("SELECT group_concat(type_name, ' + ') FROM procedures WHERE appointment_id=@id", new { a.id }, tx);
            c.Execute(@"INSERT INTO consents(date,time,patient_id,appointment_id,station_id,planned_intervention,workarea_id,staff_id,status_id,category_id,created_at,created_by)
                VALUES(@d,@t,@p,@a,@st,@lab,@w,@s,@cs,@cat,@now,'demo')",
                new { d = Iso(dd), t = $"{rnd.Next(8, 16):00}:{rnd.Next(0, 4) * 15:00}", p = a.pid, a = a.id, st = a.st, lab = label, w = dsa, s = Pick(staff).Id, cs = a.cs ?? csOpen, cat = L(Cat.ConsentCategory, "Interventionsaufklärung"), now }, tx);
        }

        // Dienstplan: 24/7-Hintergrunddienst und Dienstarzt für -2 bis +2 Monate
        long hd = LS(Cat.DutyType, "HD"), da = LS(Cat.DutyType, "DA"), urlaub = LS(Cat.DutyType, "U");
        var dfrom = new DateOnly(today.Year, today.Month, 1).AddMonths(-2);
        var dto = dfrom.AddMonths(5).AddDays(-1);
        int idx = 0;
        for (var d = dfrom; d <= dto; d = d.AddDays(1), idx++)
        {
            var hdStaff = seniors[(idx / 7) % seniors.Count];
            c.Execute("INSERT INTO duties(date,staff_id,duty_type_id,created_at,created_by) VALUES(@d,@s,@t,@now,'demo')", new { d = Iso(d), s = hdStaff.Id, t = hd, now }, tx);
            if (!DateUtil.IsWeekend(d))
                c.Execute("INSERT INTO duties(date,staff_id,duty_type_id,created_at,created_by) VALUES(@d,@s,@t,@now,'demo')", new { d = Iso(d), s = staff[5 + idx % 3].Id, t = da, now }, tx);
            if (idx % 29 < 5 && !DateUtil.IsWeekend(d))
                c.Execute("INSERT INTO duties(date,staff_id,duty_type_id,created_at,created_by) VALUES(@d,@s,@t,@now,'demo')", new { d = Iso(d), s = staff[7].Id, t = urlaub, now }, tx);
        }

        // Aufgaben
        var pr = md.Of(Cat.Priority).ToList(); var ts = md.Of(Cat.TaskStatus).ToList();
        var tasks = new[]
        {
            ("Jahresbericht Neuroradiologie vorbereiten", "Interventionsstatistik und Materialbericht", 20, 0, "yearly"),
            ("Wartungstermin Angiographieanlage abstimmen", "Mit Medizintechnik und Hersteller", 5, 1, null),
            ("SOP Thrombektomie aktualisieren", "Neue Leitlinie einarbeiten", -3, 0, null),
            ("Dienstplan Februar erstellen", null, 12, 1, "monthly"),
            ("Materialvorlagen Flow-Diverter prüfen", "Mit Einkauf abgleichen", 30, 2, null),
            ("Fortbildung NV-Board organisieren", null, 9, 1, null),
            ("Strahlenschutzunterweisung MTRA", "Jährliche Unterweisung", -10, 0, "yearly"),
            ("Qualitätszirkel: Komplikationskonferenz", null, 2, 1, "monthly"),
        };
        foreach (var (title, desc, due, prio, rec) in tasks)
        {
            var tid = Insert(@"INSERT INTO tasks(title,description,priority_id,created_date,due_date,status_id,followup_date,recurrence,created_at,created_by)
                VALUES(@title,@desc,@prio,@cd,@due,@st,@fu,@rec,@now,'demo')",
                new { title, desc, prio = pr[prio].Id, cd = Iso(today.AddDays(-14)), due = Iso(today.AddDays(due)), st = ts[due < 0 ? 1 : 0].Id, fu = due > 7 ? Iso(today.AddDays(due - 5)) : null, rec, now });
            c.Execute("INSERT INTO task_assignees(task_id,staff_id) VALUES(@tid,@s)", new { tid, s = Pick(seniors).Id }, tx);
        }
        // Wochenplan (fiktiv): aktuelle und folgende Kalenderwoche aus der Standardvorlage anlegen und typisch befüllen
        var tpl = c.ExecuteScalar<long?>("SELECT id FROM wp_templates ORDER BY is_default DESC, id LIMIT 1", transaction: tx);
        if (tpl != null)
        {
            var docs = staff.Select(s => s.ShortCode!).ToList();
            string D(int i) => docs.Count == 0 ? "Dr. ?" : docs[i % docs.Count];
            for (int wk = 0; wk < 2; wk++)
            {
                var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7) + 7 * wk);
                var dt = monday.ToDateTime(TimeOnly.MinValue);
                int y = System.Globalization.ISOWeek.GetYear(dt), w = System.Globalization.ISOWeek.GetWeekOfYear(dt);
                var wid = c.ExecuteScalar<long>("INSERT INTO wp_weeks(id,iso_year,iso_week,template_id,template_name,created_at,created_by) VALUES(neos_detid('wpw', @y, @w),@y,@w,@tpl,'Standard Neuroradiologie',@now,'demo'); SELECT last_insert_rowid();", new { y, w, tpl, now }, tx);
                c.Execute(@"INSERT INTO wp_rows(id,week_id,sort_order,group_label,label,time_text,color,icon,min_height,row_key,created_at,created_by)
                    SELECT neos_detid('wpr', @wid, id),@wid,sort_order,group_label,label,time_text,color,icon,min_height,row_key,@now,'demo' FROM wp_template_rows WHERE template_id=@tpl ORDER BY sort_order", new { wid, tpl, now }, tx);
                var rowIds = c.Query<(long id, string key)>("SELECT id, row_key FROM wp_rows WHERE week_id=@wid", new { wid }, tx).ToDictionary(x => x.key, x => x.id);
                void Cell(string key, int day, string text)
                {
                    if (rowIds.TryGetValue(key, out var rid))
                        c.Execute("INSERT INTO wp_cells(id,row_id,day,text,source,created_at,created_by,modified_at,modified_by) VALUES(neos_detid('wpc', @rid, @day),@rid,@day,@text,'manual',@now,'demo',@now,'demo')", new { rid, day, text, now }, tx);
                }
                for (int d = 0; d < 5; d++)
                {
                    int o = d + wk * 5;
                    Cell("ctmrt", d, $"{D(o)} / {D(o + 3)}");
                    Cell("dsa", d, $"{D(o + 1)}\nAufkl.: {D(o + 4)}");
                    Cell("supervision", d, D(o + 2));
                    Cell("programm", d, d == 2 ? "Elektivprogramm Aneurysmen" : d == 4 ? "Kontroll-DSA" : "Elektivprogramm");
                    Cell("aufklaerungen", d, $"{D(o + 4)} (ab 14:00)");
                    Cell("hintergrund", d, D(o + 5));
                    Cell("dienstarzt", d, D(o + 6));
                }
                Cell("nvboard", 1, "Stroke-/Aneurysma-Fälle"); Cell("nvboard", 3, "komplexe Fälle");
                Cell("tumorboard", 2, "Tumorboard (Meningeome)");
                Cell("ikneuro", 0, "IK Neurologie 15:30–16:00"); Cell("ikneuro", 3, "IK Neurologie 15:30–16:00");
                Cell("sprechstunde", 1, D(wk + 1)); Cell("sprechstunde", 3, D(wk + 2));
                Cell("sonstiges1", 4, wk == 0 ? "Wartung Angiographieanlage 13:00" : "Fortbildung Flow-Diverter 14:00");
            }
        }
        c.Execute("UPDATE settings SET value='test' WHERE key='data_mode'", transaction: tx);
    }

    private static double NextGauss(Random r)
    {
        var u1 = 1.0 - r.NextDouble(); var u2 = 1.0 - r.NextDouble();
        return Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Sin(2.0 * Math.PI * u2);
    }
}
