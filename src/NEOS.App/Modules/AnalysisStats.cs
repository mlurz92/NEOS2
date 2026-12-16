using System.Globalization;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using NEOS.App.Shell;
using NEOS.App.UI;
using NEOS.Core.Export;
using NEOS.Core.Models;
using NEOS.Core.Query;
using NEOS.Core.Util;

namespace NEOS.App.Modules;

public sealed partial class AnalysisModule
{
    static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-DE");
    static string P1(double? v) => v is null ? "–" : v.Value.ToString("0.0", De);

    // ======================================================================= Dimensionen

    sealed record IDim(string Key, string Label, Func<InterventionFact, IEnumerable<string?>> Values, bool Multi = false, bool Chrono = false);
    sealed record MDim(string Key, string Label, Func<MaterialFact, string?> Get);

    static IEnumerable<string?> One(string? s) => new[] { s };
    static IEnumerable<string?> Split(string? s) => string.IsNullOrWhiteSpace(s) ? new string?[] { null } : s.Split("; ", StringSplitOptions.RemoveEmptyEntries).Select(x => (string?)x.Trim());
    static string? AgeGroup(int? a) => a is null ? null : a < 18 ? "< 18" : a >= 90 ? "≥ 90" : $"{a / 10 * 10}–{a / 10 * 10 + 9}";
    static string? Quarter(string d) => d.Length >= 7 ? $"{d[..4]}-Q{(int.Parse(d.Substring(5, 2)) - 1) / 3 + 1}" : null;

    static readonly IDim[] IDims =
    {
        new("type", "Interventionsart", f => Split(f.Types), true),
        new("month", "Monat", f => One(f.Date.Length >= 7 ? f.Date[..7] : null), Chrono: true),
        new("quarter", "Quartal", f => One(Quarter(f.Date)), Chrono: true),
        new("year", "Jahr", f => One(f.Date.Length >= 4 ? f.Date[..4] : null), Chrono: true),
        new("weekday", "Wochentag", f => One(DateUtil.ParseDate(f.Date) is { } d ? DateUtil.WeekdayLong(d) : null)),
        new("sex", "Geschlecht", f => One(Stats.SexLabel(f.Sex) is { Length: > 0 } s ? s : null)),
        new("agegroup", "Altersgruppe", f => One(AgeGroup(f.Age)), Chrono: true),
        new("status", "Status", f => One(f.Status)),
        new("urgency", "Dringlichkeit", f => One(f.Urgency)),
        new("emergency", "Elektiv / Notfall", f => One(f.Emergency is null ? null : f.Emergency == 1 ? "Notfall" : "elektiv")),
        new("itn", "ITN", f => One(f.Itn is null ? null : f.Itn == 1 ? "ja" : "nein")),
        new("anesthesia", "Anästhesieverfahren", f => One(f.Anesthesia)),
        new("station", "Station", f => One(f.Station)),
        new("workarea", "Arbeitsbereich", f => One(f.Workarea)),
        new("main_operator", "Hauptinterventionalist", f => Split(f.MainOperator), true),
        new("responsible", "Verantwortlicher Arzt", f => One(f.Responsible)),
        new("diagnosis", "Diagnose", f => One(f.Diagnosis)),
    };

    static readonly MDim[] MDims =
    {
        new("product", "Produkt", m => m.Product), new("manufacturer", "Hersteller", m => m.Manufacturer), new("category", "Produktkategorie", m => m.Category),
        new("size", "Produktgröße", m => m.SizeText), new("diameter", "Durchmesser (mm)", m => m.Diameter?.ToString("0.##", De)), new("length", "Länge (mm)", m => m.Length?.ToString("0.##", De)),
        new("coating", "Oberflächenbeschichtung", m => m.Coating), new("generation", "Device-Generation", m => m.Generation),
        new("usage", "Verwendungsstatus", m => m.Usage), new("implanted", "Implantiert", m => m.Implanted == 1 ? "implantiert" : "nicht implantiert"),
    };

    static readonly (string key, string label, Func<InterventionFact, QueryResult, double?> get, string unit)[] Measures =
    {
        ("age", "Alter (Jahre)", (f, _) => f.Age, " J."),
        ("duration", "Interventionsdauer (min)", (f, _) => f.Duration, " min"),
        ("devices", "Devices je Intervention (Stück)", (f, r) => r.MaterialFacts.Where(m => m.InterventionId == f.Id && m.Consumed == 1).Sum(m => m.Quantity), ""),
    };

