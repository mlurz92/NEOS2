using SkiaSharp;

namespace NEOS.Core.Export;

/// <summary>Kopf-/Fußzeilenangaben für PDF-Ausgaben.</summary>
public sealed class PdfMeta
{
    public string Title { get; set; } = "";
    public string? Subtitle { get; set; }
    public string? Clinic { get; set; }
    public string? CreatedBy { get; set; }
    public byte[]? LogoPng { get; set; }
    public bool Landscape { get; set; } = true;
    /// <summary>Hinweis in der Fußzeile, z. B. „Testbetrieb – fiktive Daten“ oder „Pseudonymisiert“.</summary>
    public string? Notice { get; set; }
}

/// <summary>Mehrseitiges PDF (A4) mit NEOS-Kopf- und Fußzeile. Inhalte werden über <see cref="Canvas"/> im Bereich <see cref="Body"/> gezeichnet.</summary>
public sealed class PdfWriter : IDisposable
{
    public const float Mm = 72f / 25.4f;
    readonly SKDocument _doc;
    readonly Stream _fs;
    readonly PdfMeta _meta;
    readonly SKBitmap? _logo;
    readonly List<Action<SKCanvas, int, int>> _footers = new();
    public SKCanvas Canvas { get; private set; } = null!;
    public SKRect Body { get; private set; }
    public float Width { get; }
    public float Height { get; }
    public int Page { get; private set; }
    readonly string _created;

    public static SKTypeface Regular { get; } = Load(SKFontStyle.Normal);
    public static SKTypeface Bold { get; } = Load(SKFontStyle.Bold);

    static SKTypeface Load(SKFontStyle st)
    {
        foreach (var fam in new[] { "Segoe UI", "Inter", "Arial", "DejaVu Sans", "Liberation Sans" })
        {
            var t = SKTypeface.FromFamilyName(fam, st);
            if (t != null && string.Equals(t.FamilyName, fam, StringComparison.OrdinalIgnoreCase)) return t;
        }
        return SKTypeface.FromFamilyName(null, st) ?? SKTypeface.Default;
    }

    public PdfWriter(string path, PdfMeta meta) : this(File.Create(path), meta) { }

    public PdfWriter(Stream stream, PdfMeta meta)
    {
        _meta = meta;
        Width = (meta.Landscape ? 297 : 210) * Mm;
        Height = (meta.Landscape ? 210 : 297) * Mm;
        _fs = stream;
        _doc = SKDocument.CreatePdf(_fs, new SKDocumentPdfMetadata
        {
            Title = meta.Title, Author = meta.CreatedBy ?? "", Creator = "NEOS", Producer = "NEOS", Creation = DateTime.Now, Modified = DateTime.Now,
        });
        if (meta.LogoPng != null) try { _logo = SKBitmap.Decode(meta.LogoPng); } catch { _logo = null; }
        _created = DateTime.Now.ToString("dd.MM.yyyy HH:mm");
        NewPage();
    }

    public void NewPage()
    {
        if (Page > 0) _doc.EndPage();
        Page++;
        Canvas = _doc.BeginPage(Width, Height);
        float m = 12 * Mm;
        float top = m;
        // Kopf: Logo links, Titel, Klinik rechts
        float logoH = 11 * Mm;
        float x = m;
        if (_logo != null)
        {
            float w = logoH * _logo.Width / _logo.Height;
            Canvas.DrawBitmap(_logo, new SKRect(m, top, m + w, top + logoH), new SKPaint { FilterQuality = SKFilterQuality.High, IsAntialias = true });
            x = m + w + 5 * Mm;
        }
        using (var p = TextPaint(15, true, "#13396E")) Canvas.DrawText(Fit(_meta.Title, p, Width - x - m - 70 * Mm), x, top + 5.2f * Mm, p);
        if (_meta.Subtitle != null) using (var p = TextPaint(9, false, "#4A5A70")) Canvas.DrawText(Fit(_meta.Subtitle, p, Width - x - m - 70 * Mm), x, top + 9.6f * Mm, p);
        if (_meta.Clinic != null)
            using (var p = TextPaint(8.5f, false, "#4A5A70"))
            {
                var lines = _meta.Clinic.Split('\n');
                for (int i = 0; i < lines.Length; i++)
                {
                    var w = p.MeasureText(lines[i]);
                    Canvas.DrawText(lines[i], Width - m - w, top + 4 * Mm + i * 4 * Mm, p);
                }
            }
        float lineY = top + logoH + 2.5f * Mm;
        using (var lp = new SKPaint { Color = SKColor.Parse("#1F5FA8"), StrokeWidth = 1.2f, IsAntialias = true }) Canvas.DrawLine(m, lineY, Width - m, lineY, lp);
        Body = new SKRect(m, lineY + 4 * Mm, Width - m, Height - m - 6 * Mm);
    }

