using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using NEOS.App.Shell;
using NEOS.App.UI;
using NEOS.Core.Models;
using NEOS.Core.Util;

namespace NEOS.App.Modules;

/// <summary>Tagesplanung: detaillierte Tabelle aller Termine, Arbeitsbereiche getrennt oder kombiniert, Tages- oder Wochenliste, Überschneidungen.</summary>
public sealed class DayModule : ModuleView, IDateNavigable
{
    public override string Key => "day";
    public override string Title => "Tagesplanung";
    readonly PlanFilter _f = new() { Mode = "day" };
    PlanBar _bar = null!;
    string _layout = "separate";
    StackPanel _stack = null!;
    ScrollViewer _scroll = null!;
    Action<IReadOnlyList<Conflict>> _setConflicts = null!;
    readonly List<(long? waId, SheetGrid grid, Border card, TextBlock count)> _sections = new();
    string _sig = "";
    HashSet<long> _conflictIds = new();
    Dictionary<long, string> _conflictText = new();

    protected override void Build()
    {
        _layout = Prefs.Get("day.layout") ?? "separate";
        var layoutSeg = Look.Segmented(new[] { ("separate", "Bereiche getrennt"), ("combined", "Kombiniert") }, _layout, k =>
        {
            _layout = k; Prefs.Set("day.layout", k); _sig = ""; _ = Reload();
        }, out _);
        ToolTip.SetTip(layoutSeg, "Arbeitsbereiche in getrennten Tabellen oder in einer gemeinsamen, nach Uhrzeit sortierten Tabelle anzeigen");
        var right = Look.H(8, layoutSeg,
            Look.IconBtn(Icons.Printer, "Drucken (Strg+P)", OnPrint),
            Look.IconBtn(Icons.FileExcel, "Exportieren (Excel/CSV/PDF)", () => _ = Export()));
        _bar = new PlanBar(_f, new[] { "day", "week", "month" }, new[] { "workarea", "station", "status", "type", "staff" }, true, right);
        _bar.ModeRequested = m =>
        {
            if (m != "month") return false;
            _ = OpenMonth();
            return true;
        };
        _bar.Changed += () => _ = Reload();
        var conflictBar = PlanUi.ConflictBar(out _setConflicts);
        _stack = new StackPanel { Spacing = 14, Margin = new Thickness(0, 0, 4, 8) };
        _scroll = new ScrollViewer { Content = _stack, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        var root = new DockPanel { Margin = new Thickness(18, 14, 14, 6) };
        DockPanel.SetDock(_bar, Dock.Top); root.Children.Add(_bar);
        DockPanel.SetDock(conflictBar, Dock.Top); root.Children.Add(conflictBar);
        root.Children.Add(_scroll);
        Content = root;
    }

    async Task OpenMonth()
    {
        await MainWindow.Instance!.Navigate("month", _f.Date);
        MainWindow.Instance.GetModule<MonthModule>()?.SetMode("month");
    }

    string NewDate() => DateUtil.Iso(_f.Mode == "day" ? _f.Date : (_f.Range.from <= DateUtil.Today && DateUtil.Today <= _f.Range.to ? DateUtil.Today : _f.Range.from));

    void EnsureSections()
    {
        var areas = AppState.Md.Of(Cat.Workarea).ToList();
        var sig = $"{_layout}|{_f.Mode}|" + string.Join(",", areas.Select(a => $"{a.Id}:{a.Name}"));
        if (sig == _sig) return;
        _sig = sig;
        _sections.Clear();
        _stack.Children.Clear();
        bool week = _f.Mode != "day";
        if (_layout == "combined")
            AddSection(null, "Alle Arbeitsbereiche", Icons.CalendarToday, Planning.Columns(withDate: week, withWorkarea: true), false);
        else
        {
            foreach (var wa in areas)
            {
                var cols = Planning.Columns(withDate: week, withWorkarea: false);
                cols.First(c => c.Key == "label").Header = PlanUi.IsInterventional(wa) ? "Intervention" : "Untersuchung";
                AddSection(wa.Id, wa.Name, PlanUi.WorkareaIcon(wa), cols, false);
            }
            AddSection(-1, "Ohne Arbeitsbereich", Icons.HelpCircleOutline, Planning.Columns(withDate: week, withWorkarea: true), true);
        }
    }

    void AddSection(long? waId, string title, string icon, List<SheetColumn> cols, bool hideWhenEmpty)
    {
        long? target = waId is > 0 ? waId : null;
        var id = "day." + (_layout == "combined" ? "all" : waId is > 0 ? "wa" : "none") + (_f.Mode != "day" ? ".w" : "");
        var grid = Planning.CreateGrid(id, cols, NewDate, () => target ?? _f.WorkareaId, Reload, true);
        // Geringe Überbreite (z. B. 1–3 % bei 1600 px) über die Bemerkungsspalte ausgleichen statt eine Bildlaufleiste je Bereich zu zeigen
        grid.ShrinkToFit = true; grid.ShrinkLimit = 0.88;
        grid.EmptyText = _f.Mode == "day" ? "Keine Termine an diesem Tag" : "Keine Termine in dieser Woche";
        grid.RowAccent = r => Planning.StationAccent((Appointment)r);
        grid.RowBackground = r => _conflictIds.Contains(((Appointment)r).Id) ? Color.Parse("#FFF1DA") : null;
        var timeCol = cols.First(c => c.Key == "time");
        var baseTip = timeCol.Tooltip;
        timeCol.Tooltip = r => _conflictText.TryGetValue(((Appointment)r).Id, out var t) ? "⚠ " + t : baseTip?.Invoke(r);
        timeCol.Icon = r => _conflictIds.Contains(((Appointment)r).Id) ? Icons.Alert : null;
        timeCol.IconColor = _ => Color.Parse("#E08A00");
        timeCol.Width = Math.Max(timeCol.Width, 80);
        var count = new TextBlock { Foreground = Brushes.White, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.92 };
        var newBtn = Look.Btn("Neuer Termin", Icons.Plus, "header", () => grid.FocusNewRow("time"));
        newBtn.IsVisible = Planning.CanPlan;
        var card = Look.Card(grid, title, icon, newBtn, true, count);
        card.IsVisible = !hideWhenEmpty;
        _sections.Add((waId, grid, card, count));
        _stack.Children.Add(card);
    }

    public override async Task Reload()
    {
        EnsureSections();
        var (from, to) = _f.Range;
        var f = DateUtil.Iso(from); var t = DateUtil.Iso(to);
        var appsT = Ui.Load(() => AppState.Svc.GetAppointments(f, t));
        var confT = Ui.Load(() => AppState.Svc.GetConflicts(f, t), true);
        var apps = await appsT;
        if (apps == null) return;
        var conflicts = await confT ?? new();
        _conflictIds = conflicts.Where(c => c.AppointmentId != null && c.Severity == "warn").Select(c => c.AppointmentId!.Value).ToHashSet();
        _conflictText = conflicts.Where(c => c.AppointmentId != null).GroupBy(c => c.AppointmentId!.Value).ToDictionary(g => g.Key, g => string.Join("\n⚠ ", g.Select(c => c.Message)));
        _setConflicts(conflicts);
        var rows = apps.Where(a => _f.Matches(a)).OrderBy(a => a.Date).ThenBy(a => a.Time ?? "99").ToList();
        var areaIds = AppState.Md.Of(Cat.Workarea).Select(w => w.Id).ToHashSet();
        foreach (var (waId, grid, card, count) in _sections)
        {
            var list = waId switch
            {
                null => rows,
                -1 => rows.Where(a => a.WorkareaId is null || !areaIds.Contains(a.WorkareaId.Value)).ToList(),
                _ => rows.Where(a => a.WorkareaId == waId).ToList(),
            };
            grid.SetRows(list);
            if (waId == -1) card.IsVisible = list.Count > 0;
            else if (waId is > 0 && _f.WorkareaId is { } fw) card.IsVisible = fw == waId;
            var active = list.Where(a => !Planning.IsCancelled(a)).ToList();
            var ints = active.Count(a => a.IsIntervention);
            var itn = active.Count(a => a.Itn == 1);
            count.Text = $"{active.Count} Termin{(active.Count == 1 ? "" : "e")}" + (ints > 0 ? $" · {ints} Intervention{(ints == 1 ? "" : "en")}" : "") + (itn > 0 ? $" · {itn} ITN" : "") +
                         (active.Sum(a => a.DurationPlanned ?? 0) is > 0 and var min ? $" · {min / 60} h {min % 60:00} min geplant" : "");
        }
    }

    public void FocusWorkarea(long waId)
    {
        var s = _sections.FirstOrDefault(x => x.waId == waId);
        if (s.card == null) return;
        Ui.Post(() => { s.card.BringIntoView(); s.grid.Focus(); });
    }

    async Task Export()
    {
        var visible = _sections.Where(s => s.card.IsVisible).ToList();
        if (visible.Count == 1) { await Exporter.ExportGrid(visible[0].grid, "Tagesplanung", $"Tagesplanung {_f.RangeText}", true); return; }
        // Mehrere Bereiche: kombinierte Tabelle exportieren
        var tmp = Planning.CreateGrid("day.all" + (_f.Mode != "day" ? ".w" : ""), Planning.Columns(withDate: _f.Mode != "day", withWorkarea: true), NewDate, () => null, Reload, true);
        tmp.SetRows(visible.SelectMany(s => s.grid.Rows).OfType<Appointment>().OrderBy(a => a.Date).ThenBy(a => a.Time ?? "99"));
        await Exporter.ExportGrid(tmp, "Tagesplanung", $"Tagesplanung {_f.RangeText}", true);
    }

    public override void OnPrint()
    {
        var title = $"Tagesplanung {_f.RangeText}";
        var secs = _sections.Where(s => s.card.IsVisible && s.grid.Rows.Count > 0)
            .Select(s => ((string?)(s.waId == null ? null : AppState.Md.L(s.waId)?.Name ?? "Ohne Arbeitsbereich"), Exporter.SheetOf(s.grid, "Tagesplanung", null, false))).ToList();
        _ = Exporter.PrintWith(title, path => NEOS.Core.Export.PdfSections.Write(path, secs, Exporter.Meta(title)));
    }

    public void Step(int dir) => _bar.Step(dir);
    public override void OnNavigateDate(DateOnly date) { _f.Date = date; if (IsBuilt) _bar.SetDate(date); }
    public override void OnNew() => (_sections.FirstOrDefault(s => s.card.IsVisible).grid)?.FocusNewRow("time");
    public override void FocusSearch() => _bar.FocusSearch();
    public override void OnMasterDataChanged() { _sig = ""; base.OnMasterDataChanged(); }
}