    /// <summary>Häufigkeiten: jede Einheit zählt je Ausprägung höchstens einmal; fehlende Werte separat (nie als 0).</summary>
    static List<FrequencyRow> Freq(IEnumerable<IEnumerable<string?>> units, bool chrono, IEnumerable<int>? weights = null)
    {
        var list = units.Select(u => u.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v!.Trim()).Distinct().ToList()).ToList();
        var w = weights?.ToList() ?? Enumerable.Repeat(1, list.Count).ToList();
        int total = w.Sum(), missing = list.Select((u, i) => u.Count == 0 ? w[i] : 0).Sum();
        var counts = new Dictionary<string, int>();
        for (int i = 0; i < list.Count; i++) foreach (var v in list[i]) counts[v] = counts.GetValueOrDefault(v) + w[i];
        var valid = total - missing;
        var rows = counts.Select(kv => new FrequencyRow { Value = kv.Key, Count = kv.Value, PercentValid = valid == 0 ? null : 100.0 * kv.Value / valid, PercentTotal = total == 0 ? 0 : 100.0 * kv.Value / total });
        var res = (chrono ? rows.OrderBy(r => r.Value, StringComparer.Ordinal) : rows.OrderByDescending(r => r.Count).ThenBy(r => r.Value, StringComparer.CurrentCulture)).ToList();
        if (missing > 0) res.Add(new FrequencyRow { Value = Stats.MissingLabel, Count = missing, PercentValid = null, PercentTotal = total == 0 ? 0 : 100.0 * missing / total, IsMissing = true });
        return res;
    }

    static Sheet FreqSheet(string name, string dimLabel, List<FrequencyRow> rows, string reference, bool multi)
    {
        var s = new Sheet
        {
            Name = name, Title = name, Headers = new() { dimLabel, "n", "% (gültige)", "% (alle)" }, Types = new() { "text", "num", "num", "num" },
            Subtitle = reference + (multi ? " Mehrfachnennung möglich – Summe der Prozentwerte kann 100 % übersteigen." : ""),
        };
        foreach (var r in rows) s.Rows.Add(new() { r.Value, r.Count.ToString(), r.PercentValid is { } p ? p.ToString("0.0", CultureInfo.InvariantCulture) : "–", r.PercentTotal.ToString("0.0", CultureInfo.InvariantCulture) });
        s.Rows.Add(new() { "Gesamt (Bezugsgröße)", rows.Where(r => true).Sum(r => r.Count).ToString() + (multi ? " Nennungen" : ""), null, null });
        return s;
    }

    static Sheet DescSheet(string name, string groupLabel, IEnumerable<(string group, Descriptive d)> groups, string reference)
    {
        var s = new Sheet
        {
            Name = name, Title = name, Subtitle = reference,
            Headers = new() { groupLabel, "n", "fehlend", "Mittelwert", "SD", "Median", "Q1", "Q3", "IQR", "Min", "Max" }, Types = Enumerable.Repeat("num", 11).ToList(),
        };
        s.Types[0] = "text";
        string? N(double? v) => v?.ToString("0.0", CultureInfo.InvariantCulture);
        foreach (var (g, d) in groups) s.Rows.Add(new() { g, d.N.ToString(), d.Missing.ToString(), N(d.Mean), N(d.Sd), N(d.Median), N(d.Q1), N(d.Q3), N(d.Iqr), N(d.Min), N(d.Max) });
        return s;
    }

    static Sheet KpiSheet(QueryResult r)
    {
        var k = r.Kpis;
        int sexN = k.Male + k.Female + k.Diverse + k.SexMissing;
        string Pc(int a, int b) => b == 0 ? "–" : (100.0 * a / b).ToString("0.0", De) + " %";
        var s = new Sheet { Name = "Kennzahlen", Title = "Kennzahlen", Subtitle = r.Description + " · " + k.Reference, Headers = new() { "Kennzahl", "Wert", "Bezugsgröße / Hinweis" } };
        void A(string a, string b, string? c = null) => s.Rows.Add(new() { a, b, c });
        A("Interventionen", k.Interventions.ToString("N0", De));
        A("Unterschiedliche Patienten", k.Patients.ToString("N0", De));
        A("Unterschiedliche Behandlungsfälle", k.Cases.ToString("N0", De), $"{k.InterventionsWithoutCase} Interventionen ohne Fallzuordnung");
        A("Männlich", $"{k.Male} ({Pc(k.Male, sexN)})", "Patienten");
        A("Weiblich", $"{k.Female} ({Pc(k.Female, sexN)})", "Patienten");
        A("Divers", $"{k.Diverse} ({Pc(k.Diverse, sexN)})", "Patienten");
        A("Geschlecht fehlend", $"{k.SexMissing} ({Pc(k.SexMissing, sexN)})", "Patienten");
        A("Alter", Stats.FormatDescriptive(k.Age, " J."), "Interventionen; Alter zum Interventionszeitpunkt");
        A("Interventionsdauer", Stats.FormatDescriptive(k.Duration, " min"), "Interventionen mit dokumentierter Dauer");
        A("Elektiv", $"{k.Elective} ({Pc(k.Elective, k.Elective + k.Emergency)})", $"gültige Angaben; fehlend {k.UrgencyMissing}");
        A("Notfall", $"{k.Emergency} ({Pc(k.Emergency, k.Elective + k.Emergency)})", $"gültige Angaben; fehlend {k.UrgencyMissing}");
        A("ITN ja", $"{k.ItnYes} ({Pc(k.ItnYes, k.ItnYes + k.ItnNo)})", $"gültige Angaben; fehlend {k.ItnMissing}");
        A("Materialpositionen", k.DevicePositions.ToString("N0", De));
        A("Verwendete Devices (Stück)", k.DevicesUsed.ToString("N0", De));
        A("Implantierte Devices (Stück)", k.DevicesImplanted.ToString("N0", De));
        A("Ø Devices je Intervention", k.Interventions == 0 ? "–" : ((double)k.DevicesUsed / k.Interventions).ToString("0.00", De), "alle Interventionen der Auswahl (auch ohne Material)");
        return s;
    }

    // ======================================================================= Analysen

    public static readonly (string key, string label, string group)[] Analyses =
    {
        ("kpi", "Kennzahlenübersicht", "Allgemein"),
        ("freq", "Häufigkeiten (frei wählbar)", "Allgemein"),
        ("cross", "Kreuztabelle", "Allgemein"),
        ("compare", "Gruppenvergleich (deskriptiv)", "Allgemein"),
        ("age", "Altersverteilung", "Allgemein"),
        ("trend", "Zeitliche Entwicklung", "Allgemein"),
        ("staffrole", "Interventionen je Mitarbeiter und Rolle", "Allgemein"),
        ("mat", "Material: Häufigkeiten (frei wählbar)", "Material"),
        ("matper", "Materialverbrauch je Gruppe", "Material"),
        ("combo", "Device-Kombinationen", "Material"),
        ("mattrend", "Materialverwendung im Zeitverlauf", "Material"),
        ("products", "Deskriptiver Produktvergleich", "Material"),
    };

    sealed class AOpts { public string Dim = "type"; public string Dim2 = "sex"; public string MDim = "product"; public string Measure = "age"; public string Pct = "row"; public string Gran = "month"; public string ComboBy = "category"; public int Top = 15; }

    /// <summary>Berechnet eine Analyse aus dem Abfrageergebnis (ausschließlich Filter der aktuellen Abfrage).</summary>
    static (List<Sheet> sheets, ChartView? chart) Compute(string key, AOpts o, QueryResult r)
    {
        var facts = r.Facts;
        var used = r.MaterialFacts.Where(m => m.Consumed == 1).ToList();
        string refI = $"Bezugsgröße: {facts.Count} Interventionen der aktuellen Abfrage.";
        string refM = $"Bezugsgröße: {used.Sum(m => m.Quantity)} verwendete Devices (Stück; Status verwendet/implantiert bzw. ohne Status) aus {used.Select(m => m.InterventionId).Distinct().Count()} Interventionen.";
        IDim D(string k) => IDims.FirstOrDefault(d => d.Key == k) ?? IDims[0];
        MDim M(string k) => MDims.FirstOrDefault(d => d.Key == k) ?? MDims[0];
        ChartView Ch(ChartKind kind, string title, IEnumerable<FrequencyRow> rows, string? footer = null, int top = 0) => new()
        {
            Kind = kind, Title = title, Footer = footer, TopN = top,
            Items = rows.Where(x => !x.IsMissing).Select(x => (x.Value, (double)x.Count)).ToList(),
        };
        switch (key)
        {
            case "kpi":
            {
                var sex = Freq(facts.GroupBy(f => f.PatientId ?? -f.Id).Select(g => One(Stats.SexLabel(g.First().Sex) is { Length: > 0 } s ? s : null)), false);
                return (new() { KpiSheet(r), FreqSheet("Geschlechterverteilung", "Geschlecht", sex, $"Bezugsgröße: {r.Kpis.Patients} unterschiedliche Patienten.", false) },
                    Ch(ChartKind.Donut, "Geschlechterverteilung (Patienten)", sex));
            }
            case "freq":
            {
                var d = D(o.Dim);
                var rows = Freq(facts.Select(d.Values), d.Chrono);
                return (new() { FreqSheet($"Häufigkeit nach {d.Label}", d.Label, rows, refI, d.Multi) },
                    Ch(d.Chrono ? ChartKind.Column : rows.Count(x => !x.IsMissing) <= 6 ? ChartKind.Donut : ChartKind.Bar, $"Interventionen nach {d.Label}", rows, rows.Any(x => x.IsMissing) ? $"fehlend: {rows.First(x => x.IsMissing).Count}" : null, d.Chrono ? 0 : 15));
            }
            case "cross":
            {
                var a = D(o.Dim); var b = D(o.Dim2);
                var pairs = facts.SelectMany(f => a.Values(f).SelectMany(x => b.Values(f).Select(y => (x, y))));
                var ct = Stats.Cross(pairs);
                var s = new Sheet { Name = "Kreuztabelle", Title = $"Kreuztabelle {a.Label} × {b.Label}", Subtitle = refI + (o.Pct == "row" ? " Prozent: Zeilenprozente." : o.Pct == "col" ? " Prozent: Spaltenprozente." : " Prozent: Gesamtprozente.") + (a.Multi || b.Multi ? " Mehrfachnennungen möglich." : "") };
                s.Headers.Add($"{a.Label} \\ {b.Label}"); s.Headers.AddRange(ct.ColValues); s.Headers.Add("Gesamt");
                var rowSum = Enumerable.Range(0, ct.RowValues.Count).Select(i => Enumerable.Range(0, ct.ColValues.Count).Sum(j => ct.Counts[i, j])).ToArray();
                var colSum = Enumerable.Range(0, ct.ColValues.Count).Select(j => Enumerable.Range(0, ct.RowValues.Count).Sum(i => ct.Counts[i, j])).ToArray();
                for (int i = 0; i < ct.RowValues.Count; i++)
                {
                    var row = new List<string?> { ct.RowValues[i] };
                    for (int j = 0; j < ct.ColValues.Count; j++)
                    {
                        var n = ct.Counts[i, j]; var basis = o.Pct == "row" ? rowSum[i] : o.Pct == "col" ? colSum[j] : ct.Total;
                        row.Add(basis == 0 ? n.ToString() : $"{n} ({(100.0 * n / basis).ToString("0.0", De)} %)");
                    }
                    row.Add(rowSum[i].ToString()); s.Rows.Add(row);
                }
                var tot = new List<string?> { "Gesamt" }; tot.AddRange(colSum.Select(x => (string?)x.ToString())); tot.Add(ct.Total.ToString()); s.Rows.Add(tot);
                var rowsTop = ct.RowValues.Take(12).ToList();
                var chart = new ChartView
                {
                    Kind = ChartKind.GroupedColumn, Title = $"{a.Label} nach {b.Label}",
                    Items = rowsTop.Select(x => (x, 0d)).ToList(),
                    Series = ct.ColValues.Take(8).Select((c, j) => (c, rowsTop.Select((_, i) => (double?)ct.Counts[i, j]).ToArray())).ToList(),
                };
                return (new() { s }, chart);
            }
            case "compare":
            {
                var d = D(o.Dim); var m = Measures.FirstOrDefault(x => x.key == o.Measure); if (m.key == null) m = Measures[0];
                var groups = facts.SelectMany(f => d.Values(f).Select(v => (v: string.IsNullOrWhiteSpace(v) ? Stats.MissingLabel : v!, f)))
                    .GroupBy(x => x.v).Select(g => (g.Key, Stats.Describe(g.Select(x => m.get(x.f, r))))).OrderBy(x => x.Key == Stats.MissingLabel).ThenBy(x => d.Chrono ? x.Key : "").ThenByDescending(x => x.Item2.N).ToList();
                groups.Add(("Gesamt", Stats.Describe(facts.Select(f => m.get(f, r)))));
                return (new() { DescSheet($"{m.label} nach {d.Label}", d.Label, groups, refI + " Fehlende Werte werden nicht ersetzt; SD = Stichproben-SD, Quartile Typ 7.") },
                    new ChartView { Kind = ChartKind.Box, Title = $"{m.label} nach {d.Label} (Boxplot: Median, IQR, Min–Max, ○ Mittelwert)", Boxes = groups.Where(g => g.Item1 != Stats.MissingLabel).Take(14).ToList() });
            }
            case "age":
            {
                var ages = facts.Where(f => f.Age.HasValue).Select(f => f.Age!.Value).ToList();
                var rows = Freq(facts.Select(f => One(AgeGroup(f.Age))), true);
                var hist = new ChartView { Kind = ChartKind.Histogram, Title = "Altersverteilung (Histogramm, 5-Jahres-Klassen)", Footer = $"n = {ages.Count}, fehlend = {facts.Count - ages.Count}" };
                if (ages.Count > 0)
                    for (int lo = ages.Min() / 5 * 5; lo <= ages.Max(); lo += 5) hist.Items.Add(($"{lo}", ages.Count(a => a >= lo && a < lo + 5)));
                return (new() { DescSheet("Alter (deskriptiv)", "Merkmal", new[] { ("Alter zum Interventionszeitpunkt", r.Kpis.Age) }, refI), FreqSheet("Altersgruppen", "Altersgruppe", rows, refI, false) }, hist);
            }
            case "trend":
            {
                Func<InterventionFact, string?> g = o.Gran switch { "year" => f => f.Date[..4], "quarter" => f => Quarter(f.Date), _ => f => f.Date[..7] };
                var rows = Freq(facts.Select(f => One(g(f))), true);
                var ageByPeriod = facts.GroupBy(g).OrderBy(x => x.Key).Select(x => (x.Key ?? "?", Stats.Describe(x.Select(f => (double?)f.Age)))).ToList();
                var s = FreqSheet("Interventionen im Zeitverlauf", o.Gran == "year" ? "Jahr" : o.Gran == "quarter" ? "Quartal" : "Monat", rows, refI, false);
                var line = new ChartView { Kind = ChartKind.Line, Title = "Durchschnittsalter im Zeitverlauf", Unit = "", ValueFormat = "0.0", Items = ageByPeriod.Where(x => x.Item2.Mean.HasValue).Select(x => (x.Item1, x.Item2.Mean!.Value)).ToList() };
                return (new() { s, DescSheet("Alter je Zeitraum", "Zeitraum", ageByPeriod, refI) }, Ch(ChartKind.Column, "Interventionen im Zeitverlauf", rows));
            }
            case "staffrole":
            {
                var pf = r.ParticipationFacts;
                var ct = Stats.Cross(pf.GroupBy(p => (p.InterventionId, p.Staff, p.Role)).Select(x => ((string?)x.Key.Staff, (string?)(x.Key.Role ?? "Rolle nicht festgelegt"))));
                var s = new Sheet { Name = "Mitarbeiter × Rolle", Title = "Interventionen je Mitarbeiter und Beteiligungsrolle", Subtitle = $"Bezugsgröße: {pf.Select(p => p.InterventionId).Distinct().Count()} Interventionen mit dokumentierter Beteiligung; je Intervention, Mitarbeiter und Rolle einmal gezählt." };
                s.Headers.Add("Mitarbeiter"); s.Headers.AddRange(ct.ColValues); s.Headers.Add("Interventionen gesamt");
                for (int i = 0; i < ct.RowValues.Count; i++)
                {
                    var row = new List<string?> { ct.RowValues[i] };
                    for (int j = 0; j < ct.ColValues.Count; j++) row.Add(ct.Counts[i, j] == 0 ? null : ct.Counts[i, j].ToString());
                    var staff = ct.RowValues[i];
                    row.Add(pf.Where(p => (p.Staff ?? Stats.MissingLabel) == staff).Select(p => p.InterventionId).Distinct().Count().ToString());
                    s.Rows.Add(row);
                }
                var tot = Freq(pf.GroupBy(p => p.InterventionId).Select(g => g.Select(p => p.Staff).AsEnumerable()), false);
                return (new() { s }, Ch(ChartKind.Bar, "Interventionen je Mitarbeiter (alle Rollen)", tot, null, 15));
            }
            case "mat":
            {
                var d = M(o.MDim);
                var rows = Freq(used.Select(m => One(d.Get(m))), o.MDim is "diameter" or "length", used.Select(m => m.Quantity));
                return (new() { FreqSheet($"Devices nach {d.Label}", d.Label, rows, refM, false) },
                    Ch(rows.Count(x => !x.IsMissing) <= 6 ? ChartKind.Donut : ChartKind.Bar, $"Verwendete Devices nach {d.Label}", rows, null, o.Top));
            }
            case "matper":
            {
                var d = D(o.Dim);
                var byI = used.GroupBy(m => m.InterventionId).ToDictionary(g => g.Key, g => g.Sum(m => m.Quantity));
                var groups = facts.SelectMany(f => d.Values(f).Select(v => (v: string.IsNullOrWhiteSpace(v) ? Stats.MissingLabel : v!, f))).GroupBy(x => x.v)
                    .Select(g => (g.Key, n: g.Count(), sum: g.Sum(x => byI.GetValueOrDefault(x.f.Id)), d: Stats.Describe(g.Select(x => (double?)byI.GetValueOrDefault(x.f.Id))))).OrderByDescending(x => x.sum).ToList();
                var s = new Sheet { Name = "Materialverbrauch", Title = $"Materialverbrauch je {d.Label}", Subtitle = refM + " Devices je Intervention: 0 = kein Material dokumentiert.", Headers = new() { d.Label, "Interventionen", "Devices (Stück)", "Ø je Intervention", "Median", "Min", "Max" } };
                foreach (var x in groups) s.Rows.Add(new() { x.Key, x.n.ToString(), x.sum.ToString(), P1(x.d.Mean), P1(x.d.Median), P1(x.d.Min), P1(x.d.Max) });
                return (new() { s }, new ChartView { Kind = ChartKind.Bar, Title = $"Devices (Stück) je {d.Label}", Items = groups.Where(x => x.Key != Stats.MissingLabel).Select(x => (x.Key, (double)x.sum)).ToList(), TopN = 15 });
            }
            case "combo":
            {
                Func<MaterialFact, string?> by = o.ComboBy == "product" ? m => m.Product : o.ComboBy == "manufacturer" ? m => m.Manufacturer : m => m.Category;
                var combos = used.GroupBy(m => m.InterventionId).Select(g => g.Select(by).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct().OrderBy(x => x).ToList()).Where(l => l.Count >= 2).Select(l => One(string.Join(" + ", l!))).ToList();
                var rows = Freq(combos, false);
                var pairs = used.GroupBy(m => m.InterventionId).SelectMany(g =>
                {
                    var l = g.Select(by).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct().OrderBy(x => x).ToList();
                    return l.SelectMany((a, i) => l.Skip(i + 1).Select(b => One($"{a} + {b}")));
                }).ToList();
                var pr = Freq(pairs, false);
                var lab = o.ComboBy == "product" ? "Produkt" : o.ComboBy == "manufacturer" ? "Hersteller" : "Produktkategorie";
                return (new()
                {
                    FreqSheet($"Vollständige Kombinationen ({lab})", "Kombination", rows, $"Bezugsgröße: {combos.Count} Interventionen mit ≥ 2 unterschiedlichen Ausprägungen ({lab}).", false),
                    FreqSheet($"Paarweise Kombinationen ({lab})", "Paar", pr, "Bezugsgröße: Paare je Intervention (jede Intervention kann mehrere Paare beitragen).", true),
                }, Ch(ChartKind.Bar, $"Häufigste Device-Kombinationen ({lab})", rows, null, 12));
            }
            case "mattrend":
            {
                var dateOf = facts.ToDictionary(f => f.Id, f => f.Date);
                Func<string, string?> g = o.Gran switch { "year" => d => d[..4], "quarter" => Quarter, _ => d => d[..7] };
                var rows = Freq(used.Select(m => One(dateOf.TryGetValue(m.InterventionId, out var d) ? g(d) : null)), true, used.Select(m => m.Quantity));
                var d2 = M(o.MDim);
                var top = used.GroupBy(m => d2.Get(m) ?? Stats.MissingLabel).OrderByDescending(x => x.Sum(m => m.Quantity)).Take(5).Select(x => x.Key).ToList();
                var periods = rows.Where(x => !x.IsMissing).Select(x => x.Value).ToList();
                var chart = new ChartView
                {
                    Kind = ChartKind.GroupedColumn, Title = $"Materialverwendung im Zeitverlauf (Top 5 {d2.Label})", Items = periods.Select(p => (p, 0d)).ToList(),
                    Series = top.Select(t => (t, periods.Select(p => (double?)used.Where(m => (d2.Get(m) ?? Stats.MissingLabel) == t && dateOf.TryGetValue(m.InterventionId, out var dd) && g(dd) == p).Sum(m => m.Quantity)).ToArray())).ToList(),
                };
                return (new() { FreqSheet("Devices im Zeitverlauf", "Zeitraum", rows, refM, false) }, chart);
            }
            case "products":
            {
                var nI = facts.Count;
                var s = new Sheet { Name = "Produktvergleich", Title = "Deskriptiver Produktvergleich", Subtitle = refM, Headers = new() { "Produkt", "Hersteller", "Kategorie", "Positionen", "Stück", "Interventionen", "Anteil Interventionen", "implantiert (Stück)", "Ø Stück je Intervention", "Größen" } };
                foreach (var g in used.GroupBy(m => m.Product ?? Stats.MissingLabel).OrderByDescending(g => g.Sum(m => m.Quantity)))
                {
                    var ints = g.Select(m => m.InterventionId).Distinct().Count();
                    s.Rows.Add(new()
                    {
                        g.Key, string.Join(", ", g.Select(m => m.Manufacturer).Where(x => x != null).Distinct()), string.Join(", ", g.Select(m => m.Category).Where(x => x != null).Distinct()),
                        g.Count().ToString(), g.Sum(m => m.Quantity).ToString(), ints.ToString(), nI == 0 ? "–" : (100.0 * ints / nI).ToString("0.0", De) + " %",
                        g.Where(m => m.Implanted == 1).Sum(m => m.Quantity).ToString(), (g.Sum(m => m.Quantity) / (double)Math.Max(1, ints)).ToString("0.00", De),
                        string.Join(", ", g.Select(m => m.SizeText).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct().Take(12)),
                    });
                }
                return (new() { s }, new ChartView { Kind = ChartKind.Bar, Title = "Verwendete Devices je Produkt (Stück)", Items = used.GroupBy(m => m.Product ?? "?").Select(g => (g.Key, (double)g.Sum(m => m.Quantity))).ToList(), TopN = 15 });
            }
        }
        return (new(), null);
    }

    // ======================================================================= Darstellung von Tabellen

    static Control SheetView(Sheet s)
    {
        var g = new SheetGrid { GridId = "", AutoHeight = true, EmptyText = "Keine Daten" };
        for (int i = 0; i < s.Headers.Count; i++)
        {
            var ci = i; var num = i < s.Types.Count && s.Types[i] == "num" || i > 0 && s.Rows.All(r => ci >= r.Count || r[ci] is null || char.IsDigit(r[ci]![0]) || r[ci] == "–");
            g.Columns.Add(new SheetColumn
            {
                Key = "c" + i, Header = s.Headers[i], Kind = CellKind.ReadOnly, Width = Math.Clamp(Math.Max(s.Headers[i].Length * 7.5, s.Rows.Take(300).Select(r => ci < r.Count ? (r[ci]?.Length ?? 0) : 0).DefaultIfEmpty(0).Max() * 7.2) + 22, 64, i == 0 ? 320 : 460), Bold = i == 0,
                Align = num && i > 0 ? TextAlignment.Right : TextAlignment.Left, Get = r => ci < ((List<string?>)r).Count ? ((List<string?>)r)[ci] : null,
                SortKey = num && i > 0 ? r => Text.ParseNum((((List<string?>)r).ElementAtOrDefault(ci) ?? "").Split(' ')[0]) ?? double.MinValue : null,
            });
        }
        g.RowMuted = r => ((List<string?>)r).FirstOrDefault() == Stats.MissingLabel;
        g.RowBackground = r => ((List<string?>)r).FirstOrDefault() is { } f && (f.StartsWith("Gesamt")) ? Look.HeaderRow : null;
        g.SetRows(s.Rows.Cast<object>());
        var head = Look.V(2, Look.T(s.Title ?? s.Name, 13.5, FontWeight.SemiBold));
        if (s.Subtitle != null) head.Children.Add(new TextBlock { Text = s.Subtitle, FontSize = 11.5, Foreground = Look.MutedBrush, TextWrapping = TextWrapping.Wrap });
        return Look.V(6, head, new Border { Child = g, BorderBrush = Look.B(Look.Line), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), ClipToBounds = true });
    }

    // ======================================================================= Statistik (Registerkarte im Ergebnisbereich)

    static List<Sheet> QuickSheets(QueryResult r)
    {
        var l = new List<Sheet> { KpiSheet(r) };
        foreach (var (key, dim) in new[] { ("freq", "type"), ("freq", "month"), ("freq", "emergency") })
            l.AddRange(Compute(key, new AOpts { Dim = dim }, r).sheets);
        l.AddRange(Compute("mat", new AOpts { MDim = "category" }, r).sheets);
        return l;
    }

    Control QuickStats()
    {
        if (_res == null) return Info("Statistik erscheint nach „Abfrage ausführen“.");
        var p = new StackPanel { Spacing = 16, Margin = new Thickness(14) };
        p.Children.Add(new TextBlock { Text = "Kurzübersicht. Weitere Auswertungen (Kreuztabellen, Gruppenvergleiche, Materialstatistik) unter „Statistik & Kennzahlen“.", Foreground = Look.MutedBrush, FontSize = 12 });
        foreach (var s in QuickSheets(_res)) p.Children.Add(SheetView(s));
        return new ScrollViewer { Content = p };
    }

    static Control Info(string text) => new TextBlock { Text = text, Margin = new Thickness(18), Foreground = Look.MutedBrush, TextWrapping = TextWrapping.Wrap };

    // ======================================================================= Diagramme

    readonly List<ChartView> _charts = new();

    Control ChartsPanel()
    {
        _charts.Clear();
        if (_res == null) return Info("Diagramme erscheinen nach „Abfrage ausführen“ und basieren stets auf den aktuellen Filtern.");
        var r = _res;
        var c1 = Compute("trend", new AOpts { Gran = "month" }, r).chart!; c1.Title = "Interventionen pro Monat";
        var c2 = Compute("mat", new AOpts { MDim = "product", Top = 5 }, r).chart!; c2.Kind = ChartKind.Donut; c2.TopN = 5; c2.Title = "Verwendete Devices (Top 5)";
        var ageItems = r.Facts.GroupBy(f => f.Date[..7]).OrderBy(g => g.Key).Select(g => (g.Key, Stats.Describe(g.Select(f => (double?)f.Age)).Mean)).Where(x => x.Mean.HasValue).Select(x => (x.Key, x.Mean!.Value)).ToList();
        var c3 = new ChartView { Kind = ChartKind.Line, Title = "Durchschnittsalter der Patienten", ValueFormat = "0", Items = ageItems, Footer = $"Ø {P1(r.Kpis.Age.Mean)} Jahre (n = {r.Kpis.Age.N}, fehlend {r.Kpis.Age.Missing})" };
        _charts.AddRange(new[] { c1, c2, c3 });
        var top = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*"), Height = 270 };
        for (int i = 0; i < 3; i++) { var b = ChartCard(_charts[i]); b.Margin = new Thickness(i == 0 ? 0 : 6, 0, i == 2 ? 0 : 6, 0); Grid.SetColumn(b, i); top.Children.Add(b); }

        // Frei konfigurierbares Diagramm
        var kinds = new[] { ("Säulen", ChartKind.Column), ("Balken", ChartKind.Bar), ("Linie", ChartKind.Line), ("Kreis", ChartKind.Pie), ("Ring", ChartKind.Donut), ("Histogramm", ChartKind.Histogram), ("Boxplot", ChartKind.Box), ("Gruppiert", ChartKind.GroupedColumn) };
        var kind = Cb(kinds.Select(k => k.Item1), 0, 120);
        var cats = IDims.Select(d => ("i:" + d.Key, d.Label)).Concat(MDims.Select(d => ("m:" + d.Key, "Material: " + d.Label))).ToList();
        var cat = Cb(cats.Select(c => c.Item2), 0, 220);
        var group = Cb(new[] { "(keine Gruppierung)" }.Concat(IDims.Select(d => d.Label)), 0, 200);
        var measure = Cb(new[] { "Anzahl" }.Concat(Measures.Select(m => "Ø " + m.label)), 0, 230);
        var topN = Cb(new[] { "alle", "Top 5", "Top 10", "Top 15", "Top 25" }, 3, 90);
        var custom = new ChartView { Height = 340 };
        _charts.Add(custom);
        void Upd()
        {
            var k = kinds[kind.SelectedIndex].Item2; var (ck, cl) = cats[cat.SelectedIndex];
            custom.Kind = k; custom.TopN = topN.SelectedIndex switch { 1 => 5, 2 => 10, 3 => 15, 4 => 25, _ => 0 }; custom.Series = new(); custom.Boxes = new(); custom.Unit = null; custom.ValueFormat = "0.#";
            var mi = measure.SelectedIndex - 1;
            if (ck.StartsWith("m:"))
            {
                var d = MDims.First(x => "m:" + x.Key == ck);
                var used = r.MaterialFacts.Where(m => m.Consumed == 1).ToList();
                var rows = Freq(used.Select(m => One(d.Get(m))), d.Key is "diameter" or "length", used.Select(m => m.Quantity));
                custom.Items = rows.Where(x => !x.IsMissing).Select(x => (x.Value, (double)x.Count)).ToList();
                custom.Title = $"Verwendete Devices nach {d.Label}"; custom.Footer = $"Stück; fehlend {rows.FirstOrDefault(x => x.IsMissing)?.Count ?? 0}";
                if (k is ChartKind.Box or ChartKind.GroupedColumn) custom.Kind = ChartKind.Bar;
            }
            else
            {
                var d = IDims.First(x => "i:" + x.Key == ck);
                if (k == ChartKind.Box || k == ChartKind.Histogram)
                {
                    var m = Measures[Math.Max(0, mi)];
                    if (k == ChartKind.Histogram)
                    {
                        var vals = r.Facts.Select(f => m.get(f, r)).Where(v => v.HasValue).Select(v => v!.Value).ToList();
                        custom.Items = new();
                        if (vals.Count > 0)
                        {
                            var width = Math.Max(1, Math.Ceiling((vals.Max() - vals.Min() + 1) / 15));
                            for (var lo = Math.Floor(vals.Min() / width) * width; lo <= vals.Max(); lo += width) custom.Items.Add((lo.ToString("0.#", De), vals.Count(v => v >= lo && v < lo + width)));
                        }
                        custom.Title = $"Histogramm: {m.label}"; custom.Footer = $"n = {vals.Count}, fehlend = {r.Facts.Count - vals.Count}";
                    }
                    else
                    {
                        custom.Boxes = r.Facts.SelectMany(f => d.Values(f).Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => (v!, f))).GroupBy(x => x.Item1)
                            .Select(g => (g.Key, Stats.Describe(g.Select(x => m.get(x.f, r))))).OrderBy(x => d.Chrono ? x.Key : "").ThenByDescending(x => x.Item2.N).Take(14).ToList();
                        custom.Title = $"Boxplot: {m.label} nach {d.Label}"; custom.Footer = "Box = IQR, Strich = Median, Whisker = Min–Max, ○ = Mittelwert";
                    }
                }
                else if (k == ChartKind.GroupedColumn || group.SelectedIndex > 0)
                {
                    var g2 = IDims[Math.Max(0, group.SelectedIndex - 1)];
                    var ct = Stats.Cross(r.Facts.SelectMany(f => d.Values(f).SelectMany(x => g2.Values(f).Select(y => (x, y)))));
                    var rowsI = ct.RowValues.Where(x => x != Stats.MissingLabel).Take(custom.TopN > 0 ? custom.TopN : 24).ToList();
                    custom.Kind = ChartKind.GroupedColumn;
                    custom.Items = rowsI.Select(x => (x, 0d)).ToList();
                    custom.Series = ct.ColValues.Take(8).Select(c => (c, rowsI.Select(rv => (double?)ct.Counts[ct.RowValues.IndexOf(rv), ct.ColValues.IndexOf(c)]).ToArray())).ToList();
                    custom.Title = $"Interventionen nach {d.Label} und {g2.Label}"; custom.Footer = null;
                }
                else if (mi >= 0)
                {
                    var m = Measures[mi];
                    var gr = r.Facts.SelectMany(f => d.Values(f).Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => (v!, f))).GroupBy(x => x.Item1)
                        .Select(g => (g.Key, Stats.Describe(g.Select(x => m.get(x.f, r))))).Where(x => x.Item2.Mean.HasValue).ToList();
                    custom.Items = (d.Chrono ? gr.OrderBy(x => x.Key) : gr.OrderByDescending(x => x.Item2.Mean)).Select(x => (x.Key, x.Item2.Mean!.Value)).ToList();
                    custom.Title = $"Ø {m.label} nach {d.Label}"; custom.Unit = m.unit; custom.ValueFormat = "0.0"; custom.Footer = "Mittelwert der gültigen Werte; fehlende Werte ausgeschlossen";
                }
                else
                {
                    var rows = Freq(r.Facts.Select(d.Values), d.Chrono);
                    custom.Items = rows.Where(x => !x.IsMissing).Select(x => (x.Value, (double)x.Count)).ToList();
                    custom.Title = $"Interventionen nach {d.Label}"; custom.Footer = $"fehlend: {rows.FirstOrDefault(x => x.IsMissing)?.Count ?? 0}" + (d.Multi ? " · Mehrfachnennung" : "");
                }
            }
            custom.InvalidateVisual();
        }
        foreach (var c in new[] { kind, cat, group, measure, topN }) c.SelectionChanged += (_, _) => Upd();
        Upd();
        var bar = new WrapPanel();
        foreach (var c in new[] { L("Diagrammtyp", kind), L("Kategorie", cat), L("Gruppierung", group), L("Kennzahl", measure), L("Anzahl", topN) }) bar.Children.Add(c);
        var customCard = Look.Card(Look.V(4, bar, custom), "Frei konfigurierbares Diagramm", Icons.ChartBar, Look.H(6, Look.IconBtn(Icons.FileImage, "Als PNG exportieren", () => _ = SavePng(custom), "onblue")));
        return new ScrollViewer { Content = new StackPanel { Spacing = 12, Margin = new Thickness(12), Children = { top, customCard } } };
    }

    Border ChartCard(ChartView c)
    {
        var host = new Grid { Children = { c } };
        var btn = Look.IconBtn(Icons.FileImage, "Diagramm als PNG exportieren", () => _ = SavePng(c), "ghost", 14);
        btn.HorizontalAlignment = HorizontalAlignment.Right; btn.VerticalAlignment = VerticalAlignment.Top; btn.Margin = new Thickness(0, 4, 4, 0);
        host.Children.Add(btn);
        return new Border { Child = host, Background = Brushes.White, CornerRadius = new CornerRadius(10), BorderBrush = Look.B(Look.Line), BorderThickness = new Thickness(1), ClipToBounds = true, Padding = new Thickness(4) };
    }

    static async Task SavePng(ChartView c)
    {
        var top = MainWindow.Instance; if (top == null) return;
        var f = await top.StorageProvider.SaveFilePickerAsync(new Avalonia.Platform.Storage.FilePickerSaveOptions
        {
            Title = "Diagramm speichern", SuggestedFileName = $"NEOS_Diagramm_{DateTime.Now:yyyy-MM-dd_HHmm}.png", DefaultExtension = "png",
            FileTypeChoices = new[] { new Avalonia.Platform.Storage.FilePickerFileType("PNG-Bild") { Patterns = new[] { "*.png" } } },
        });
        var path = f?.TryGetLocalPath(); if (path == null) return;
        try { await File.WriteAllBytesAsync(path, c.ToPng(1100, 480)); Toasts.Show("Diagramm gespeichert.", "ok"); }
        catch (Exception ex) { Toasts.Show("Speichern fehlgeschlagen: " + ex.Message, "error"); }
    }

    // ======================================================================= Statistik & Kennzahlen (Werkbank)

    Control BuildStatsPage()
    {
        var o = new AOpts();
        var list = new ListBox { Width = 270 };
        foreach (var a in Analyses) list.Items.Add(new ListBoxItem { Content = new TextBlock { Text = a.label, FontSize = 13 }, Tag = a.key });
        var output = new StackPanel { Spacing = 14, Margin = new Thickness(14) };
        var opts = new WrapPanel { Margin = new Thickness(14, 10, 14, 0) };
        var dim = Cb(IDims.Select(d => d.Label), 0, 200); var dim2 = Cb(IDims.Select(d => d.Label), 5, 200);
        var mdim = Cb(MDims.Select(d => d.Label), 0, 200); var measure = Cb(Measures.Select(m => m.label), 0, 230);
        var pct = Cb(new[] { "Zeilenprozente", "Spaltenprozente", "Gesamtprozente" }, 0, 150);
        var gran = Cb(new[] { "Monat", "Quartal", "Jahr" }, 0, 100);
        var comboBy = Cb(new[] { "Produktkategorie", "Produkt", "Hersteller" }, 0, 160);
        string cur = "kpi";
        (List<Sheet> sheets, ChartView? chart) last = (new(), null);
        void Run()
        {
            o.Dim = IDims[dim.SelectedIndex].Key; o.Dim2 = IDims[dim2.SelectedIndex].Key; o.MDim = MDims[mdim.SelectedIndex].Key; o.Measure = Measures[measure.SelectedIndex].key;
            o.Pct = pct.SelectedIndex switch { 1 => "col", 2 => "all", _ => "row" }; o.Gran = gran.SelectedIndex switch { 1 => "quarter", 2 => "year", _ => "month" };
            o.ComboBy = comboBy.SelectedIndex switch { 1 => "product", 2 => "manufacturer", _ => "category" };
            opts.Children.Clear();
            void Show(string label, Control c) => opts.Children.Add(L(label, c));
            switch (cur)
            {
                case "freq": Show("Merkmal", dim); break;
                case "cross": Show("Zeilen", dim); Show("Spalten", dim2); Show("Prozent", pct); break;
                case "compare": Show("Kennzahl", measure); Show("Gruppen", dim); break;
                case "trend": Show("Zeiteinheit", gran); break;
                case "mat": Show("Merkmal", mdim); break;
                case "matper": Show("Gruppe", dim); break;
                case "combo": Show("Kombination nach", comboBy); break;
                case "mattrend": Show("Zeiteinheit", gran); Show("Serien", mdim); break;
            }
            output.Children.Clear();
            if (_res == null) { output.Children.Add(Info("Bitte zuerst unter „Datenabfrage“ eine Abfrage ausführen. Alle Statistiken beziehen sich ausschließlich auf die aktuell gefilterten Datensätze.")); return; }
            output.Children.Add(new TextBlock { Text = "Filter: " + _res.Description, FontSize = 11.5, Foreground = Look.MutedBrush, TextWrapping = TextWrapping.Wrap });
            last = Compute(cur, o, _res);
            if (last.chart != null) { last.chart.Height = 320; output.Children.Add(ChartCard(last.chart)); }
            foreach (var s in last.sheets) output.Children.Add(SheetView(s));
        }
        foreach (var c in new[] { dim, dim2, mdim, measure, pct, gran, comboBy }) c.SelectionChanged += (_, _) => Run();
        list.SelectionChanged += (_, _) => { if (list.SelectedItem is ListBoxItem it) { cur = (string)it.Tag!; Run(); } };
        list.SelectedIndex = 0;
        var excel = Look.IconBtn(Icons.FileExcel, "Tabellen als Excel exportieren (aggregiert)", async () =>
        {
            if (last.sheets.Count == 0) return;
            if (!(AppState.Can(Perm.ExportAggregated) || AppState.Can(Perm.ExportPseudonymized) || AppState.Can(Perm.ExportIdentifying))) { Toasts.Show("Keine Exportberechtigung.", "warn"); return; }
            var path = await Exporter.SaveFile("NEOS_Statistik", "xlsx"); if (path == null) return;
            var doc = new Sheet { Name = "Dokumentation", Headers = new() { "Merkmal", "Wert" }, Rows = new() { new() { "Exportdatum", DateUtil.NowIso() }, new() { "Exportiert von", AppState.Session.DisplayName }, new() { "Filter", _res?.Description }, new() { "Art", "ausschließlich aggregierte Daten" }, new() { "Fehlende Werte", "als „(fehlend)“ ausgewiesen, nicht ersetzt" } } };
            try { Tabular.WriteXlsx(path, last.sheets.Append(doc)); await Ui.Save(() => AppState.Svc.LogExport("Statistik", $"aggregiert; {_res?.Description}", false)); Toasts.Show("Statistik exportiert.", "ok"); }
            catch (Exception ex) { Toasts.Show("Export fehlgeschlagen: " + ex.Message, "error"); }
        }, "onblue");
        var pdf = Look.IconBtn(Icons.FilePdfBox, "Als PDF / Drucken", () =>
        {
            if (last.sheets.Count == 0) return;
            var secs = new List<(string?, Sheet)>();
            if (last.chart != null) secs.Add((last.chart.Title, new Sheet { Name = "Diagramm", ImagePng = last.chart.ToPng(1000, 400) }));
            secs.AddRange(last.sheets.Select(s => ((string?)(s.Title ?? s.Name), s)));
            _ = Exporter.PrintWith("Statistik", p => PdfSections.Write(p, secs, Exporter.Meta("NEOS-Statistik", _res?.Description)));
        }, "onblue");
        var left = Look.Card(list, "Auswertung", Icons.FormatListBulleted);
        var right = Look.Card(new DockPanel { Children = { new Border { Child = opts, [DockPanel.DockProperty] = Dock.Top }, new ScrollViewer { Content = output } } }, "Statistik & Kennzahlen", Icons.ChartBoxOutline, Look.H(6, excel, pdf));
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        left.Margin = new Thickness(0, 0, 12, 0);
        g.Children.Add(left); Grid.SetColumn(right, 1); g.Children.Add(right);
        return g;
    }

    // ======================================================================= Gespeicherte Abfragen

    async Task SaveCurrent(SavedQuery? existing)
    {
        var name = new TextBox { Text = existing?.Name, Watermark = "z. B. Thrombektomien 2024" };
        var desc = new TextBox { Text = existing?.Description, Watermark = "Beschreibung (optional)", AcceptsReturn = true, Height = 60, TextWrapping = TextWrapping.Wrap };
        bool canShare = AppState.Can(Perm.AnalysisIdentifying) || AppState.Can(Perm.Admin);
        var shared = new CheckBox { Content = "Gemeinsam nutzbar (für alle Benutzer mit Auswertungsrecht sichtbar)", IsChecked = existing?.Shared == true, IsEnabled = canShare };
        if (!canShare) ToolTip.SetTip(shared, "Freigabe nur mit Berechtigung „Identifizierende Daten in Auswertungen“ oder Administratorrecht");
        var r = await Dialogs.Show(existing == null ? "Abfrage speichern" : "Abfrage überschreiben", Look.V(10, Look.Labeled("Name", name), Look.Labeled("Beschreibung", desc), shared,
            new TextBlock { Text = "Gespeichert werden sämtliche Filterbedingungen, Device- und Stichwortfilter, erweiterte Bedingungen, Auswertungsebene, Ergebnisspalten, Sortierung und Gruppierung. Datumsangaben werden fest gespeichert.", TextWrapping = TextWrapping.Wrap, FontSize = 12, Foreground = Look.MutedBrush }),
            new[] { ("cancel", "Abbrechen", "secondary"), ("ok", "Speichern", "primary") }, 520, Icons.ContentSave);
        if (r != "ok") return;
        if (string.IsNullOrWhiteSpace(name.Text)) { Toasts.Show("Bitte einen Namen angeben.", "warn"); return; }
        var sq = existing ?? new SavedQuery();
        sq.Name = name.Text.Trim(); sq.Description = string.IsNullOrWhiteSpace(desc.Text) ? null : desc.Text.Trim(); sq.Shared = shared.IsChecked == true; sq.Definition = ReadDefinition().ToJson();
        await Ui.Save(() => AppState.Svc.SaveQuery(sq), "Abfrage gespeichert.");
    }

    async Task PickSaved()
    {
        var l = await Ui.Load(() => AppState.Svc.GetSavedQueries());
        if (l == null) return;
        if (l.Count == 0) { Toasts.Show("Noch keine gespeicherten Abfragen vorhanden.", "info"); return; }
        var box = new ListBox { Height = 320, ItemsSource = l.Select(q => $"{q.Name}{(q.Shared ? "  (gemeinsam)" : "")}{(q.Owner != AppState.Session.Username ? $" – {q.Owner}" : "")}").ToList(), SelectedIndex = 0 };
        if (await Dialogs.Show("Gespeicherte Abfrage laden", box, new[] { ("cancel", "Abbrechen", "secondary"), ("ok", "Laden und ausführen", "primary") }, 520, Icons.FolderOpen) != "ok" || box.SelectedIndex < 0) return;
        await RunSaved(l[box.SelectedIndex]);
    }

    async Task RunSaved(SavedQuery sq)
    {
        try { LoadDefinition(QueryDefinition.FromJson(sq.Definition)); }
        catch (Exception ex) { Toasts.Show("Abfrage nicht lesbar: " + ex.Message, "error"); return; }
        _page = "query"; ShowPage();
        await Run();
        Toasts.Show($"„{sq.Name}“ mit aktuellem Datenbestand ausgeführt.", "ok");
    }

    Control BuildSavedPage()
    {
        SavedQuery S(object r) => (SavedQuery)r;
        bool Mine(SavedQuery q) => q.Owner == AppState.Session.Username || AppState.Can(Perm.Admin);
        var g = new SheetGrid { GridId = "analysis.saved", RowKey = r => S(r).Id, EmptyText = "Keine gespeicherten Abfragen – unter „Datenabfrage“ › „Abfrage speichern“ anlegen." };
        g.Columns.Add(new SheetColumn { Key = "name", Header = "Name", Width = 260, Bold = true, Editable = r => Mine(S(r)), Get = r => S(r).Name, Set = async (r, v) => v.Length > 0 && (await Ui.Save(() => AppState.Svc.SaveQuery(new SavedQuery { Id = S(r).Id, Name = v, Description = S(r).Description, Shared = S(r).Shared, Definition = S(r).Definition }))).ok });
        g.Columns.Add(new SheetColumn { Key = "desc", Header = "Beschreibung", Width = 300, Stretch = 1, Editable = r => Mine(S(r)), Get = r => S(r).Description, Set = async (r, v) => (await Ui.Save(() => AppState.Svc.SaveQuery(new SavedQuery { Id = S(r).Id, Name = S(r).Name, Description = v.Length == 0 ? null : v, Shared = S(r).Shared, Definition = S(r).Definition }))).ok });
        g.Columns.Add(new SheetColumn { Key = "filter", Header = "Filter", Width = 320, Get = r => { try { var q = QueryDefinition.FromJson(S(r).Definition); return $"{Levels.All.FirstOrDefault(l => l.key == q.Level).label}; {q.DateFrom}–{q.DateTo}" + (q.Keyword != null ? $"; „{q.Keyword}“" : "") + (q.Devices.Count > 0 ? $"; {q.Devices.Count} Device-Bed." : ""); } catch { return "ungültig"; } } });
        g.Columns.Add(new SheetColumn { Key = "shared", Header = "Gemeinsam", Width = 90, Kind = CellKind.Bool, Editable = r => Mine(S(r)) && (AppState.Can(Perm.AnalysisIdentifying) || AppState.Can(Perm.Admin)), Get = r => S(r).Shared ? "ja" : "nein", Set = async (r, v) => (await Ui.Save(() => AppState.Svc.SaveQuery(new SavedQuery { Id = S(r).Id, Name = S(r).Name, Description = S(r).Description, Shared = v == "ja", Definition = S(r).Definition }))).ok });
        g.Columns.Add(new SheetColumn { Key = "owner", Header = "Eigentümer", Width = 110, Get = r => S(r).Owner });
        g.Columns.Add(new SheetColumn { Key = "mod", Header = "Geändert", Width = 140, Get = r => Labels.Ts(S(r).ModifiedAt, false), SortKey = r => S(r).ModifiedAt });
        g.Columns.Add(new SheetColumn { Key = "run", Header = "", Width = 34, MinWidth = 34, Kind = CellKind.Action, ActionIcon = Icons.Play, HeaderTip = "Ausführen", Sortable = false, CanHide = false });
        g.LoadPrefs();
        async Task Load() { var l = await Ui.Load(() => AppState.Svc.GetSavedQueries()); if (l != null) g.SetRows(l); }
        foreach (var c in g.Columns.Where(c => c.Key == "run")) c.Click = (r, ctl) => _ = RunSaved(S(r));
        g.RowOpen = r => _ = RunSaved(S(r));
        g.BuildContextMenu = req =>
        {
            if (req.Row is not SavedQuery q) return;
            MenuItem Mi(string h, string icon, Action a, bool en = true) { var m = new MenuItem { Header = h, Icon = Look.Icon(icon, 14), IsEnabled = en }; m.Click += (_, _) => a(); return m; }
            req.Items.Add(Mi("Ausführen", Icons.Play, () => _ = RunSaved(q)));
            req.Items.Add(Mi("Bearbeiten (in Filter laden)", Icons.Pencil, () => { LoadDefinition(QueryDefinition.FromJson(q.Definition)); _page = "query"; ShowPage(); Toasts.Show("Abfrage geladen – nach Änderung „Abfrage speichern“ › Überschreiben über das Kontextmenü.", "info", 5000); }));
            req.Items.Add(Mi("Mit aktuellen Filtern überschreiben …", Icons.ContentSave, () => _ = SaveCurrent(q).ContinueWith(_ => Ui.Post(() => _ = Load())), Mine(q)));
            req.Items.Add(Mi("Kopieren", Icons.ContentCopy, async () => { await Ui.Save(() => AppState.Svc.SaveQuery(new SavedQuery { Name = q.Name + " (Kopie)", Description = q.Description, Definition = q.Definition }), "Kopie angelegt."); await Load(); }));
            req.Items.Add(Mi("Löschen …", Icons.Delete, async () =>
            {
                if (!await Dialogs.Confirm("Abfrage löschen", $"Gespeicherte Abfrage „{q.Name}“ löschen?", "Löschen", true)) return;
                await Ui.Save(() => AppState.Svc.Delete("saved_queries", q.Id), "Abfrage gelöscht."); await Load();
            }, Mine(q)));
        };
        _ = Load();
        var add = Look.Btn("Aktuelle Abfrage speichern", Icons.ContentSave, "header", async () => { await SaveCurrent(null); await Load(); });
        return Look.Card(g, "Gespeicherte Abfragen", Icons.FolderOpen, Look.H(8, Look.IconBtn(Icons.Refresh, "Aktualisieren", () => _ = Load(), "onblue"), add));
    }

    // ======================================================================= Beispielabfragen (18.13)

    static List<long> TypesLike(params string[] parts) =>
        Md.Of(Cat.InterventionType, true).Where(l => parts.Any(p => l.Name.Contains(p, StringComparison.CurrentCultureIgnoreCase) || (l.ShortCode ?? "").Contains(p, StringComparison.CurrentCultureIgnoreCase))).Select(l => l.Id).ToList();

    static QueryDefinition Base(int? year = null)
    {
        var y = year ?? DateTime.Today.Year;
        return new QueryDefinition { DateFrom = $"01.01.{y}", DateTo = $"31.12.{y}" };
    }

    static QueryDefinition WithTypes(QueryDefinition q, params string[] parts)
    {
        var ids = TypesLike(parts);
        if (ids.Count > 0) q.TypeIds = ids; else q.Keyword = string.Join(" ODER ", parts);
        return q;
    }

    static readonly (string label, Func<QueryDefinition> make, string? stats)[] Examples =
    {
        ("Alle Thrombektomien eines Kalenderjahres", () => WithTypes(Base(), "Thrombektomie"), null),
        ("MMA-Embolisationen bei chronischem Subduralhämatom", () => { var q = WithTypes(Base(), "MMA"); q.Keyword = "SDH ODER Subdural*"; return q; }, null),
        ("Alle Interventionen mit SOFIA", () => { var q = Base(); q.DateFrom = null; q.DateTo = null; q.Devices.Add(new DeviceCriterion { ProductName = "Sofia" }); return q; }, null),
        ("Alle HEAL-beschichteten Flow-Diverter", () => { var q = Base(); q.DateFrom = null; q.DateTo = null; q.Level = Levels.Material; q.Devices.Add(new DeviceCriterion { Category = "Flow", Coating = "HEAL" }); return q; }, null),
        ("Thrombektomien bei Patienten über 80 Jahren mit SOFIA", () => { var q = WithTypes(Base(), "Thrombektomie"); q.AgeMin = 81; q.Devices.Add(new DeviceCriterion { ProductName = "Sofia" }); return q; }, null),
        ("Kombination aus Aspiration und Stent-Retriever", () => { var q = Base(); q.DistinctDevices = true; q.Devices.Add(new DeviceCriterion { Category = "Aspiration" }); q.Devices.Add(new DeviceCriterion { Category = "Stent-Retriever" }); return q; }, null),
        ("MMA-Embolisationen mit Onyx", () => { var q = WithTypes(Base(), "MMA"); q.Devices.Add(new DeviceCriterion { ProductName = "Onyx" }); return q; }, null),
        ("Flow-Diverter-Implantationen eines bestimmten Arztes (Arzt wählen)", () => { var q = Base(); q.Devices.Add(new DeviceCriterion { Category = "Flow" }); q.RoleIds = Md.Of(Cat.Role, true).Where(l => (l.Flags & 16384) != 0).Select(l => l.Id).ToList(); return q; }, null),
        ("Alle Interventionen mit einer bestimmten Charge (LOT eintragen)", () => { var q = Base(); q.DateFrom = null; q.DateTo = null; q.Level = Levels.Material; q.Devices.Add(new DeviceCriterion { LotNo = "?" }); return q; }, null),
        ("Vergleich der verwendeten Aspirationskatheter", () => { var q = Base(); q.Level = Levels.Material; q.Devices.Add(new DeviceCriterion { Category = "Aspiration" }); return q; }, "products"),
        ("Aneurysmabehandlungen bei Patienten über 70 Jahren", () => { var q = WithTypes(Base(), "Aneurysma", "Coil", "Flow"); q.AgeMin = 71; return q; }, null),
        ("Diagnostische DSA eines bestimmten Mitarbeiters (Mitarbeiter wählen)", () => WithTypes(Base(), "DSA", "Angiographie"), null),
        ("Alle elektiven Interventionen in ITN", () => { var q = Base(); q.Emergency = "elective"; q.Itn = 1; return q; }, null),
        ("Monatliche Leistungsstatistik", () => Base(), "trend"),
        ("Jährliche Materialstatistik", () => { var q = Base(); q.Level = Levels.Material; return q; }, "mat"),
    };

    void ExamplesMenu()
    {
        var box = new ListBox { Height = 400, ItemsSource = Examples.Select(e => e.label).ToList(), SelectedIndex = 0 };
        _ = Task.Run(async () =>
        {
            string? r = null;
            await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(async () =>
            {
                r = await Dialogs.Show("Beispielhafte wissenschaftliche Abfragen", Look.V(8,
                    new TextBlock { Text = "Vorlagen gemäß Pflichtenheft 18.13. Sie werden in die Filter geladen und können vor der Ausführung beliebig ergänzt werden. Interventionsarten werden über die Stammdatenbezeichnung zugeordnet (sonst Stichwortsuche).", TextWrapping = TextWrapping.Wrap, FontSize = 12, Foreground = Look.MutedBrush }, box),
                    new[] { ("cancel", "Abbrechen", "secondary"), ("ok", "Laden und ausführen", "primary") }, 560, Icons.School);
                if (r != "ok" || box.SelectedIndex < 0) return;
                var ex = Examples[box.SelectedIndex];
                LoadDefinition(ex.make());
                await Run();
                if (ex.stats != null) { _page = "stats"; ShowPage(); }
            });
        });
    }

    // ======================================================================= Berichte (18.15)

    sealed class ReportConfig
    {
        public string Title { get; set; } = "";
        public string Period { get; set; } = "query"; // query | month | year
        public List<string> Sections { get; set; } = new();
        public string? TypeFilter { get; set; }
        public string? Level { get; set; }
    }

    static readonly (string key, string label)[] ReportSections =
    {
        ("kpi", "Kennzahlenübersicht"), ("freq:type", "Interventionen nach Art"), ("trend", "Zeitliche Entwicklung (Monate)"), ("freq:emergency", "Elektiv / Notfall"), ("freq:itn", "ITN"),
        ("freq:anesthesia", "Anästhesieverfahren"), ("age", "Altersverteilung"), ("compare:duration:type", "Interventionsdauer je Art"), ("staffrole", "Mitarbeiter und Beteiligungsrolle"),
        ("freq:main_operator", "Interventionen je Hauptinterventionalist"), ("mat:product", "Material je Produkt"), ("mat:category", "Material je Kategorie"), ("mat:manufacturer", "Material je Hersteller"),
        ("matper:type", "Materialverbrauch je Interventionsart"), ("matper:main_operator", "Materialverbrauch je Interventionalist"), ("combo", "Device-Kombinationen"), ("products", "Produktvergleich"),
        ("freq:diagnosis", "Diagnosen"), ("freq:sex", "Geschlecht (Interventionen)"), ("cross:type:sex", "Interventionsart × Geschlecht"),
    };

    static readonly (string name, ReportConfig cfg)[] ReportTemplates =
    {
        ("Monatsbericht", new() { Title = "Monatsbericht", Period = "month", Sections = new() { "kpi", "freq:type", "freq:emergency", "freq:itn", "freq:main_operator", "mat:category" } }),
        ("Jahresbericht", new() { Title = "Jahresbericht", Period = "year", Sections = new() { "kpi", "trend", "freq:type", "freq:emergency", "freq:itn", "age", "compare:duration:type", "staffrole", "mat:category", "mat:product" } }),
        ("Interventionsstatistik", new() { Title = "Interventionsstatistik", Period = "query", Sections = new() { "kpi", "freq:type", "trend", "compare:duration:type", "freq:anesthesia" } }),
        ("Thrombektomiestatistik", new() { Title = "Thrombektomiestatistik", Period = "year", TypeFilter = "Thrombektomie", Sections = new() { "kpi", "trend", "age", "freq:emergency", "freq:itn", "mat:product", "combo" } }),
        ("Aneurysmabehandlungsstatistik", new() { Title = "Aneurysmabehandlungsstatistik", Period = "year", TypeFilter = "Aneurysma|Coil|Flow", Sections = new() { "kpi", "freq:type", "age", "mat:category", "mat:product", "products" } }),
        ("Mitarbeiterbezogene Leistungsstatistik", new() { Title = "Mitarbeiterbezogene Leistungsstatistik", Period = "year", Sections = new() { "staffrole", "freq:main_operator", "matper:main_operator" } }),
        ("Materialverbrauchsbericht", new() { Title = "Materialverbrauchsbericht", Period = "month", Sections = new() { "kpi", "mat:category", "mat:manufacturer", "mat:product", "matper:type", "products" } }),
        ("Wissenschaftliche Kohortenübersicht", new() { Title = "Wissenschaftliche Kohortenübersicht", Period = "query", Sections = new() { "kpi", "age", "freq:sex", "freq:diagnosis", "freq:type", "compare:duration:type", "mat:category" } }),
    };

    static (List<Sheet> sheets, ChartView? chart) Section(string sec, QueryResult r)
    {
        var p = sec.Split(':');
        var o = new AOpts();
        switch (p[0])
        {
            case "freq": case "matper": o.Dim = p[1]; break;
            case "mat": o.MDim = p[1]; break;
            case "compare": o.Measure = p[1]; o.Dim = p[2]; break;
            case "cross": o.Dim = p[1]; o.Dim2 = p[2]; break;
        }
        return Compute(p[0], o, r);
    }

    Control BuildReportsPage()
    {
        var reports = new List<ReportDef>();
        var saved = new List<SavedQuery>();
        var list = new ListBox { Width = 290 };
        var name = new TextBox { Watermark = "Berichtsname" };
        var source = Cb(new[] { "Aktuelle Filter der Datenabfrage" }, 0, 320);
        var period = Cb(new[] { "Zeitraum der Abfrage", "Monat (bei Erstellung wählen)", "Jahr (bei Erstellung wählen)" }, 0, 260);
        var typeFilter = new TextBox { Watermark = "optional, z. B. Thrombektomie (mehrere mit |)", Width = 300 };
        var charts = new CheckBox { Content = "Diagramme einfügen", IsChecked = true };
        var shared = new CheckBox { Content = "Gemeinsam nutzbar", IsEnabled = AppState.Can(Perm.AnalysisIdentifying) || AppState.Can(Perm.Admin) };
        var secBoxes = ReportSections.Select(s => new CheckBox { Content = s.label, Tag = s.key, Width = 280 }).ToList();
        var secWrap = new WrapPanel(); foreach (var b in secBoxes) secWrap.Children.Add(b);
        ReportDef? cur = null;
        void Show(ReportDef? rd, ReportConfig cfg, string nm)
        {
            cur = rd; name.Text = nm;
            source.SelectedIndex = rd?.QueryId is { } qid ? saved.FindIndex(s => s.Id == qid) + 1 : 0;
            period.SelectedIndex = cfg.Period switch { "month" => 1, "year" => 2, _ => 0 };
            typeFilter.Text = cfg.TypeFilter; shared.IsChecked = rd?.Shared == true;
            foreach (var b in secBoxes) b.IsChecked = cfg.Sections.Contains((string)b.Tag!);
        }
        ReportConfig Cfg() => new()
        {
            Title = (name.Text ?? "Bericht").Trim(), Period = period.SelectedIndex switch { 1 => "month", 2 => "year", _ => "query" },
            TypeFilter = string.IsNullOrWhiteSpace(typeFilter.Text) ? null : typeFilter.Text.Trim(),
            Sections = secBoxes.Where(b => b.IsChecked == true).Select(b => (string)b.Tag!).ToList(),
        };
        async Task Load()
        {
            reports = await Ui.Load(() => AppState.Svc.GetReports()) ?? new();
            saved = await Ui.Load(() => AppState.Svc.GetSavedQueries()) ?? new();
            source.ItemsSource = new[] { "Aktuelle Filter der Datenabfrage" }.Concat(saved.Select(s => "Gespeicherte Abfrage: " + s.Name)).ToList();
            source.SelectedIndex = 0;
            list.Items.Clear();
            list.Items.Add(new ListBoxItem { Content = Look.T("Vorlagen", 11.5, FontWeight.SemiBold, Look.MutedBrush), IsEnabled = false });
            foreach (var t in ReportTemplates) list.Items.Add(new ListBoxItem { Content = Look.H(6, Look.Icon(Icons.FileChart, 14), Look.T(t.name)), Tag = t });
            list.Items.Add(new ListBoxItem { Content = Look.T("Gespeicherte Berichte", 11.5, FontWeight.SemiBold, Look.MutedBrush), IsEnabled = false });
            foreach (var rd in reports) list.Items.Add(new ListBoxItem { Content = Look.H(6, Look.Icon(Icons.FileDocumentOutline, 14), Look.T(rd.Name + (rd.Shared ? " (gemeinsam)" : ""))), Tag = rd });
        }
        list.SelectionChanged += (_, _) =>
        {
            if (list.SelectedItem is not ListBoxItem { Tag: { } tag }) return;
            if (tag is ValueTuple<string, ReportConfig> t) Show(null, t.Item2, t.Item1);
            else if (tag is ReportDef rd)
            {
                ReportConfig cfg; try { cfg = JsonSerializer.Deserialize<ReportConfig>(rd.Config ?? "{}") ?? new(); } catch { cfg = new(); }
                Show(rd, cfg, rd.Name);
            }
        };
        _ = Load().ContinueWith(_ => Ui.Post(() => { if (list.Items.Count > 1) list.SelectedIndex = 1; }));

        async Task<(List<(string?, Sheet)> secs, string subtitle)?> Generate()
        {
            var cfg = Cfg();
            if (cfg.Sections.Count == 0) { Toasts.Show("Bitte mindestens einen Abschnitt wählen.", "warn"); return null; }
            QueryDefinition q;
            if (source.SelectedIndex > 0) q = QueryDefinition.FromJson(saved[source.SelectedIndex - 1].Definition);
            else q = IsBuilt ? ReadDefinition().Clone() : new QueryDefinition();
            if (cfg.TypeFilter != null) WithTypes(q, cfg.TypeFilter.Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
            if (cfg.Period != "query")
            {
                var y = new ComboBox { ItemsSource = Enumerable.Range(0, 16).Select(i => (DateTime.Today.Year - i).ToString()).ToList(), SelectedIndex = cfg.Period == "month" && DateTime.Today.Month == 1 ? 1 : 0, Width = 100 };
                var m = new ComboBox { ItemsSource = Enumerable.Range(1, 12).Select(DateUtil.MonthName).ToList(), SelectedIndex = (DateTime.Today.Month + 10) % 12, Width = 140, IsVisible = cfg.Period == "month" };
                if (await Dialogs.Show("Berichtszeitraum", Look.H(10, Look.Labeled("Jahr", y), Look.Labeled("Monat", m)), new[] { ("cancel", "Abbrechen", "secondary"), ("ok", "Erstellen", "primary") }, 380, Icons.CalendarRange) != "ok") return null;
                var yr = int.Parse((string)y.SelectedItem!);
                if (cfg.Period == "month") { var d = new DateOnly(yr, m.SelectedIndex + 1, 1); q.DateFrom = DateUtil.De2(d); q.DateTo = DateUtil.De2(d.AddMonths(1).AddDays(-1)); }
                else { q.DateFrom = $"01.01.{yr}"; q.DateTo = $"31.12.{yr}"; }
                q.Year = null; q.Month = null;
            }
            q.Columns = new() { "date" };
            var res = await Ui.Load(() => AppState.Svc.RunQuery(q));
            if (res == null) return null;
            var secs = new List<(string?, Sheet)>();
            foreach (var sec in cfg.Sections)
            {
                var (sheets, chart) = Section(sec, res);
                var label = ReportSections.FirstOrDefault(x => x.key == sec).label;
                if (charts.IsChecked == true && chart != null && sec != "kpi") secs.Add((label, new Sheet { Name = label, ImagePng = chart.ToPng(1000, 380) }));
                foreach (var s in sheets) secs.Add((s.Title ?? s.Name, s));
            }
            return (secs, $"{q.DateFrom ?? "…"} – {q.DateTo ?? "…"} · {res.Description}");
        }
        var print = Look.Btn("Drucken / Vorschau", Icons.Printer, "secondary", async () =>
        {
            var g = await Generate(); if (g == null) return;
            await Exporter.PrintWith(Cfg().Title, p => PdfSections.Write(p, g.Value.secs, Exporter.Meta(Cfg().Title, g.Value.subtitle)));
        });
        var pdf = Look.Btn("Als PDF speichern", Icons.FilePdfBox, "primary", async () =>
        {
            var g = await Generate(); if (g == null) return;
            var path = await Exporter.SaveFile(Cfg().Title, "pdf"); if (path == null) return;
            try { PdfSections.Write(path, g.Value.secs, Exporter.Meta(Cfg().Title, g.Value.subtitle)); await Ui.Save(() => AppState.Svc.LogExport("Bericht " + Cfg().Title, "aggregiert, PDF", false)); Toasts.Show("Bericht gespeichert.", "ok"); Exporter.Open(path); }
            catch (Exception ex) { Toasts.Show("PDF fehlgeschlagen: " + ex.Message, "error"); }
        });
        var save = Look.Btn("Bericht speichern", Icons.ContentSave, "secondary", async () =>
        {
            if (string.IsNullOrWhiteSpace(name.Text)) { Toasts.Show("Bitte einen Berichtsnamen angeben.", "warn"); return; }
            var rd = cur ?? new ReportDef();
            rd.Name = name.Text.Trim(); rd.QueryId = source.SelectedIndex > 0 ? saved[source.SelectedIndex - 1].Id : null; rd.Shared = shared.IsChecked == true; rd.Config = JsonSerializer.Serialize(Cfg());
            if ((await Ui.Save(() => AppState.Svc.SaveReport(rd), "Bericht gespeichert.")).ok) await Load();
        });
        var del = Look.Btn("Löschen", Icons.Delete, "ghost", async () =>
        {
            if (cur == null) { Toasts.Show("Vorlagen können nicht gelöscht werden.", "info"); return; }
            if (!await Dialogs.Confirm("Bericht löschen", $"Bericht „{cur.Name}“ löschen?", "Löschen", true)) return;
            if (await Ui.Save(() => AppState.Svc.Delete("reports", cur.Id), "Bericht gelöscht.")) { cur = null; await Load(); }
        });
        var form = Look.V(10,
            Look.H(12, Look.Labeled("Berichtsname", name, 300), Look.Labeled("Datengrundlage", source), Look.Labeled("Zeitraum", period)),
            Look.H(12, Look.Labeled("Interventionsart (Vorgabe)", typeFilter), charts, shared),
            Look.T("Abschnitte", 13, FontWeight.SemiBold), secWrap,
            new TextBlock { Text = "Berichte enthalten ausschließlich aggregierte Daten auf Basis der gewählten Abfrage (Filter, Zeitraum). Bezugsgrößen und fehlende Werte werden je Tabelle ausgewiesen.", TextWrapping = TextWrapping.Wrap, FontSize = 12, Foreground = Look.MutedBrush },
            Look.H(8, pdf, print, save, del));
        var left = Look.Card(list, "Berichte", Icons.FileChart);
        left.Margin = new Thickness(0, 0, 12, 0);
        var right = Look.Card(new ScrollViewer { Content = new Border { Padding = new Thickness(16), Child = form } }, "Bericht konfigurieren", Icons.Tune);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        grid.Children.Add(left); Grid.SetColumn(right, 1); grid.Children.Add(right);
        return grid;
    }
}
