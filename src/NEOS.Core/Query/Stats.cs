using NEOS.Core.Util;

namespace NEOS.Core.Query;

/// <summary>Deskriptive Kennzahlen eines numerischen Merkmals. Fehlende Werte werden gezählt, nie ersetzt.</summary>
public class Descriptive
{
    public int N { get; set; }
    public int Missing { get; set; }
    public double? Mean { get; set; }
    public double? Median { get; set; }
    public double? Sd { get; set; }
    public double? Q1 { get; set; }
    public double? Q3 { get; set; }
    public double? Min { get; set; }
    public double? Max { get; set; }
    public double? Iqr => Q1 is { } a && Q3 is { } b ? b - a : null;
    public double? Sum { get; set; }
}

public class FrequencyRow
{
    public string Value { get; set; } = "";
    public int Count { get; set; }
    /// <summary>Prozent bezogen auf gültige (nicht fehlende) Werte.</summary>
    public double? PercentValid { get; set; }
    /// <summary>Prozent bezogen auf alle Datensätze inkl. fehlender Werte.</summary>
    public double PercentTotal { get; set; }
    public bool IsMissing { get; set; }
}

public class CrossTab
{
    public List<string> RowValues { get; set; } = new();
    public List<string> ColValues { get; set; } = new();
    public int[,] Counts { get; set; } = new int[0, 0];
    public int Total { get; set; }
}

/// <summary>
/// Statistikfunktionen. Quantile nach Hyndman &amp; Fan Typ 7 (lineare Interpolation, Standard in R/Excel QUARTIL.INKL);
/// Standardabweichung als Stichproben-SD (n−1).
/// </summary>
public static class Stats
{
    public const string MissingLabel = "(fehlend)";

    public static Descriptive Describe(IEnumerable<double?> values)
    {
        var all = values.ToList();
        var v = all.Where(x => x.HasValue && !double.IsNaN(x.Value)).Select(x => x!.Value).OrderBy(x => x).ToArray();
        var d = new Descriptive { N = v.Length, Missing = all.Count - v.Length };
        if (v.Length == 0) return d;
        d.Sum = v.Sum();
        d.Mean = v.Average();
        d.Min = v[0];
        d.Max = v[^1];
        d.Median = Quantile(v, 0.5);
        d.Q1 = Quantile(v, 0.25);
        d.Q3 = Quantile(v, 0.75);
        if (v.Length > 1)
        {
            var m = d.Mean.Value;
            d.Sd = Math.Sqrt(v.Sum(x => (x - m) * (x - m)) / (v.Length - 1));
        }
        return d;
    }

    /// <summary>Quantil Typ 7 einer aufsteigend sortierten Folge.</summary>
    public static double Quantile(double[] sorted, double p)
    {
        if (sorted.Length == 0) return double.NaN;
        if (sorted.Length == 1) return sorted[0];
        var h = (sorted.Length - 1) * p;
        var lo = (int)Math.Floor(h);
        var hi = Math.Min(lo + 1, sorted.Length - 1);
        return sorted[lo] + (h - lo) * (sorted[hi] - sorted[lo]);
    }

    public static List<FrequencyRow> Frequencies(IEnumerable<string?> values, bool includeMissing = true, bool sortByCount = true)
    {
        var all = values.ToList();
        int total = all.Count;
        var valid = all.Where(v => !string.IsNullOrWhiteSpace(v)).ToList();
        int missing = total - valid.Count;
        var groups = valid.GroupBy(v => v!.Trim()).Select(g => new FrequencyRow
        {
            Value = g.Key,
            Count = g.Count(),
            PercentValid = valid.Count == 0 ? null : 100.0 * g.Count() / valid.Count,
            PercentTotal = total == 0 ? 0 : 100.0 * g.Count() / total,
        });
        var list = sortByCount ? groups.OrderByDescending(g => g.Count).ThenBy(g => g.Value, StringComparer.CurrentCulture).ToList()
                               : groups.OrderBy(g => g.Value, StringComparer.CurrentCulture).ToList();
        if (includeMissing && missing > 0)
            list.Add(new FrequencyRow { Value = MissingLabel, Count = missing, PercentValid = null, PercentTotal = 100.0 * missing / total, IsMissing = true });
        return list;
    }