    /// <summary>Fußzeilen werden erst am Ende gezeichnet, damit die Gesamtseitenzahl bekannt ist – daher Seiteninhalte nicht nachträglich ändern.</summary>
    void DrawFooter(SKCanvas c, int page, int total)
    {
        float m = 12 * Mm;
        float y = Height - m;
        using var lp = new SKPaint { Color = SKColor.Parse("#CFDAE7"), StrokeWidth = 0.8f };
        c.DrawLine(m, y - 4.5f * Mm, Width - m, y - 4.5f * Mm, lp);
        using var p = TextPaint(7.5f, false, "#5B6B82");
        var left = $"NEOS · erstellt {_created}" + (_meta.CreatedBy != null ? $" von {_meta.CreatedBy}" : "") + (_meta.Notice != null ? " · " + _meta.Notice : "");
        c.DrawText(Fit(left, p, Width - 2 * m - 30 * Mm), m, y - 1 * Mm, p);
        var right = $"Seite {page}" + (total > 0 ? $" von {total}" : "");
        c.DrawText(right, Width - m - p.MeasureText(right), y - 1 * Mm, p);
    }

    public void Dispose()
    {
        // Skia-PDF erlaubt kein nachträgliches Zeichnen auf abgeschlossenen Seiten; Fußzeile mit "Seite n" (Gesamtzahl wird vorab vom Aufrufer per EstimatePages gesetzt).
        DrawFooter(Canvas, Page, TotalPages);
        _doc.EndPage();
        _doc.Close();
        _doc.Dispose();
        _fs.Dispose();
        _logo?.Dispose();
    }

    /// <summary>Wird beim Seitenwechsel aufgerufen, um die Fußzeile der beendeten Seite zu zeichnen.</summary>
    public int TotalPages { get; set; }

    public void FinishPageAndNew()
    {
        DrawFooter(Canvas, Page, TotalPages);
        NewPage();
    }

    public static SKPaint TextPaint(float size, bool bold, string color) => new()
    {
        Typeface = bold ? Bold : Regular, TextSize = size, Color = SKColor.Parse(color), IsAntialias = true, SubpixelText = true,
    };

    public static string Fit(string text, SKPaint p, float maxW)
    {
        if (p.MeasureText(text) <= maxW) return text;
        while (text.Length > 1 && p.MeasureText(text + "…") > maxW) text = text[..^1];
        return text + "…";
    }

    /// <summary>Zeilenumbruch nach Wörtern (und harte Umbrüche).</summary>
    public static List<string> Wrap(string? text, SKPaint p, float maxW)
    {
        var result = new List<string>();
        if (string.IsNullOrEmpty(text)) { result.Add(""); return result; }
        foreach (var para in text.Replace("\r", "").Split('\n'))
        {
            var words = para.Split(' ');
            var line = "";
            foreach (var w0 in words)
            {
                var w = w0;
                var cand = line.Length == 0 ? w : line + " " + w;
                if (p.MeasureText(cand) <= maxW) { line = cand; continue; }
                if (line.Length > 0) { result.Add(line); line = ""; }
                while (p.MeasureText(w) > maxW && w.Length > 1)
                {
                    int n = w.Length;
                    while (n > 1 && p.MeasureText(w[..n]) > maxW) n--;
                    result.Add(w[..n]); w = w[n..];
                }
                line = w;
            }
            result.Add(line);
        }
        return result;
    }
}

