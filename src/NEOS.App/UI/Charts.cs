using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using NEOS.Core.Query;

namespace NEOS.App.UI;

public enum ChartKind { Column, Bar, Line, Donut, Pie, Histogram, Box, GroupedColumn }

/// <summary>
/// Leichtgewichtiges, vektorbasiertes Diagramm (keine externe Bibliothek, keine Netzwerkzugriffe).
/// Säulen, Balken, Linie, Kreis/Ring, Histogramm, Boxplot, gruppierte Säulen. Fehlende Werte werden nicht dargestellt
/// (sie sind in der Legende/Fußzeile ausgewiesen), nie als 0 ersetzt.
/// </summary>
public sealed class ChartView : Control
{
    public static readonly string[] Palette =
    {
        "#1F5FA8", "#2E9E8F", "#F0A23B", "#7A5CC4", "#D9534F", "#5BA4E6", "#8CBF3F", "#C77DBA", "#9AA6B8", "#E0C341", "#4B6A8F", "#E07B39",
    };

    public ChartKind Kind { get; set; } = ChartKind.Column;
    public string? Title { get; set; }
    public string? Footer { get; set; }
    public string ValueFormat { get; set; } = "#,0.#";
    public string? Unit { get; set; }
    public List<(string label, double value)> Items { get; set; } = new();
    /// <summary>Gruppierte Säulen: Serienname → Werte je Kategorie (Items liefern die Kategorien).</summary>
    public List<(string series, double?[] values)> Series { get; set; } = new();
    public List<(string label, Descriptive d)> Boxes { get; set; } = new();
    public int TopN { get; set; } = 0;

    public ChartView() { MinHeight = 220; ClipToBounds = true; }

    static IBrush Br(string hex) => new SolidColorBrush(Color.Parse(hex));
    static readonly IBrush TextBr = new SolidColorBrush(Look.Text), MutedBr = new SolidColorBrush(Look.TextMuted);
    static readonly Pen GridPen = new(new SolidColorBrush(Color.Parse("#E3E9F1")), 1), AxisPen = new(new SolidColorBrush(Color.Parse("#B8C5D6")), 1);
    static readonly Typeface Tf = new("Segoe UI, Inter, Arial"), TfB = new("Segoe UI, Inter, Arial", FontStyle.Normal, FontWeight.SemiBold);

    static FormattedText Ft(string s, double size, IBrush br, bool bold = false) =>
        new(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, bold ? TfB : Tf, size, br);

    static string ClipText(string s, double size, double maxW)
    {
        if (Ft(s, size, TextBr).Width <= maxW) return s;
        while (s.Length > 1 && Ft(s + "…", size, TextBr).Width > maxW) s = s[..^1];
        return s + "…";
    }

    string F(double v) => v.ToString(ValueFormat, CultureInfo.GetCultureInfo("de-DE")) + (Unit ?? "");

    List<(string label, double value)> Data()
    {
        if (TopN <= 0 || Items.Count <= TopN) return Items;
        var top = Items.OrderByDescending(i => i.value).Take(TopN).ToList();
        var rest = Items.Except(top).Sum(i => i.value);
        if (rest > 0) top.Add(("Sonstige", rest));
        return top;
    }

    static double Nice(double max)
    {
        if (max <= 0) return 1;
        var exp = Math.Pow(10, Math.Floor(Math.Log10(max)));
        var f = max / exp;
        return (f <= 1 ? 1 : f <= 2 ? 2 : f <= 2.5 ? 2.5 : f <= 5 ? 5 : 10) * exp;
    }

    public override void Render(DrawingContext ctx)
    {
        var b = new Rect(Bounds.Size);
        ctx.FillRectangle(Brushes.White, b);
        double top = 6;
        if (!string.IsNullOrEmpty(Title)) { ctx.DrawText(Ft(Title, 13, TextBr, true), new Point(10, 6)); top = 30; }
        double bottom = b.Height - 6;
        if (!string.IsNullOrEmpty(Footer)) { var ft = Ft(ClipText(Footer, 10.5, b.Width - 20), 10.5, MutedBr); bottom -= 16; ctx.DrawText(ft, new Point(10, bottom + 2)); }
        var area = new Rect(10, top, Math.Max(10, b.Width - 20), Math.Max(10, bottom - top));
        bool empty = Kind == ChartKind.Box ? Boxes.All(x => x.d.N == 0) : Items.Count == 0 || Items.All(i => i.value == 0) && Series.Count == 0;
        if (empty)
        {
            var t = Ft("Keine Daten für die gewählten Filter", 12, MutedBr);
            ctx.DrawText(t, new Point(area.Center.X - t.Width / 2, area.Center.Y - t.Height / 2));
            return;
        }
        switch (Kind)
        {
            case ChartKind.Bar: DrawBars(ctx, area); break;
            case ChartKind.Donut: case ChartKind.Pie: DrawPie(ctx, area, Kind == ChartKind.Donut); break;
            case ChartKind.Box: DrawBoxes(ctx, area); break;
            case ChartKind.GroupedColumn: DrawGrouped(ctx, area); break;
            default: DrawColumns(ctx, area, Kind == ChartKind.Line, Kind == ChartKind.Histogram); break;
        }
    }

