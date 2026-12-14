using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using NEOS.App.Shell;
using NEOS.App.UI;
using NEOS.Core.Models;
using NEOS.Core.Util;

namespace NEOS.App.Modules;

/// <summary>Gemeinsame Bausteine der Planungsansichten (Konfliktleiste, Arbeitsbereichs-Symbole).</summary>
public static class PlanUi
{
    public static string WorkareaIcon(Lookup wa) => (wa.Icon ?? "") switch
    {
        "angio" => Icons.Needle,
        "ct" => Icons.ChartDonut,
        "mrt" => Icons.Brain,
        _ => Icons.HospitalBuilding,
    };

    public static bool IsInterventional(Lookup wa) => (wa.Extra ?? "").Contains("kind=dsa", StringComparison.OrdinalIgnoreCase) || wa.Icon == "angio";

    /// <summary>Hinweisleiste mit Konflikten (Doppelbelegung, Überschneidung, fehlende Aufklärung …).</summary>
    public static Border ConflictBar(out Action<IReadOnlyList<Conflict>> update)
    {
        var text = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12.5, Foreground = Look.B("#7A4A00"), VerticalAlignment = VerticalAlignment.Center };
        var more = Look.Btn("Alle anzeigen", null, "ghost");
        var bar = new Border
        {
            Background = Look.B("#FFF4DE"), BorderBrush = Look.B("#F2C46D"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 6), Margin = new Thickness(0, 0, 0, 10), IsVisible = false,
        };
        var dock = new DockPanel();
        var icon = Look.Icon(Icons.Alert, 18, Look.B("#E08A00"));
        icon.Margin = new Thickness(0, 0, 10, 0);
        DockPanel.SetDock(icon, Dock.Left); dock.Children.Add(icon);
        DockPanel.SetDock(more, Dock.Right); dock.Children.Add(more);
        dock.Children.Add(text);
        bar.Child = dock;
        IReadOnlyList<Conflict> current = Array.Empty<Conflict>();
        more.Click += async (_, _) =>
        {
            var list = new ListBox
            {
                ItemsSource = current.Select(c => (c.Severity == "warn" ? "⚠ " : "ℹ ") + c.Message).ToList(), MaxHeight = 420,
            };
            list.DoubleTapped += (_, _) => { if (list.SelectedIndex >= 0 && current[list.SelectedIndex].AppointmentId is { } id) _ = AppointmentDetail.Open(id); };
            await Dialogs.Show("Hinweise und Konflikte", Look.V(8, Look.T("Doppelklick öffnet den betroffenen Termin.", 12, FontWeight.Normal, Look.MutedBrush), list),
                new[] { ("ok", "Schließen", "primary") }, 720, Icons.Alert);
        };
        update = list =>
        {
            current = list;
            bar.IsVisible = list.Count > 0;
            if (list.Count == 0) return;
            var warn = list.Count(c => c.Severity == "warn");
            text.Text = (warn > 0 ? $"{warn} Konflikt(e): " : "Hinweise: ") + string.Join("  ·  ", list.Take(2).Select(c => c.Message)) + (list.Count > 2 ? $"  ·  … und {list.Count - 2} weitere" : "");
            more.IsVisible = list.Count > 2;
        };
        return bar;
    }
}

/// <summary>Übersicht: Arbeitsbereichskarten (konfigurierbar, initial DSA/CT/MRT) und Aufklärungen des Tages.</summary>
public sealed class OverviewModule : ModuleView, IDateNavigable
{
    public override string Key => "overview";
    public override string Title => "Übersicht";
    readonly PlanFilter _f = new() { Mode = "day" };
    PlanBar _bar = null!;
    Grid _cards = null!;
    Action<IReadOnlyList<Conflict>> _setConflicts = null!;
    readonly Dictionary<long, (SheetGrid grid, Border card)> _areaGrids = new();
    SheetGrid? _unassigned;
    Border? _unassignedCard;
    SheetGrid _consents = null!;
    Border _consentCard = null!;
    string _layoutSig = "";
    int _columns = 2;
    bool _followToday = true;
    DispatcherTimer? _dayTimer;