/// <summary>Tabellenausgabe als PDF (Druck und PDF-Export aller Tabellen); mehrere Abschnitte mit Zwischenüberschrift möglich.</summary>
public static class PdfTable
{
    public static void Write(string path, Sheet s, PdfMeta meta) => PdfSections.Write(path, new List<(string?, Sheet)> { (null, s) }, meta);
}

public static class PdfSections
{
    const float Fs = 7.6f, Pad = 3f;

    public static void Write(string path, IReadOnlyList<(string? heading, Sheet sheet)> sections, PdfMeta meta)
    {
        if (sections.Count > 0) meta.Landscape = sections[0].sheet.Landscape;
        int pages;
        using (var dry = new PdfWriter(new MemoryStream(), meta)) { Render(dry, sections); pages = dry.Page; }
        using var pdf = new PdfWriter(path, meta) { TotalPages = pages };
        Render(pdf, sections);
    }

    public static void Render(PdfWriter pdf, IReadOnlyList<(string? heading, Sheet sheet)> sections)
    {
        float y = pdf.Body.Top;
        using var tp = PdfWriter.TextPaint(Fs, false, "#1B2B44");
        using var hp = PdfWriter.TextPaint(Fs, true, "#FFFFFF");
        using var sp = PdfWriter.TextPaint(11, true, "#13396E");
        using var grid = new SKPaint { Color = SKColor.Parse("#D5DEE9"), StrokeWidth = 0.5f, Style = SKPaintStyle.Stroke };
        using var hdrBg = new SKPaint { Color = SKColor.Parse("#1F5FA8") };
        using var zebra = new SKPaint { Color = SKColor.Parse("#F6F9FC") };
        float lineH = Fs * 1.32f;
        if (sections.Count == 0 || sections.All(x => x.sheet.Rows.Count == 0 && x.sheet.ImagePng == null))
        {
            using var ep = PdfWriter.TextPaint(9, false, "#5B6B82");
            pdf.Canvas.DrawText("Keine Einträge.", pdf.Body.Left + Pad, y + 14, ep);
            return;
        }
        foreach (var (heading, s) in sections)
        {
            float pageW = pdf.Body.Width;
            if (s.ImagePng != null)
            {
                using var img = SKBitmap.Decode(s.ImagePng);
                if (img == null) continue;
                float iw = Math.Min(pageW, img.Width / 2f), ih = img.Height * iw / img.Width;
                float hh = heading != null ? 18 : 0;
                if (ih > pdf.Body.Height - hh) { ih = pdf.Body.Height - hh; iw = img.Width * ih / img.Height; }
                if (y > pdf.Body.Top && y + hh + ih > pdf.Body.Bottom) { pdf.FinishPageAndNew(); y = pdf.Body.Top; }
                if (heading != null) { pdf.Canvas.DrawText(heading, pdf.Body.Left, y + 11, sp); y += hh; }
                using (var ip = new SKPaint { IsAntialias = true, FilterQuality = SKFilterQuality.High })
                    pdf.Canvas.DrawBitmap(img, new SKRect(pdf.Body.Left, y, pdf.Body.Left + iw, y + ih), ip);
                y += ih + 12;
                continue;
            }
            int n = s.Headers.Count;
            if (n == 0) continue;
            var w = new float[n];
            for (int c = 0; c < n; c++)
            {
                float mx = hp.MeasureText(s.Headers[c]) + 2 * Pad;
                foreach (var r in s.Rows.Take(400)) if (c < r.Count && r[c] != null) mx = Math.Max(mx, tp.MeasureText(r[c]!.Split('\n')[0]) + 2 * Pad);
                w[c] = s.ColumnWidths != null && c < s.ColumnWidths.Count ? (float)s.ColumnWidths[c] * 5.2f : Math.Min(mx, 190);
                w[c] = Math.Max(w[c], 22);
            }
            float total = w.Sum();
            for (int c = 0; c < n; c++) w[c] = w[c] * pageW / total;
            var wrapped = s.Rows.Select(r => Enumerable.Range(0, n).Select(c => PdfWriter.Wrap(c < r.Count ? r[c] : null, tp, w[c] - 2 * Pad)).ToList()).ToList();
            var heights = wrapped.Select(cells => cells.Max(l => l.Count) * lineH + 2 * Pad).ToList();
            var hdrLines = Enumerable.Range(0, n).Select(c => PdfWriter.Wrap(s.Headers[c], hp, w[c] - 2 * Pad)).ToList();
            float hdrH = hdrLines.Max(l => l.Count) * lineH + 2 * Pad + 1;
            float headingH = heading != null ? 18 : 0;
            // Abschnitt beginnt auf neuer Seite, wenn Überschrift + Kopf + erste Zeile nicht mehr passen
            if (y > pdf.Body.Top && y + headingH + hdrH + (heights.Count > 0 ? heights[0] : 14) > pdf.Body.Bottom) { pdf.FinishPageAndNew(); y = pdf.Body.Top; }
            if (heading != null)
            {
                pdf.Canvas.DrawText(heading, pdf.Body.Left, y + 11, sp);
                y += headingH;
            }
            void Header()
            {
                float x = pdf.Body.Left;
                pdf.Canvas.DrawRect(new SKRect(x, y, x + pageW, y + hdrH), hdrBg);
                for (int c = 0; c < n; c++)
                {
                    for (int i = 0; i < hdrLines[c].Count; i++) pdf.Canvas.DrawText(hdrLines[c][i], x + Pad, y + Pad + Fs + i * lineH, hp);
                    x += w[c];
                }
                y += hdrH;
            }
            Header();
            if (s.Rows.Count == 0)
            {
                using var ep = PdfWriter.TextPaint(8, false, "#5B6B82");
                pdf.Canvas.DrawText("Keine Einträge.", pdf.Body.Left + Pad, y + 11, ep);
                y += 16;
            }
            for (int r = 0; r < s.Rows.Count; r++)
            {
                float h = heights[r];
                if (y + h > pdf.Body.Bottom) { pdf.FinishPageAndNew(); y = pdf.Body.Top; Header(); }
                float x = pdf.Body.Left;
                if (r % 2 == 1) pdf.Canvas.DrawRect(new SKRect(x, y, x + pageW, y + h), zebra);
                for (int c = 0; c < n; c++)
                {
                    var bg = s.CellColor?.Invoke(r, c);
                    var fg = s.CellTextColor?.Invoke(r, c);
                    if (bg != null && SKColor.TryParse(bg, out var bc))
                    {
                        using var bp = new SKPaint { Color = bc, IsAntialias = true };
                        var cw = Math.Min(w[c] - 4, tp.MeasureText(wrapped[r][c].FirstOrDefault() ?? "") + 2 * Pad + 2);
                        pdf.Canvas.DrawRoundRect(new SKRoundRect(new SKRect(x + 2, y + 1.5f, x + 2 + cw, y + h - 1.5f), 2), bp);
                    }
                    using var cp = fg != null && SKColor.TryParse(fg, out var fc) ? new SKPaint { Typeface = PdfWriter.Bold, TextSize = Fs, Color = fc, IsAntialias = true } : null;
                    var paint = cp ?? tp;
                    for (int i = 0; i < wrapped[r][c].Count; i++) pdf.Canvas.DrawText(wrapped[r][c][i], x + Pad + (bg != null ? 1 : 0), y + Pad + Fs + i * lineH, paint);
                    pdf.Canvas.DrawRect(new SKRect(x, y, x + w[c], y + h), grid);
                    x += w[c];
                }
                y += h;
            }
            y += 10;
        }
    }
}