    void YAxis(DrawingContext ctx, Rect plot, double max)
    {
        for (int i = 0; i <= 4; i++)
        {
            var y = plot.Bottom - plot.Height * i / 4;
            ctx.DrawLine(i == 0 ? AxisPen : GridPen, new Point(plot.Left, y), new Point(plot.Right, y));
            var t = Ft((max * i / 4).ToString("0.##", CultureInfo.GetCultureInfo("de-DE")), 10, MutedBr);
            ctx.DrawText(t, new Point(plot.Left - t.Width - 5, y - t.Height / 2));
        }
    }

    void DrawColumns(DrawingContext ctx, Rect area, bool line, bool hist)
    {
        var d = Data();
        var max = Nice(d.Max(x => x.value) * 1.08);
        var plot = new Rect(area.Left + 38, area.Top + 6, area.Width - 44, area.Height - 30);
        YAxis(ctx, plot, max);
        var n = d.Count;
        var slot = plot.Width / n;
        var bw = hist ? slot - 1 : Math.Min(46, slot * 0.66);
        var step = Math.Max(1, (int)Math.Ceiling(n / (plot.Width / 42)));
        Point? prev = null;
        var brush = Br(Palette[0]);
        for (int i = 0; i < n; i++)
        {
            var (label, v) = d[i];
            var cx = plot.Left + slot * i + slot / 2;
            var h = plot.Height * v / max;
            if (line)
            {
                var p = new Point(cx, plot.Bottom - h);
                if (prev is { } pp) ctx.DrawLine(new Pen(brush, 2.2), pp, p);
                prev = p;
            }
            else
            {
                ctx.FillRectangle(brush, new Rect(cx - bw / 2, plot.Bottom - h, bw, h), hist ? 0 : 3);
                if (slot > 22 && v > 0) { var t = Ft(F(v), 10, TextBr); ctx.DrawText(t, new Point(cx - t.Width / 2, plot.Bottom - h - t.Height - 1)); }
            }
            if (i % step == 0) { var lt = Ft(ClipText(label, 10, slot * step - 2), 10, MutedBr); ctx.DrawText(lt, new Point(cx - lt.Width / 2, plot.Bottom + 4)); }
        }
        if (line)
            for (int i = 0; i < n; i++)
            {
                var cx = plot.Left + slot * i + slot / 2; var y = plot.Bottom - plot.Height * d[i].value / max;
                ctx.DrawEllipse(Brushes.White, new Pen(brush, 2), new Point(cx, y), 3.5, 3.5);
                if (slot > 30) { var t = Ft(F(d[i].value), 10, TextBr); ctx.DrawText(t, new Point(cx - t.Width / 2, y - t.Height - 4)); }
            }
    }

    void DrawGrouped(DrawingContext ctx, Rect area)
    {
        var cats = Items.Select(i => i.label).ToList();
        if (Series.Count == 0 || cats.Count == 0) return;
        var max = Nice(Series.SelectMany(s => s.values).Where(v => v.HasValue).Select(v => v!.Value).DefaultIfEmpty(1).Max() * 1.08);
        var legendH = 18.0;
        var plot = new Rect(area.Left + 38, area.Top + legendH + 4, area.Width - 44, area.Height - 30 - legendH - 4);
        double lx = area.Left + 38;
        for (int s = 0; s < Series.Count; s++)
        {
            ctx.FillRectangle(Br(Palette[s % Palette.Length]), new Rect(lx, area.Top + 4, 10, 10), 2);
            var t = Ft(ClipText(Series[s].series, 10.5, 140), 10.5, TextBr); ctx.DrawText(t, new Point(lx + 14, area.Top + 1)); lx += t.Width + 28;
        }
        YAxis(ctx, plot, max);
        var slot = plot.Width / cats.Count;
        var bw = Math.Min(26, slot * 0.8 / Series.Count);
        for (int c = 0; c < cats.Count; c++)
        {
            var x0 = plot.Left + slot * c + (slot - bw * Series.Count) / 2;
            for (int s = 0; s < Series.Count; s++)
                if (c < Series[s].values.Length && Series[s].values[c] is { } v)
                {
                    var h = plot.Height * v / max;
                    ctx.FillRectangle(Br(Palette[s % Palette.Length]), new Rect(x0 + s * bw, plot.Bottom - h, bw - 1, h), 2);
                }
            var lt = Ft(ClipText(cats[c], 10, slot - 2), 10, MutedBr); ctx.DrawText(lt, new Point(plot.Left + slot * c + slot / 2 - lt.Width / 2, plot.Bottom + 4));
        }
    }

