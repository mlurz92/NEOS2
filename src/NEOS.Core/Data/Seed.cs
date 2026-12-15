using Dapper;
using Microsoft.Data.Sqlite;
using NEOS.Core.Models;
using NEOS.Core.Util;

namespace NEOS.Core.Data;

/// <summary>Initiale Konfiguration (Stammdaten, Vorlagen, Benutzer). Wird nur bei leerer Datenbank ausgeführt.</summary>
public static class Seed
{
    /// <summary>
    /// Erststart-Passwörter werden zufällig erzeugt (keine im Quellcode hinterlegten Zugangsdaten) und einmalig angezeigt.
    /// Nur für automatisierte Tests kann über die Umgebungsvariable NEOS_TEST_PASSWORD ein festes Passwort vorgegeben werden.
    /// </summary>
    public static string NewInitialPassword()
    {
        var fixedPw = Environment.GetEnvironmentVariable("NEOS_TEST_PASSWORD");
        if (!string.IsNullOrEmpty(fixedPw)) return fixedPw;
        const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnpqrstuvwxyz23456789";
        var b = System.Security.Cryptography.RandomNumberGenerator.GetBytes(14);
        var chars = b.Select(x => alphabet[x % alphabet.Length]).ToArray();
        return $"{new string(chars, 0, 4)}-{new string(chars, 4, 5)}-{new string(chars, 9, 5)}";
    }

    /// <summary>Beim letzten Erststart erzeugte Zugangsdaten (Benutzer, Passwort, Änderungspflicht) zur einmaligen Anzeige.</summary>
    public static List<(string user, string password, bool mustChange)> LastCredentials { get; } = new();

    public static bool IsEmpty(SqliteConnection c) => c.ExecuteScalar<long>("SELECT count(*) FROM lookups") == 0;