    protected override void Build()
    {
        _bar = new PlanBar(_f, new[] { "day", "week", "month" }, new[] { "station", "status", "type" });
        _bar.ModeRequested = m =>
        {
            if (m == "day") return false;
            _ = OpenMonth(m);
            return true;
        };
        _bar.Changed += () => { _followToday = _f.Date == DateUtil.Today; _ = Reload(); };
        var conflictBar = PlanUi.ConflictBar(out _setConflicts);
        _cards = new Grid { ColumnSpacing = 14, RowSpacing = 14 };
        _consents = ConsentGrid.Create("ov.consents", false, true, () => DateUtil.Iso(_f.Date), Reload);
        var newConsent = Look.Btn("Neue Aufklärung", Icons.Plus, "header", () => _consents.FocusNewRow("patient"));
        newConsent.IsVisible = ConsentGrid.CanEdit;
        _consentCard = Look.Card(_consents, "Aufklärungen", Icons.ChatOutline,
            Look.H(8, newConsent, Look.IconBtn(Icons.CalendarMonth, "Im Modul Aufklärungen öffnen", async () => await MainWindow.Instance!.Navigate("consents", _f.Date), "onblue")));

        var stack = new StackPanel { Spacing = 14, Margin = new Thickness(0, 0, 4, 8) };
        stack.Children.Add(_cards);
        stack.Children.Add(_consentCard);
        var scroll = new ScrollViewer { Content = stack, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        var root = new DockPanel { Margin = new Thickness(18, 14, 14, 6) };
        DockPanel.SetDock(_bar, Dock.Top); root.Children.Add(_bar);
        DockPanel.SetDock(conflictBar, Dock.Top); root.Children.Add(conflictBar);
        root.Children.Add(scroll);
        Content = root;
        SizeChanged += (_, e) =>
        {
            var cols = e.NewSize.Width >= 1180 ? 2 : 1;
            if (cols != _columns) { _columns = cols; Layout(); }
        };
        // Automatischer Tageswechsel um Mitternacht, solange „heute“ angezeigt wird
        _dayTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        _dayTimer.Tick += (_, _) => { if (_followToday && _f.Date != DateUtil.Today) _bar.SetDate(DateUtil.Today); };
        _dayTimer.Start();
    }

    async Task OpenMonth(string mode)
    {
        await MainWindow.Instance!.Navigate("month", _f.Date);
        MainWindow.Instance.GetModule<MonthModule>()?.SetMode(mode);
    }

    List<Lookup> Areas() => AppState.Md.Of(Cat.Workarea).Where(w => w.Has(LookupFlags.ShowInOverview)).ToList();

    void EnsureCards()
    {
        var areas = Areas();
        var sig = string.Join(",", areas.Select(a => $"{a.Id}:{a.Name}:{a.Icon}:{a.Extra}"));
        if (sig == _layoutSig) return;
        _layoutSig = sig;
        _areaGrids.Clear();
        foreach (var wa in areas)
        {
            var waId = wa.Id;
            var cols = Planning.Columns(withWorkarea: false, overview: true);
            var label = cols.First(c => c.Key == "label");
            label.Header = PlanUi.IsInterventional(wa) ? "Intervention" : "Untersuchung";
            var grid = Planning.CreateGrid($"ov.wa.{wa.Id}", cols, () => DateUtil.Iso(_f.Date), () => waId, Reload, true);
            grid.ShrinkToFit = true;
            grid.EmptyText = "Keine Termine";
            grid.RowAccent = null;
            var newBtn = Look.Btn("Neuer Eintrag", Icons.Plus, "header", () => grid.FocusNewRow("time"));
            newBtn.IsVisible = Planning.CanPlan;
            var cal = Look.IconBtn(Icons.CalendarToday, $"{wa.Name} in der Tagesplanung öffnen", async () =>
            {
                await MainWindow.Instance!.Navigate("day", _f.Date);
                MainWindow.Instance.GetModule<DayModule>()?.FocusWorkarea(waId);
            }, "onblue");
            var card = Look.Card(grid, wa.Name, PlanUi.WorkareaIcon(wa), Look.H(8, newBtn, cal));
            _areaGrids[wa.Id] = (grid, card);
        }
        _unassigned = Planning.CreateGrid("ov.wa.none", Planning.Columns(withWorkarea: true, overview: true), () => DateUtil.Iso(_f.Date), () => null, Reload, true);
        _unassignedCard = Look.Card(_unassigned, "Ohne Arbeitsbereich", Icons.HelpCircleOutline);
        Layout();
    }

    void Layout()
    {
        if (_cards == null) return;
        _cards.Children.Clear();
        _cards.RowDefinitions.Clear();
        _cards.ColumnDefinitions = new ColumnDefinitions(_columns == 2 ? "*,*" : "*");
        var cards = _areaGrids.Values.Select(v => v.card).ToList();
        if (_unassignedCard != null && _unassigned!.Rows.Count > 0) cards.Add(_unassignedCard);
        for (int i = 0; i < cards.Count; i++)
        {
            int r = i / _columns, c = i % _columns;
            if (c == 0) _cards.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var card = cards[i];
            (card.Parent as Panel)?.Children.Remove(card);
            Grid.SetRow(card, r); Grid.SetColumn(card, c);
            // Einzelne letzte Karte bei zwei Spalten über volle Breite
            Grid.SetColumnSpan(card, _columns == 2 && i == cards.Count - 1 && c == 0 ? 2 : 1);
            card.VerticalAlignment = VerticalAlignment.Stretch;
            _cards.Children.Add(card);
            // Halbbreite Karten wie in der Vorlage ohne Bemerkungsspalte
            var g = _areaGrids.Values.FirstOrDefault(v => v.card == card).grid ?? (card == _unassignedCard ? _unassigned : null);
            if (g != null)
            {
                bool narrow = _columns == 2 && Grid.GetColumnSpan(card) == 1;
                if (narrow) g.AutoHidden.Add("notes"); else g.AutoHidden.Remove("notes");
                g.Refresh();
            }
        }
    }

    public override async Task Reload()
    {
        EnsureCards();
        var day = DateUtil.Iso(_f.Date);
        var appsT = Ui.Load(() => AppState.Svc.GetAppointments(day, day));
        var consT = Ui.Load(() => AppState.Svc.GetConsents(day, day, false), true);
        var confT = Ui.Load(() => AppState.Svc.GetConflicts(day, day), true);
        var apps = await appsT;
        if (apps == null) return;
        var rows = apps.Where(a => _f.Matches(a)).OrderBy(a => a.Time ?? "99").ToList();
        foreach (var (waId, v) in _areaGrids) v.grid.SetRows(rows.Where(a => a.WorkareaId == waId));
        var shown = _areaGrids.Keys.ToHashSet();
        var other = rows.Where(a => a.WorkareaId is null || !shown.Contains(a.WorkareaId.Value)).ToList();
        bool hadUnassigned = _unassigned!.Rows.Count > 0;
        _unassigned.SetRows(other);
        if (hadUnassigned != other.Count > 0) Layout();
        if (_unassignedCard != null)
            foreach (var tb in _unassignedCard.GetSelfAndVisualDescendants().OfType<TextBlock>().Take(1))
                tb.Text = other.Any(a => a.WorkareaId != null) ? "Weitere Arbeitsbereiche" : "Ohne Arbeitsbereich";
        _consents.SetRows((await consT ?? new()).Where(_f.MatchesConsent).OrderBy(c => c.Time ?? "99"));
        _setConflicts(await confT ?? new());
    }

    public void Step(int dir) => _bar.Step(dir);
    public override void OnNavigateDate(DateOnly date) { _f.Date = date; if (IsBuilt) _bar.SetDate(date); }
    public override void OnNew() => _areaGrids.Values.FirstOrDefault().grid?.FocusNewRow("time");
    public override void FocusSearch() => _bar.FocusSearch();
    public override void OnMasterDataChanged() { _layoutSig = ""; base.OnMasterDataChanged(); }
    public override void OnPrint() => _ = Print();

    async Task Print()
    {
        var title = $"Tagesübersicht {DateUtil.WeekdayLong(_f.Date)}, {DateUtil.De2(_f.Date)}";
        var sheets = _areaGrids.Select(kv => (AppState.Md.L(kv.Key)?.Name ?? "", kv.Value.grid)).Where(x => x.grid.Rows.Count > 0).ToList();
        if (_unassigned!.Rows.Count > 0) sheets.Add(("Ohne Arbeitsbereich", _unassigned));
        if (_consents.Rows.Count > 0) sheets.Add(("Aufklärungen", _consents));
        await Exporter.PrintWith(title, path => NEOS.Core.Export.PdfSections.Write(path, sheets.Select(s => ((string?)s.Item1, Exporter.SheetOf(s.grid, s.Item1, s.Item1, false))).ToList(), Exporter.Meta(title)));
    }
}