    void DrawBars(DrawingContext ctx, Rect area)
    {
        var d = Data();
        var max = Nice(d.Max(x => x.value) * 1.1);
        var labelW = Math.Min(190, area.Width * 0.38);
        var plot = new Rect(area.Left + labelW, area.Top + 2, area.Width - labelW - 8, area.Height - 4);
        var rowH = Math.Min(26, plot.Height / d.Count);
        for (int i = 0; i < d.Count; i++)
        {
            var y = plot.Top + rowH * i;
            var w = plot.Width * 0.85 * d[i].value / max;
            ctx.FillRectangle(Br(Palette[i % Palette.Length]), new Rect(plot.Left, y + rowH * 0.18, w, rowH * 0.64), 3);
            var lt = Ft(ClipText(d[i].label, 11, labelW - 8), 11, TextBr); ctx.DrawText(lt, new Point(plot.Left - lt.Width - 6, y + (rowH - lt.Height) / 2));
            var vt = Ft(F(d[i].value), 10.5, TextBr); ctx.DrawText(vt, new Point(plot.Left + w + 4, y + (rowH - vt.Height) / 2));
        }
        ctx.DrawLine(AxisPen, new Point(plot.Left, plot.Top), new Point(plot.Left, plot.Top + rowH * d.Count));
    }

    void DrawPie(DrawingContext ctx, Rect area, bool donut)
    {
        var d = Data().Where(x => x.value > 0).ToList();
        var total = d.Sum(x => x.value);
        var r = Math.Min(area.Height / 2 - 4, area.Width * 0.22);
        var c = new Point(area.Left + r + 8, area.Center.Y);
        double a0 = -Math.PI / 2;
        for (int i = 0; i < d.Count; i++)
        {
            var sweep = 2 * Math.PI * d[i].value / total;
            var g = new StreamGeometry();
            using (var gc = g.Open())
            {
                if (d.Count == 1) { gc.BeginFigure(new Point(c.X, c.Y - r), true); gc.ArcTo(new Point(c.X, c.Y + r), new Size(r, r), 0, false, SweepDirection.Clockwise); gc.ArcTo(new Point(c.X, c.Y - r), new Size(r, r), 0, false, SweepDirection.Clockwise); }
                else
                {
                    gc.BeginFigure(c, true);
                    gc.LineTo(new Point(c.X + r * Math.Cos(a0), c.Y + r * Math.Sin(a0)));
                    gc.ArcTo(new Point(c.X + r * Math.Cos(a0 + sweep), c.Y + r * Math.Sin(a0 + sweep)), new Size(r, r), 0, sweep > Math.PI, SweepDirection.Clockwise);
                }
                gc.EndFigure(true);
            }
            ctx.DrawGeometry(Br(Palette[i % Palette.Length]), new Pen(Brushes.White, 1.5), g);
            a0 += sweep;
        }
        if (donut)
        {
            ctx.DrawEllipse(Brushes.White, null, c, r * 0.58, r * 0.58);
            var t = Ft(F(total), 17, TextBr, true); ctx.DrawText(t, new Point(c.X - t.Width / 2, c.Y - t.Height / 2 - 6));
            var s = Ft("gesamt", 10.5, MutedBr); ctx.DrawText(s, new Point(c.X - s.Width / 2, c.Y + 7));
        }
        // Legende kompakt neben dem Diagramm (max. 340 px breit): Bezeichnung, Anzahl und Anteil bleiben optisch zusammen
        var lx = c.X + r + 22; var lw = Math.Min(area.Right - lx, 340); var lr = lx + lw;
        var rowH = Math.Min(22, area.Height / Math.Max(1, d.Count));
        var y0 = area.Center.Y - rowH * d.Count / 2;
        for (int i = 0; i < d.Count; i++)
        {
            var y = y0 + rowH * i;
            ctx.FillRectangle(Br(Palette[i % Palette.Length]), new Rect(lx, y + rowH / 2 - 5, 10, 10), 2);
            var pct = F(d[i].value) + " · " + (100 * d[i].value / total).ToString("0", CultureInfo.InvariantCulture) + " %";
            var pt = Ft(pct, 11.5, TextBr, true); ctx.DrawText(pt, new Point(lr - pt.Width, y + (rowH - pt.Height) / 2));
            var lt = Ft(ClipText(d[i].label, 11.5, lw - pt.Width - 24), 11.5, TextBr); ctx.DrawText(lt, new Point(lx + 15, y + (rowH - lt.Height) / 2));
        }
    }

