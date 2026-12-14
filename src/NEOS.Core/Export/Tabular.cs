using System.Globalization;
using System.Text;
using ClosedXML.Excel;

namespace NEOS.Core.Export;

public sealed class Sheet
{
    public string Name { get; set; } = "Daten";
    public string? Title { get; set; }
    public List<string> Headers { get; set; } = new();
    public List<string> Types { get; set; } = new(); // text|num|date|bool
    public List<List<string?>> Rows { get; set; } = new();
    /// <summary>Optionale Hintergrundfarben je Zelle (#RRGGBB) bzw. Zeilenbeschriftungsfarben.</summary>
    public Func<int, int, string?>? CellColor { get; set; }
    /// <summary>Optionale Schriftfarben je Zelle (#RRGGBB).</summary>
    public Func<int, int, string?>? CellTextColor { get; set; }
    /// <summary>Optionale Untertitelzeile (z. B. Filter, Zeitraum) für Druck/PDF.</summary>
    public string? Subtitle { get; set; }
    public List<double>? ColumnWidths { get; set; }
    public bool Landscape { get; set; } = true;
    public bool WrapText { get; set; }
    /// <summary>Optionales Bild (PNG, z. B. Diagramm) statt Tabelle – nur für PDF/Druck.</summary>
    public byte[]? ImagePng { get; set; }
}

public static class Tabular
{
    public static void WriteCsv(string path, Sheet s, string separator = ";")
    {
        var sb = new StringBuilder();
        string Q(string? v)
        {
            if (v is null) return "";
            // Schutz vor Formelinjektion in Tabellenkalkulationen
            if (v.Length > 0 && "=+-@\t\r".Contains(v[0]) && !double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out _)) v = "'" + v;
            return v.Contains(separator) || v.Contains('"') || v.Contains('\n') || v.Contains('\r') ? "\"" + v.Replace("\"", "\"\"") + "\"" : v;
        }
        sb.AppendLine(string.Join(separator, s.Headers.Select(Q)));
        foreach (var r in s.Rows)
            sb.AppendLine(string.Join(separator, r.Select((v, i) =>
                Q(i < s.Types.Count && s.Types[i] == "num" && separator == ";" && v != null ? v.Replace('.', ',') : v))));
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
    }

    public static void WriteXlsx(string path, IEnumerable<Sheet> sheets)
    {
        using var wb = new XLWorkbook();
        foreach (var s in sheets.Where(x => x.ImagePng == null))
        {
            var name = new string(s.Name.Where(ch => !"[]*?/\\:".Contains(ch)).ToArray());
            var ws = wb.Worksheets.Add(name.Length > 31 ? name[..31] : name.Length == 0 ? "Daten" : name);
            int r0 = 1;
            if (s.Title != null)
            {
                ws.Cell(1, 1).Value = s.Title;
                ws.Cell(1, 1).Style.Font.Bold = true; ws.Cell(1, 1).Style.Font.FontSize = 13;
                ws.Cell(1, 1).Style.Font.FontColor = XLColor.FromHtml("#13396E");
                r0 = 3;
            }
            for (int c = 0; c < s.Headers.Count; c++)
            {
                var cell = ws.Cell(r0, c + 1);
                cell.Value = s.Headers[c];
                cell.Style.Font.Bold = true;
                cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#1F5FA8");
                cell.Style.Font.FontColor = XLColor.White;
                cell.Style.Alignment.WrapText = true;
                cell.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
            }
            for (int i = 0; i < s.Rows.Count; i++)
            {
                var row = s.Rows[i];
                for (int c = 0; c < row.Count && c < s.Headers.Count; c++)
                {
                    var v = row[c];
                    var cell = ws.Cell(r0 + 1 + i, c + 1);
                    var type = c < s.Types.Count ? s.Types[c] : "text";
                    if (v is null) { }
                    else if (type == "num" && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) cell.Value = d;
                    else if (type == "date" && v.Length == 10 && DateTime.TryParseExact(v, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt))
                    { cell.Value = dt; cell.Style.DateFormat.Format = "dd.mm.yyyy"; }
                    else cell.Value = v;
                    cell.Style.Alignment.WrapText = s.WrapText || (v?.Contains('\n') ?? false);
                    cell.Style.Alignment.Vertical = XLAlignmentVerticalValues.Top;
                    if (s.CellColor?.Invoke(i, c) is { } col) cell.Style.Fill.BackgroundColor = XLColor.FromHtml(col);
                    if (s.CellTextColor?.Invoke(i, c) is { } tcol) cell.Style.Font.FontColor = XLColor.FromHtml(tcol);
                    cell.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
                    cell.Style.Border.OutsideBorderColor = XLColor.FromHtml("#D5DEE9");
                }
            }
            if (s.Rows.Count > 0 && s.Headers.Count > 0)
            {
                ws.Range(r0, 1, r0 + s.Rows.Count, s.Headers.Count).SetAutoFilter();
                ws.SheetView.FreezeRows(r0);
            }
            for (int c = 1; c <= s.Headers.Count; c++)
            {
                if (s.ColumnWidths != null && c - 1 < s.ColumnWidths.Count) ws.Column(c).Width = s.ColumnWidths[c - 1];
                else { ws.Column(c).AdjustToContents(r0, Math.Min(r0 + 500, r0 + s.Rows.Count)); if (ws.Column(c).Width > 60) ws.Column(c).Width = 60; }
            }
            ws.PageSetup.PageOrientation = s.Landscape ? XLPageOrientation.Landscape : XLPageOrientation.Portrait;
            ws.PageSetup.PaperSize = XLPaperSize.A4Paper;
            ws.PageSetup.FitToPages(1, 0);
        }
        wb.SaveAs(path);
    }
}
