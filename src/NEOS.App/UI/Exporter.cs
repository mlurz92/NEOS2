using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using NEOS.App.Shell;
using NEOS.Core.Export;
using NEOS.Core.Models;
using NEOS.Core.Util;

namespace NEOS.App.UI;

/// <summary>Druck (PDF-Vorschau im Standardbetrachter) und Export (XLSX/CSV/PDF) von Tabellen inkl. Datenschutzregeln.</summary>
public static class Exporter
{
    /// <summary>Spalten, die Patienten identifizieren und bei fehlender Berechtigung pseudonymisiert bzw. entfernt werden.</summary>
    static readonly HashSet<string> NameCols = new() { "patient", "name" };
    static readonly HashSet<string> IdentCols = new() { "birth", "caseno", "pid", "patientno", "birthdate", "firstname", "lastname" };

    static byte[]? _logo;
    public static byte[]? Logo
    {
        get
        {
            if (_logo != null) return _logo;
            try
            {
                using var s = AssetLoader.Open(new Uri("avares://NEOS/Assets/neos_logo_full.png"));
                using var ms = new MemoryStream(); s.CopyTo(ms); _logo = ms.ToArray();
            }
            catch { _logo = null; }
            return _logo;
        }
    }

    public static PdfMeta Meta(string title, string? subtitle = null, bool landscape = true, string? notice = null)
    {
        var md = AppState.Md;
        var clinic = string.Join("\n", new[] { md.Setting("clinic_name", "Klinik für Neuroradiologie"), md.Setting("hospital", "Klinikum St. Georg Leipzig") }.Where(s => s.Length > 0));
        var test = md.Setting("data_mode", "test") == "test" ? "TESTBETRIEB – nur fiktive Patientendaten" : null;
        return new PdfMeta
        {
            Title = title, Subtitle = subtitle, Clinic = clinic, CreatedBy = AppState.Session?.DisplayName, Landscape = landscape,
            LogoPng = md.Setting("print_logo", "1") == "0" ? null : Logo,
            Notice = string.Join(" · ", new[] { notice, test }.Where(s => s != null)),
        };
    }

    /// <summary>Erzeugt aus der sichtbaren Tabelle (sichtbare Spalten, aktuelle Sortierung/Filter) ein Tabellenblatt.</summary>
    public static Sheet SheetOf(SheetGrid grid, string name, string? title, bool pseudonymize)
    {
        var cols = grid.Columns.Where(c => c.Visible && c.Kind != CellKind.Action && c.Header.Length > 0).ToList();
        if (pseudonymize) cols = cols.Where(c => !IdentCols.Contains(c.Key)).ToList();
        var rows = grid.Rows.ToList();
        var s = new Sheet
        {
            Name = name, Title = title, Landscape = true, WrapText = cols.Any(c => c.Wrap),
            Headers = cols.Select(c => c.Header).ToList(),
            Types = cols.Select(c => c.Kind == CellKind.Number ? "text" : "text").ToList(),
            ColumnWidths = cols.Select(c => Math.Clamp(c.Width / 6.5, 6, 60)).ToList(),
        };
        var pseudo = new Dictionary<string, string>();
        foreach (var r in rows)
            s.Rows.Add(cols.Select(c =>
            {
                var v = c.Display?.Invoke(r) ?? c.Get(r);
                if (pseudonymize && NameCols.Contains(c.Key) && !string.IsNullOrWhiteSpace(v))
                {
                    if (!pseudo.TryGetValue(v, out var p)) pseudo[v] = p = "P-" + (pseudo.Count + 1).ToString("0000");
                    v = p;
                }
                return v;
            }).ToList());
        s.CellColor = (ri, ci) => ri < rows.Count && cols[ci].Pill?.Invoke(rows[ri]) is { } pill ? pill.bg : null;
        s.CellTextColor = (ri, ci) => ri < rows.Count && cols[ci].Pill?.Invoke(rows[ri]) is { } pill ? pill.fg : null;
        return s;
    }

    static bool HasPersonal(SheetGrid g) => g.Columns.Any(c => c.Visible && (NameCols.Contains(c.Key) || IdentCols.Contains(c.Key)));