    void DrawBoxes(DrawingContext ctx, Rect area)
    {
        var bx = Boxes.Where(x => x.d.N > 0).ToList();
        var lo = bx.Min(x => x.d.Min!.Value); var hi = bx.Max(x => x.d.Max!.Value);
        if (hi - lo < 1e-9) { hi += 1; lo -= 1; }
        var span = hi - lo; lo -= span * 0.05; hi += span * 0.05;
        var plot = new Rect(area.Left + 38, area.Top + 6, area.Width - 44, area.Height - 30);
        for (int i = 0; i <= 4; i++)
        {
            var y = plot.Bottom - plot.Height * i / 4;
            ctx.DrawLine(i == 0 ? AxisPen : GridPen, new Point(plot.Left, y), new Point(plot.Right, y));
            var t = Ft((lo + (hi - lo) * i / 4).ToString("0.#", CultureInfo.GetCultureInfo("de-DE")), 10, MutedBr);
            ctx.DrawText(t, new Point(plot.Left - t.Width - 5, y - t.Height / 2));
        }
        double Y(double v) => plot.Bottom - plot.Height * (v - lo) / (hi - lo);
        var slot = plot.Width / bx.Count; var w = Math.Min(44, slot * 0.5);
        for (int i = 0; i < bx.Count; i++)
        {
            var (label, d) = bx[i];
            var cx = plot.Left + slot * i + slot / 2;
            var col = Br(Palette[i % Palette.Length]); var pen = new Pen(new SolidColorBrush(Look.Text), 1.2);
            ctx.DrawLine(pen, new Point(cx, Y(d.Min!.Value)), new Point(cx, Y(d.Q1!.Value)));
            ctx.DrawLine(pen, new Point(cx, Y(d.Q3!.Value)), new Point(cx, Y(d.Max!.Value)));
            ctx.DrawLine(pen, new Point(cx - w / 4, Y(d.Min.Value)), new Point(cx + w / 4, Y(d.Min.Value)));
            ctx.DrawLine(pen, new Point(cx - w / 4, Y(d.Max.Value)), new Point(cx + w / 4, Y(d.Max.Value)));
            var box = new Rect(cx - w / 2, Y(d.Q3.Value), w, Math.Max(1, Y(d.Q1.Value) - Y(d.Q3.Value)));
            ctx.DrawRectangle(new SolidColorBrush(((ISolidColorBrush)col).Color, 0.35), pen, box);
            ctx.DrawLine(new Pen(new SolidColorBrush(Look.Text), 2.2), new Point(box.Left, Y(d.Median!.Value)), new Point(box.Right, Y(d.Median.Value)));
            if (d.Mean is { } m) ctx.DrawEllipse(Brushes.White, pen, new Point(cx, Y(m)), 3, 3);
            var lt = Ft(ClipText($"{label} (n={d.N})", 10, slot - 2), 10, MutedBr); ctx.DrawText(lt, new Point(cx - lt.Width / 2, plot.Bottom + 4));
        }
    }

    /// <summary>Speichert das Diagramm als PNG (für Export/Berichte).</summary>
    public byte[] ToPng(int width = 0, int height = 0)
    {
        var w = width > 0 ? width : Math.Max(400, (int)Bounds.Width);
        var h = height > 0 ? height : Math.Max(260, (int)Bounds.Height);
        var clone = new ChartView { Kind = Kind, Title = Title, Footer = Footer, ValueFormat = ValueFormat, Unit = Unit, Items = Items, Series = Series, Boxes = Boxes, TopN = TopN, Width = w, Height = h };
        clone.Measure(new Size(w, h)); clone.Arrange(new Rect(0, 0, w, h));
        using var bmp = new RenderTargetBitmap(new PixelSize(w * 2, h * 2), new Vector(192, 192));
        bmp.Render(clone);
        using var ms = new MemoryStream();
        bmp.Save(ms);
        return ms.ToArray();
    }
}