    /// <summary>Häufigkeiten mehrwertiger Merkmale (z. B. mehrere Interventionsarten je Intervention, durch '; ' getrennt).
    /// Prozentwerte beziehen sich auf die Anzahl der Datensätze (Mehrfachnennungen möglich).</summary>
    public static List<FrequencyRow> MultiFrequencies(IEnumerable<string?> values, string separator = "; ")
    {
        var all = values.ToList();
        int total = all.Count;
        int missing = all.Count(string.IsNullOrWhiteSpace);
        var tokens = all.Where(v => !string.IsNullOrWhiteSpace(v))
            .SelectMany(v => v!.Split(separator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct());
        var list = tokens.GroupBy(t => t).Select(g => new FrequencyRow
        {
            Value = g.Key, Count = g.Count(),
            PercentValid = total - missing == 0 ? null : 100.0 * g.Count() / (total - missing),
            PercentTotal = total == 0 ? 0 : 100.0 * g.Count() / total
        }).OrderByDescending(r => r.Count).ThenBy(r => r.Value).ToList();
        if (missing > 0) list.Add(new FrequencyRow { Value = MissingLabel, Count = missing, PercentTotal = 100.0 * missing / total, IsMissing = true });
        return list;
    }

    public static CrossTab Cross(IEnumerable<(string? row, string? col)> pairs)
    {
        var p = pairs.Select(x => (r: string.IsNullOrWhiteSpace(x.row) ? MissingLabel : x.row!.Trim(), c: string.IsNullOrWhiteSpace(x.col) ? MissingLabel : x.col!.Trim())).ToList();
        var rows = p.Select(x => x.r).Distinct().OrderBy(x => x == MissingLabel).ThenBy(x => x, StringComparer.CurrentCulture).ToList();
        var cols = p.Select(x => x.c).Distinct().OrderBy(x => x == MissingLabel).ThenBy(x => x, StringComparer.CurrentCulture).ToList();
        var ct = new CrossTab { RowValues = rows, ColValues = cols, Counts = new int[rows.Count, cols.Count], Total = p.Count };
        var ri = rows.Select((r, i) => (r, i)).ToDictionary(x => x.r, x => x.i);
        var ci = cols.Select((c, i) => (c, i)).ToDictionary(x => x.c, x => x.i);
        foreach (var x in p) ct.Counts[ri[x.r], ci[x.c]]++;
        return ct;
    }

    /// <summary>Kennzahlen aus Interventionsfakten. Alter/Geschlecht beziehen sich auf Interventionen (Alter zum Interventionszeitpunkt).</summary>
    public static Kpis ComputeKpis(List<InterventionFact> facts, List<MaterialFact> materials)
    {
        var k = new Kpis
        {
            Interventions = facts.Count,
            Patients = facts.Where(f => f.PatientId.HasValue).Select(f => f.PatientId).Distinct().Count(),
            Cases = facts.Where(f => f.CaseId.HasValue).Select(f => f.CaseId).Distinct().Count(),
            InterventionsWithoutCase = facts.Count(f => !f.CaseId.HasValue),
            DevicePositions = materials.Count,
            DevicesUsed = materials.Where(m => m.Consumed == 1).Sum(m => m.Quantity),
            DevicesImplanted = materials.Where(m => m.Implanted == 1).Sum(m => m.Quantity),
            Age = Describe(facts.Select(f => (double?)f.Age)),
            Duration = Describe(facts.Select(f => (double?)f.Duration)),
            Emergency = facts.Count(f => f.Emergency == 1),
            Elective = facts.Count(f => f.Emergency == 0),
            UrgencyMissing = facts.Count(f => f.Emergency is null),
            ItnYes = facts.Count(f => f.Itn == 1),
            ItnNo = facts.Count(f => f.Itn == 0),
            ItnMissing = facts.Count(f => f.Itn is null),
        };
        // Geschlechterverteilung auf Patientenebene (jeder Patient einmal)
        var bySex = facts.Where(f => f.PatientId.HasValue).GroupBy(f => f.PatientId).Select(g => g.First().Sex).ToList();
        k.Male = bySex.Count(s => s == "m");
        k.Female = bySex.Count(s => s == "w");
        k.Diverse = bySex.Count(s => s == "d");
        k.SexMissing = bySex.Count(s => s is not ("m" or "w" or "d"));
        k.Reference = "Alter und Dauer: bezogen auf Interventionen (Alter zum Interventionszeitpunkt). Geschlecht: bezogen auf unterschiedliche Patienten. Devices: Summe der Stückzahlen mit Status verwendet/implantiert bzw. ohne Status.";
        return k;
    }

    public static string SexLabel(string? s) => s switch { "m" => "männlich", "w" => "weiblich", "d" => "divers", _ => "" };

    public static string FormatDescriptive(Descriptive d, string unit = "")
    {
        if (d.N == 0) return $"n = 0 (fehlend: {d.Missing})";
        return $"n = {d.N}, fehlend = {d.Missing}; MW {Text.Num(d.Mean)}{unit} (SD {Text.Num(d.Sd)}); Median {Text.Num(d.Median)}{unit} (IQR {Text.Num(d.Q1)}–{Text.Num(d.Q3)}); Min {Text.Num(d.Min)}, Max {Text.Num(d.Max)}";
    }
}