    public static void Run(SqliteConnection c, SqliteTransaction tx, bool withTestUsers)
    {
        var now = DateUtil.NowIso();
        long L(string cat, string name, string? sc = null, string? color = null, string? tc = null, int flags = 0, string? extra = null, string? icon = null)
        {
            var so = c.ExecuteScalar<long>("SELECT COALESCE(max(sort_order),0)+10 FROM lookups WHERE category=@cat", new { cat }, tx);
            return c.ExecuteScalar<long>(@"INSERT INTO lookups(category,name,short_code,color,text_color,icon,sort_order,flags,extra,created_at,created_by)
                VALUES(@cat,@name,@sc,@color,@tc,@icon,@so,@flags,@extra,@now,'system'); SELECT last_insert_rowid();", new { cat, name, sc, color, tc, icon, so, flags, extra, now }, tx);
        }
        const int F_Perf = 1, F_Canc = 2, F_Emerg = 4, F_Abs = 8, F_Excl = 16, F_Req = 32, F_Itn = 64, F_Done = 128, F_Run = 256, F_Show = 512, F_Pend = 1024, F_Impl = 2048, F_Used = 4096, F_Plan = 8192, F_Main = 16384, F_Sup = 32768, F_Ass = 65536;

        // Stationen (Farben gemäß Vorlage)
        L(Cat.Station, "Stroke Unit", "Stroke", "#F9C9CE", "#A61B29");
        L(Cat.Station, "Neurochirurgie", "NCH", "#FBE38E", "#6B5200");
        L(Cat.Station, "Normalstation", "Normal", "#DDE1E7", "#3B4656");
        L(Cat.Station, "Intensivstation", "Intensiv", "#BCD5F5", "#163F78");
        L(Cat.Station, "Onkologie", "Onko", "#C4E8C5", "#1E5E25");
        L(Cat.Station, "Neurologie", "Neuro", "#E3D4F4", "#4B2A7A");
        L(Cat.Station, "Ambulant", "Amb.", "#D6EEF0", "#1D5960");

        // Status
        L(Cat.Status, "Geplant", "geplant", "#A7CBF3", "#123E73", F_Plan);
        L(Cat.Status, "Bestätigt", "bestätigt", "#F4A340", "#FFFFFF");
        L(Cat.Status, "Läuft", "läuft", "#46A84C", "#FFFFFF", F_Run);
        L(Cat.Status, "Offen", "offen", "#CDD3DB", "#2D3746", F_Pend);
        L(Cat.Status, "Erledigt", "erledigt", "#2E8B3A", "#FFFFFF", F_Perf);
        L(Cat.Status, "Abgesagt", "abgesagt", "#E04848", "#FFFFFF", F_Canc);
        L(Cat.Status, "Verschoben", "verschoben", "#B9A5E0", "#2E1A5C");

        // Arbeitsbereiche: reale Ausstattung (1 biplane DSA, 1 CT, 1 MRT)
        var dsa = L(Cat.Workarea, "DSA", "DSA", "#1F5FA8", null, F_Show, "kind=dsa", "angio");
        var ct = L(Cat.Workarea, "CT", "CT", "#1F5FA8", null, F_Show, "kind=ct", "ct");
        var mrt = L(Cat.Workarea, "MRT", "MRT", "#1F5FA8", null, F_Show, "kind=mrt", "mrt");

        foreach (var r in new[] { "Aufklärungsraum", "Station", "Ambulanz", "Befundung" }) L(Cat.Room, r);
        foreach (var m in new[] { "DSA (biplan)", "CT", "MRT", "Sonographie" }) L(Cat.Modality, m);
        foreach (var e in new[] { "CT nativ", "CT nativ + KM", "CT Angio", "CT Perfusion", "CT Kontrolle", "MRT Schädel", "MRT Angio", "MRT Perfusion", "MRT Kontrolle", "MRT Wirbelsäule", "Diagnostische DSA", "DSA Verlauf", "Myelographie" })
            L(Cat.Exam, e);

        // Interventionsarten
        foreach (var (n, sc) in new[] { ("Mechanische Thrombektomie", "MT"), ("Diagnostische DSA", "DSA"), ("Aneurysma-Coiling", "Coil"), ("Flow-Diverter-Implantation", "FD"),
                     ("Intrakranielle Stentimplantation", "ICS"), ("Karotisstenting", "CAS"), ("AVM-Embolisation", "AVM"), ("AVF-Embolisation", "AVF"),
                     ("MMA-Embolisation", "MMA"), ("Tumorembolisation", "TE"), ("Intrasakkuläre Device-Implantation", "WEB"), ("Ballon-Angioplastie", "PTA"),
                     ("Intraarterielle Spasmolyse", "Spasmo"), ("Weitere Intervention", "Sonst.") })
            L(Cat.InterventionType, n, sc, null, null, 0, null, "catheter");

        // Beteiligungsrollen
        L(Cat.Role, "Hauptinterventionalist", "HI", "#1F5FA8", null, F_Main);
        L(Cat.Role, "Zweiter Interventionalist", "2.I", null, null, 0);
        L(Cat.Role, "Assistierender Arzt", "Ass", null, null, F_Ass);
        L(Cat.Role, "Supervisor", "Sup", null, null, F_Sup);
        L(Cat.Role, "Diagnostisch tätiger Arzt", "Diag", null, null, 0);
        L(Cat.Role, "Weitere Beteiligte", "Weit.", null, null, 0);

        L(Cat.Anesthesia, "Keine", "–");
        L(Cat.Anesthesia, "Lokalanästhesie", "LA");
        L(Cat.Anesthesia, "Analgosedierung", "AS");
        L(Cat.Anesthesia, "Intubationsnarkose (ITN)", "ITN", null, null, F_Itn);

        L(Cat.Urgency, "Elektiv", "elektiv", "#DDE6F2", "#2D3746");
        L(Cat.Urgency, "Dringlich", "dringlich", "#FFE0B2", "#7A4100");
        L(Cat.Urgency, "Notfall", "Notfall", "#F8C4C4", "#9B1C1C", F_Emerg);

        L(Cat.ConsentStatus, "Offen", "offen", "#CDD3DB", "#2D3746", F_Pend);
        L(Cat.ConsentStatus, "Geplant", "geplant", "#A7CBF3", "#123E73", F_Plan);
        L(Cat.ConsentStatus, "Erledigt", "erledigt", "#2E8B3A", "#FFFFFF", F_Done);
        L(Cat.ConsentStatus, "Nicht erforderlich", "n. erf.", "#E5E8EC", "#3B4656", F_Done);
        L(Cat.ConsentStatus, "Notfall – nicht möglich", "Notfall", "#F8C4C4", "#9B1C1C", F_Done);

        foreach (var k in new[] { "Interventionsaufklärung", "Diagnostische DSA", "Narkose (Anästhesie)", "Kontrastmittel/CT/MRT" }) L(Cat.ConsentCategory, k);

        L(Cat.Priority, "Hoch", "hoch", "#E04848", "#FFFFFF");
        L(Cat.Priority, "Mittel", "mittel", "#F4A340", "#FFFFFF");
        L(Cat.Priority, "Niedrig", "niedrig", "#7FBF7F", "#FFFFFF");

        L(Cat.TaskStatus, "Offen", "offen", "#CDD3DB", "#2D3746", F_Pend);
        L(Cat.TaskStatus, "In Bearbeitung", "in Arbeit", "#A7CBF3", "#123E73");
        L(Cat.TaskStatus, "Wartet", "wartet", "#F7D98B", "#5C4300");
        L(Cat.TaskStatus, "Erledigt", "erledigt", "#2E8B3A", "#FFFFFF", F_Done);

        // Dienstlinien (Extra: row=Zeilenschlüssel des Wochenplans; Zeiten)
        L(Cat.DutyType, "Hintergrunddienst interventionell (24/7)", "HD", "#1F5FA8", "#FFFFFF", F_Excl | F_Req, "row=hintergrund;start=07:30;end=07:30");
        L(Cat.DutyType, "Dienstarzt NRAD (2718)", "DA", "#5B8FD0", "#FFFFFF", F_Excl, "row=dienstarzt;start=07:30;end=16:00");
        L(Cat.DutyType, "Rufbereitschaft", "RB", "#9CC3EE", "#123E73", 0, "start=16:00;end=07:30");
        L(Cat.DutyType, "Spätdienst", "SD", "#B9D7F5", "#123E73", 0, "start=12:00;end=20:30");
        L(Cat.DutyType, "Urlaub", "U", "#C4E8C5", "#1E5E25", F_Abs);
        L(Cat.DutyType, "Krank", "K", "#F9C9CE", "#A61B29", F_Abs);
        L(Cat.DutyType, "Fortbildung", "FB", "#F7D98B", "#5C4300", F_Abs);
        L(Cat.DutyType, "Freizeitausgleich", "F", "#E5E8EC", "#3B4656", F_Abs);

        // Material: Verwendungsstatus
        L(Cat.UsageStatus, "Geplant", "geplant", "#A7CBF3", "#123E73", F_Plan);
        L(Cat.UsageStatus, "Geöffnet", "geöffnet", "#F7D98B", "#5C4300");
        L(Cat.UsageStatus, "Verwendet", "verwendet", "#46A84C", "#FFFFFF", F_Used);
        L(Cat.UsageStatus, "Implantiert", "implantiert", "#1F5FA8", "#FFFFFF", F_Used | F_Impl);
        L(Cat.UsageStatus, "Nicht verwendet", "nicht verw.", "#CDD3DB", "#2D3746");

        var cats = new Dictionary<string, long>();
        foreach (var k in new[] { "Flow-Diverter", "Intrakranielle Stents", "Extrakranielle Stents", "Stent-Retriever", "Aspirationskatheter", "Führungskatheter",
                     "Intermediate-Katheter", "Mikrokatheter", "Führungsdrähte", "Coils", "Ballonkatheter", "Intrasakkuläre Devices", "Flüssige Embolisate",
                     "Embolisationspartikel", "Gefäßverschlusssysteme", "Schleusen", "Sonstige Materialien" })
            cats[k] = L(Cat.DeviceCategory, k);
        var man = new Dictionary<string, long>();
        foreach (var k in new[] { "Medtronic", "Stryker", "MicroVention", "Penumbra", "Cerenovus", "Balt", "phenox", "Acandis", "Rapid Medical", "Terumo", "Boston Scientific", "Merit Medical", "Asahi Intecc", "Abbott", "B. Braun", "Cook Medical" })
            man[k] = L(Cat.Manufacturer, k);
        foreach (var k in new[] { "Shield Technology", "HPC (Hydrophilic Polymer Coating)", "X Technology", "HEAL", "unbeschichtet", "hydrophil" }) L(Cat.Coating, k);

        // Materialstammdaten (Beispielkatalog – vor Produktivbetrieb durch die Klinik zu prüfen)
        void Prod(string name, string m, string cat, string? model = null, string? sizes = null, string? aliases = null, string? coating = null, string? comp = null, string? gen = null, string? inner = null, string? outer = null, string? props = null, bool fav = false, string? refNo = null)
            => c.Execute(@"INSERT INTO products(name,manufacturer_id,category_id,model,sizes,ref_no,aliases,coating,composition,generation,inner_diameter,outer_diameter,properties,favorite,notes,created_at,created_by)
                VALUES(@name,@m,@cat,@model,@sizes,@refNo,@aliases,@coating,@comp,@gen,@inner,@outer,@props,@fav,'Beispiel-Stammdatum – Angaben vor Produktivbetrieb prüfen',@now,'system')",
                new { name, m = man[m], cat = cats[cat], model, sizes, refNo, aliases, coating, comp, gen, inner, outer, props, fav = fav ? 1 : 0, now }, tx);
        Prod("SOFIA Plus", "MicroVention", "Aspirationskatheter", "6F", "125 cm; 131 cm", "Sofia;SOFIA 6F", inner: "0.070", outer: "0.0825", fav: true);
        Prod("SOFIA 5F", "MicroVention", "Intermediate-Katheter", "5F", "115 cm; 125 cm", "Sofia 5", inner: "0.055", outer: "0.068");
        Prod("React 71", "Medtronic", "Aspirationskatheter", "71", "132 cm", "React", inner: "0.071", fav: true);
        Prod("Red 72", "Penumbra", "Aspirationskatheter", "72", "132 cm", "RED72", inner: "0.072");
        Prod("Solitaire X", "Medtronic", "Stent-Retriever", null, "4x20; 4x40; 6x24; 6x40", "Solitaire", fav: true);
        Prod("Trevo NXT", "Stryker", "Stent-Retriever", "ProVue", "3x32; 4x28; 4x41; 6x37", "Trevo", fav: true);
        Prod("pRESET", "phenox", "Stent-Retriever", null, "3x20; 4x20; 6x30", "Preset");
        Prod("EmboTrap III", "Cerenovus", "Stent-Retriever", null, "5x22; 5x37; 6.5x45", "Embotrap");
        Prod("Pipeline Vantage", "Medtronic", "Flow-Diverter", null, "3.0x14; 3.5x16; 4.0x18; 4.5x20", "PED;Pipeline", coating: "Shield Technology", gen: "4. Generation", fav: true);
        Prod("FRED X", "MicroVention", "Flow-Diverter", null, "3.5x14; 4.0x17; 4.5x20; 5.0x26", "FRED", coating: "X Technology");
        Prod("p48 MW HPC", "phenox", "Flow-Diverter", null, "2.5x12; 3.0x15", "p48", coating: "HPC (Hydrophilic Polymer Coating)");
        Prod("p64 MW HPC", "phenox", "Flow-Diverter", null, "3.5x15; 4.0x18; 4.5x21", "p64", coating: "HPC (Hydrophilic Polymer Coating)");
        Prod("DERIVO 2heal", "Acandis", "Flow-Diverter", null, "3.5x15; 4.0x20; 4.5x25", "Derivo;Derivo 2 heal", coating: "HEAL", gen: "2. Generation");
        Prod("Surpass Evolve", "Stryker", "Flow-Diverter", null, "3.25x12; 4.0x17; 4.5x20", "Surpass");
        Prod("Neuroform Atlas", "Stryker", "Intrakranielle Stents", null, "3.0x15; 4.0x21; 4.5x24", "Atlas");
        Prod("Credo Heal", "Acandis", "Intrakranielle Stents", null, "3.0x15; 4.0x20", "Credo", coating: "HEAL");
        Prod("Casper Rx", "MicroVention", "Extrakranielle Stents", null, "7x20; 8x30; 9x30", "Casper");
        Prod("Carotid Wallstent", "Boston Scientific", "Extrakranielle Stents", null, "7x30; 8x29; 9x40", "Wallstent");
        Prod("Onyx 18", "Medtronic", "Flüssige Embolisate", null, "1.5 ml", "Onyx", comp: "Ethylen-Vinylalkohol-Copolymer (EVOH)", props: "Viskosität=18", fav: true);
        Prod("Onyx 34", "Medtronic", "Flüssige Embolisate", null, "1.5 ml", "Onyx", comp: "Ethylen-Vinylalkohol-Copolymer (EVOH)", props: "Viskosität=34");
        Prod("Squid 12", "Balt", "Flüssige Embolisate", null, "1.5 ml", "Squid", comp: "EVOH", props: "Viskosität=12");
        Prod("PHIL 25%", "MicroVention", "Flüssige Embolisate", null, "1 ml", "PHIL", comp: "PHIL-Copolymer");
        Prod("Embosphere", "Merit Medical", "Embolisationspartikel", null, "100-300 µm; 300-500 µm; 500-700 µm", "Microspheres", comp: "Trisacryl-Gelatine", props: "Partikelgröße=300-500 µm");
        Prod("Target 360", "Stryker", "Coils", null, "3x6; 4x8; 5x10; 6x15", "Target", fav: true);
        Prod("Axium Prime", "Medtronic", "Coils", null, "2x4; 3x6; 4x8", "Axium");
        Prod("MicroPlex HydroSoft", "MicroVention", "Coils", null, "2x3; 3x6; 4x8", "Hydrosoft;MicroPlex", coating: "hydrophil");
        Prod("WEB 17", "MicroVention", "Intrasakkuläre Devices", null, "5x3; 6x4; 7x5", "WEB");
        Prod("Headway 17", "MicroVention", "Mikrokatheter", null, "150 cm", "Headway", inner: "0.017");
        Prod("Phenom 21", "Medtronic", "Mikrokatheter", null, "160 cm", "Phenom", inner: "0.021");
        Prod("Scepter C", "MicroVention", "Ballonkatheter", null, "4x10; 4x15; 4x20", "Scepter");
        Prod("Neuron Max 088", "Penumbra", "Führungskatheter", null, "80 cm; 90 cm", "Neuron Max", inner: "0.088");
        Prod("Benchmark 071", "Penumbra", "Führungskatheter", null, "95 cm; 105 cm", "Benchmark", inner: "0.071");
        Prod("Synchro 2", "Stryker", "Führungsdrähte", null, "0.014 x 200 cm; 0.014 x 300 cm", "Synchro");
        Prod("Traxcess 14", "MicroVention", "Führungsdrähte", null, "0.014 x 200 cm", "Traxcess");
        Prod("Angio-Seal VIP", "Terumo", "Gefäßverschlusssysteme", null, "6F; 8F", "Angioseal");
        Prod("Radifocus Introducer II", "Terumo", "Schleusen", null, "5F; 6F; 8F", "Schleuse", fav: true);

        // Produktspezifische Merkmale (strukturiert, filterbar)
        void Cf(string module, long? scope, string name, string type, string? unit = null, string? options = null, int sort = 0, string? desc = null)
            => c.Execute(@"INSERT INTO custom_fields(module,scope_id,name,description,field_type,unit,options,sort_order,created_at,created_by) VALUES(@module,@scope,@name,@desc,@type,@unit,@options,@sort,@now,'system')",
                new { module, scope, name, desc, type, unit, options, sort, now }, tx);
        Cf("material", cats["Flüssige Embolisate"], "Viskosität", "decimal", "cSt", sort: 10);
        Cf("material", cats["Flüssige Embolisate"], "Injiziertes Volumen", "decimal", "ml", sort: 20);
        Cf("material", cats["Embolisationspartikel"], "Partikelgröße", "text", "µm", sort: 30);

        // Interventionsspezifische Zusatzfelder
        var mt = c.ExecuteScalar<long>("SELECT id FROM lookups WHERE category='intervention_type' AND short_code='MT'", transaction: tx);
        var coil = c.ExecuteScalar<long>("SELECT id FROM lookups WHERE category='intervention_type' AND short_code='Coil'", transaction: tx);
        var fd = c.ExecuteScalar<long>("SELECT id FROM lookups WHERE category='intervention_type' AND short_code='FD'", transaction: tx);
        var mma = c.ExecuteScalar<long>("SELECT id FROM lookups WHERE category='intervention_type' AND short_code='MMA'", transaction: tx);
        Cf("intervention", null, "Gefäßlokalisation", "text", sort: 10);
        Cf("intervention", null, "Seite", "choice", options: "links;rechts;beidseits;Mittellinie", sort: 20);
        Cf("intervention", null, "Technischer Erfolg", "choice", options: "ja;nein;teilweise", sort: 30);
        Cf("intervention", null, "Komplikationen", "text", sort: 40);
        Cf("intervention", mt, "Verschlusslokalisation", "choice", options: "ICA;Carotis-T;M1;M2;M3;A1;A2;BA;VA;P1;P2;Tandem", sort: 100);
        Cf("intervention", mt, "NIHSS (Aufnahme)", "int", sort: 110);
        Cf("intervention", mt, "ASPECTS", "int", sort: 120);
        Cf("intervention", mt, "Rekanalisationsergebnis (eTICI)", "choice", options: "0;1;2a;2b50;2b67;2c;3", sort: 130);
        Cf("intervention", mt, "Anzahl Thrombektomieversuche", "int", sort: 140);
        Cf("intervention", mt, "Zeitpunkt Leistenpunktion", "time", sort: 150);
        Cf("intervention", mt, "Zeitpunkt Rekanalisation", "time", sort: 160);
        Cf("intervention", coil, "Aneurysmalokalisation", "text", sort: 200);
        Cf("intervention", coil, "Aneurysmagröße", "decimal", "mm", sort: 210);
        Cf("intervention", fd, "Aneurysmalokalisation (FD)", "text", sort: 220);
        Cf("intervention", fd, "Aneurysmagröße (FD)", "decimal", "mm", sort: 230);
        Cf("intervention", null, "Klinisches Ergebnis (mRS 90 d)", "choice", options: "0;1;2;3;4;5;6", sort: 300);
        Cf("intervention", null, "Angiographisches Follow-up", "text", sort: 310);
        c.Execute("UPDATE custom_fields SET min_value=0, max_value=42 WHERE name='NIHSS (Aufnahme)'", transaction: tx);
        c.Execute("UPDATE custom_fields SET min_value=0, max_value=10 WHERE name='ASPECTS'", transaction: tx);
        c.Execute("UPDATE custom_fields SET min_value=1, max_value=20 WHERE name='Anzahl Thrombektomieversuche'", transaction: tx);

        // Mitarbeiter (fiktiv – nur im Test-/Schulungsbestand; im Produktivbetrieb pflegt die Klinik ihr Personal selbst)
        void St(string name, string first, string title, string sc, string fn, int so)
            => c.Execute("INSERT INTO staff(name,first_name,title,short_code,function,sort_order,created_at,created_by) VALUES(@name,@first,@title,@sc,@fn,@so,@now,'system')", new { name, first, title, sc, fn, so, now }, tx);
        if (withTestUsers)
        {
        St("Meier", "Anna", "Dr.", "Dr. M.", "Oberärztin", 10);
        St("König", "Lukas", "Dr.", "Dr. K.", "Leitender Oberarzt", 20);
        St("Lindner", "Sophie", "Dr.", "Dr. L.", "Oberärztin", 30);
        St("Schubert", "Felix", "Dr.", "Dr. S.", "Facharzt", 40);
        St("Hartwig", "Clara", "Dr.", "Dr. H.", "Fachärztin", 50);
        St("Albrecht", "Jonas", "", "Dr. A.", "Assistenzarzt", 60);
        St("Bauer", "Mira", "", "Dr. B.", "Assistenzärztin", 70);
        St("Thiele", "Paul", "Dr.", "Dr. T.", "Facharzt", 80);
        St("MTRA-Team", "", "", "MTA", "MTRA", 90);
        St("Pflege-Team", "", "", "PF", "Pflege", 100);
        }

        // Wochenplan-Standardvorlage gemäß Pflichtenheft 15.3
        var tid = c.ExecuteScalar<long>("INSERT INTO wp_templates(name,is_default,created_at,created_by) VALUES('Standard Neuroradiologie',1,@now,'system'); SELECT last_insert_rowid();", new { now }, tx);
        int so = 0;
        void Row(string key, string label, string color, string icon, string? time = null, string? group = null)
            => c.Execute("INSERT INTO wp_template_rows(template_id,sort_order,group_label,label,time_text,color,icon,row_key,created_at,created_by) VALUES(@tid,@so,@group,@label,@time,@color,@icon,@key,@now,'system')",
                new { tid, so = (so += 10), group, label, time, color, icon, key, now }, tx);
        Row("ctmrt", "CT/MRT", "#DCEBFA", "scanner");
        Row("dsa", "Diagnostische DSA/Aufklärungen", "#DCEBFA", "catheter");
        Row("supervision", "Supervision CT/MRT/Angio", "#D3DDEA", "supervision");
        Row("programm", "Programm", "#FDE6CF", "calendar");
        Row("aufklaerungen", "Aufklärungen", "#FDE6CF", "chat");
        Row("nvboard", "Neurovaskuläres Board", "#DCF0D5", "board", "14:30–15:00");
        Row("tumorboard", "Tumorboard", "#FBF0C2", "board", "12:00–12:30");
        Row("ikneuro", "Interdisziplinäre Konferenz Neurologie", "#C8DAF3", "conference");
        Row("sprechstunde", "Neurovaskuläre Sprechstunde", "#FAD3A8", "stethoscope", "13:00–15:00");
        Row("hintergrund", "Hintergrunddienst interventionell", "#E8EBEF", "bell");
        Row("dienstarzt", "Dienstarzt NRAD (2718)", "#E1E4E9", "phone", null, "Sonstiges");
        Row("sonstiges1", "Fortbildung", "#E1E4E9", "note", null, "Sonstiges");
        Row("sonstiges2", "Technik / Wartung", "#E1E4E9", "note", null, "Sonstiges");
        Row("sonstiges3", "Sonstiges", "#E1E4E9", "note", null, "Sonstiges");
        Row("sonstiges4", "Sonstiges", "#E1E4E9", "note", null, "Sonstiges");
        Row("sonstiges5", "Sonstiges", "#E1E4E9", "note", null, "Sonstiges");
        Row("sonstiges6", "Sonstiges", "#E1E4E9", "note", null, "Sonstiges");

        // Wiederkehrende Einträge: als Beispiele angelegt, aber INAKTIV (Übernahme nur nach ausdrücklicher Aktivierung)
        void Rec(string key, int wd, string text) => c.Execute("INSERT INTO wp_recurring(row_key,weekday,text,interval_weeks,active,created_at,created_by) VALUES(@key,@wd,@text,1,0,@now,'system')", new { key, wd, text, now }, tx);
        Rec("nvboard", 1, "NV-Board (Stroke, Aneurysma)");
        Rec("nvboard", 3, "NV-Board (komplexe Fälle)");
        Rec("tumorboard", 2, "Tumorboard");
        Rec("ikneuro", 1, "IK Neurologie 15:30–16:00");
        Rec("ikneuro", 4, "IK Neurologie 15:30–16:00");

        // Einstellungen
        foreach (var (k, v) in new[]
                 {
                     ("clinic_name", "Klinik für Neuroradiologie"), ("hospital", "Klinikum St. Georg Leipzig"), ("location", "Leipzig"),
                     ("default_view", "overview"), ("work_start", "07:00"), ("work_end", "17:00"), ("font_scale", "1.0"),
                     ("autolock_minutes", "30"), ("backup_auto", "1"), ("backup_interval_hours", "24"), ("backup_time", "12:30"), ("backup_keep", "30"),
                     ("backup_dir", ""), ("paper", "A4"), ("csv_separator", ";"), ("print_logo", "1"), ("windows_login", "1"),
                     ("default_duration", "30"), ("poll_seconds", "3"), ("data_mode", withTestUsers ? "test" : "prod"),
                 })
            c.Execute("INSERT INTO settings(key,value,modified_by,modified_at) VALUES(@k,@v,'system',@now)", new { k, v, now }, tx);

        // Benutzer
        LastCredentials.Clear();
        void U(string username, string display, string? pos, string role, string pw, bool must, string? staffSc)
        {
            LastCredentials.Add((username, pw, must));
            var (h, s, it) = PasswordHasher.Hash(pw);
            var staff = staffSc is null ? null : c.ExecuteScalar<long?>("SELECT id FROM staff WHERE short_code=@sc", new { sc = staffSc }, tx);
            c.Execute(@"INSERT INTO users(username,display_name,position,staff_id,role,password_hash,password_salt,password_iter,must_change_password,created_at,created_by)
                VALUES(@username,@display,@pos,@staff,@role,@h,@s,@it,@must,@now,'system')", new { username, display, pos, staff, role, h, s, it, must = must ? 1 : 0, now }, tx);
        }
        U("admin", "Administrator", "Systemverwaltung", "admin", NewInitialPassword(), true, null);
            var testPw = NewInitialPassword();
        if (withTestUsers)
        {
            U("arzt", "Dr. med. A. Meier", "Oberärztin", "arzt", testPw, false, "Dr. M.");
            U("planung", "Planung Sekretariat", "Sekretariat", "planung", testPw, false, null);
            U("auswertung", "Auswertung (aggregiert)", "Wissenschaft", "auswertung", testPw, false, null);
            U("export", "Wissenschaftlicher Export", "Wissenschaft", "export", testPw, false, null);
            U("lesen", "Nur Lesezugriff", "Gast", "lesen", testPw, false, null);
        }
        _ = (dsa, ct, mrt, F_Perf, F_Canc, F_Emerg, F_Abs, F_Excl, F_Req, F_Itn, F_Done, F_Run, F_Show, F_Pend, F_Impl, F_Used, F_Plan, F_Main, F_Sup, F_Ass);
    }
}