    /// <summary>Export-Dialog: Format wählen, Datei speichern. personal = Tabelle enthält Patientendaten.</summary>
    public static async Task ExportGrid(SheetGrid grid, string name, string title, bool personal)
    {
        personal = personal && HasPersonal(grid);
        bool canIdent = AppState.Can(Perm.ExportIdentifying);
        bool canPseudo = AppState.Can(Perm.ExportPseudonymized) || canIdent;
        if (personal && !canPseudo && !AppState.Can(Perm.ExportAggregated))
        {
            await Dialogs.Message("Export nicht erlaubt", "Für den Export patientenbezogener Tabellen fehlt die Berechtigung. Drucken ist weiterhin möglich.", Icons.Lock);
            return;
        }
        var fmt = new ComboBox { ItemsSource = new[] { "Excel-Arbeitsmappe (.xlsx)", "CSV – Semikolon-getrennt (.csv)", "PDF-Dokument (.pdf)" }, SelectedIndex = 0, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch };
        var pseudoBox = new CheckBox { Content = "Pseudonymisieren (Namen → Pseudonym, Geburtsdatum/Fallnummer entfernt)", IsChecked = personal && !canIdent, IsEnabled = personal && canIdent, IsVisible = personal };
        var info = new TextBlock
        {
            Text = personal
                ? (canIdent ? "Die Tabelle enthält personenbezogene Patientendaten. Exportierte Dateien unterliegen dem Datenschutz und dürfen nur auf freigegebenen Klinik-Laufwerken gespeichert werden. Der Export wird protokolliert."
                            : "Ohne Berechtigung für personenbezogene Exporte werden Patientendaten pseudonymisiert. Der Export wird protokolliert.")
                : "Es werden die sichtbaren Spalten in der aktuellen Sortierung exportiert.",
            TextWrapping = Avalonia.Media.TextWrapping.Wrap, Foreground = Look.MutedBrush, FontSize = 12,
        };
        var r = await Dialogs.Show("Exportieren – " + title, Look.V(12, Look.Labeled("Format", fmt), pseudoBox, info),
            new[] { ("cancel", "Abbrechen", "secondary"), ("ok", "Speichern unter …", "primary") }, 560, Icons.Export);
        if (r != "ok") return;
        var ext = fmt.SelectedIndex switch { 1 => "csv", 2 => "pdf", _ => "xlsx" };
        bool pseudo = personal && pseudoBox.IsChecked == true;
        var path = await SaveFile(name, ext);
        if (path == null) return;
        var sheet = SheetOf(grid, name, title, pseudo);
        var ok = await Task.Run(() =>
        {
            try
            {
                switch (ext)
                {
                    case "csv": Tabular.WriteCsv(path, sheet, AppState.Md.Setting("csv_separator", ";")); break;
                    case "pdf": PdfTable.Write(path, sheet, Meta(title, null, true, pseudo ? "pseudonymisiert" : null)); break;
                    default: Tabular.WriteXlsx(path, new[] { sheet }); break;
                }
                return (string?)null;
            }
            catch (Exception ex) { ErrorLog.Write("Export", ex); return ex.Message; }
        });
        if (ok != null) { Toasts.Show("Export fehlgeschlagen: " + ok, "error"); return; }
        _ = Ui.Save(() => AppState.Svc.LogExport(name, $"{sheet.Rows.Count} Zeilen, {ext}, {(pseudo ? "pseudonymisiert" : personal ? "personenbezogen" : "ohne Patientendaten")}", personal && !pseudo));
        Toasts.Show($"Export gespeichert: {Path.GetFileName(path)}", "ok");
    }

    /// <summary>Druck: erzeugt eine PDF-Vorschau und öffnet sie im Standard-PDF-Betrachter (dort Drucken, Drucker- und Seitenwahl).</summary>
    public static async Task PrintGrid(SheetGrid grid, string title, string? subtitle = null)
    {
        var sheet = SheetOf(grid, title, title, false);
        await PrintWith(title, path => PdfTable.Write(path, sheet, Meta(title, subtitle)));
    }

    public static async Task PrintWith(string title, Action<string> write)
    {
        var dir = Path.Combine(AppConfig.DataDirectory, "Temp");
        var safe = new string(title.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) || ch == ' ' ? '_' : ch).ToArray());
        var path = Path.Combine(dir, $"NEOS_{safe}_{DateTime.Now:yyyyMMdd_HHmmss}.pdf");
        var err = await Task.Run(() =>
        {
            try { Directory.CreateDirectory(dir); write(path); return (string?)null; }
            catch (Exception ex) { ErrorLog.Write("Druck", ex); return ex.Message; }
        });
        if (err != null) { Toasts.Show("Druckvorschau konnte nicht erstellt werden: " + err, "error"); return; }
        Open(path, "Druckvorschau geöffnet – im PDF-Betrachter mit Strg+P drucken.");
    }

    public static void Open(string path, string? toast = null)
    {
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            if (toast != null) Toasts.Show(toast, "info");
        }
        catch (Exception ex)
        {
            ErrorLog.Write("Datei öffnen", ex);
            Toasts.Show($"Kein Programm zum Öffnen gefunden. Datei liegt unter: {path}", "warn", 9000);
        }
    }

    /// <summary>Temporäre Druckdateien (älter als 2 Tage) entfernen – Datenschutz.</summary>
    public static void CleanupTemp()
    {
        try
        {
            var dir = Path.Combine(AppConfig.DataDirectory, "Temp");
            if (!Directory.Exists(dir)) return;
            foreach (var f in Directory.GetFiles(dir))
                if (File.GetLastWriteTime(f) < DateTime.Now.AddDays(-2)) try { File.Delete(f); } catch { }
        }
        catch { }
    }

    public static async Task<string?> SaveFile(string name, string ext)
    {
        var top = MainWindow.Instance;
        if (top == null) return null;
        var safe = new string(name.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch).ToArray());
        var type = ext switch
        {
            "csv" => new FilePickerFileType("CSV-Datei") { Patterns = new[] { "*.csv" } },
            "pdf" => new FilePickerFileType("PDF-Dokument") { Patterns = new[] { "*.pdf" } },
            "neosbak" => new FilePickerFileType("NEOS-Sicherung") { Patterns = new[] { "*.neosbak", "*.db" } },
            _ => new FilePickerFileType("Excel-Arbeitsmappe") { Patterns = new[] { "*.xlsx" } },
        };
        var f = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Speichern unter", SuggestedFileName = $"{safe}_{DateTime.Now:yyyy-MM-dd}.{ext}", DefaultExtension = ext,
            FileTypeChoices = new[] { type }, ShowOverwritePrompt = true,
        });
        return f?.TryGetLocalPath();
    }

    public static async Task<string?> OpenFile(string title, params string[] patterns)
    {
        var top = MainWindow.Instance;
        if (top == null) return null;
        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title, AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType("Dateien") { Patterns = patterns } },
        });
        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }
}
