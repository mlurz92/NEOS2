using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using NEOS.App.Shell;
using NEOS.App.UI;
using NEOS.Core.Export;
using NEOS.Core.Models;
using NEOS.Core.Query;
using NEOS.Core.Util;

namespace NEOS.App.Modules;

/// <summary>Mehrfachauswahl (leer = alle) als kompakte Schaltfläche mit Suchliste.</summary>
public sealed class MultiPick : Button
{
    readonly Func<IEnumerable<(long id, string label)>> _items;
    readonly string _caption;
    public HashSet<long> Selected { get; } = new();
    public event Action? Changed;

    public MultiPick(string caption, Func<IEnumerable<(long id, string label)>> items, double width = 150)
    {
        _caption = caption; _items = items;
        Width = width; HorizontalContentAlignment = HorizontalAlignment.Stretch; VerticalContentAlignment = VerticalAlignment.Center; Padding = new Thickness(8, 4);
        Background = Brushes.White; BorderBrush = Look.B(Look.LineStrong); BorderThickness = new Thickness(1); CornerRadius = new CornerRadius(6); MinHeight = 32;
        Click += (_, _) => Open();
        UpdateText();
    }

    public void Set(IEnumerable<long> ids) { Selected.Clear(); foreach (var i in ids) Selected.Add(i); UpdateText(); }

    void UpdateText()
    {
        var all = _items().ToList();
        var text = Selected.Count == 0 ? "Alle" : Selected.Count == 1 ? all.FirstOrDefault(x => x.id == Selected.First()).label ?? "1 ausgewählt" : $"{Selected.Count} ausgewählt";
        Content = new DockPanel
        {
            Children =
            {
                new PathIcon { Data = Look.Geo(Icons.ChevronDown), Width = 10, Height = 10, Margin = new Thickness(6, 0, 0, 0), [DockPanel.DockProperty] = Dock.Right },
                new TextBlock { Text = text, TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = Selected.Count > 0 ? FontWeight.SemiBold : FontWeight.Normal },
            },
        };
        ToolTip.SetTip(this, Selected.Count == 0 ? $"{_caption}: alle" : $"{_caption}:\n" + string.Join("\n", all.Where(x => Selected.Contains(x.id)).Select(x => x.label)));
    }

    void Open()
    {
        var list = new StackPanel { Spacing = 2 };
        var search = new TextBox { Watermark = "Suchen …", Margin = new Thickness(0, 0, 0, 6) };
        void Fill()
        {
            list.Children.Clear();
            var f = (search.Text ?? "").Trim();
            foreach (var (id, label) in _items().Where(x => f.Length == 0 || x.label.Contains(f, StringComparison.CurrentCultureIgnoreCase)))
            {
                var cb = new CheckBox { Content = label, IsChecked = Selected.Contains(id), FontSize = 12.5 };
                cb.IsCheckedChanged += (_, _) => { if (cb.IsChecked == true) Selected.Add(id); else Selected.Remove(id); UpdateText(); Changed?.Invoke(); };
                list.Children.Add(cb);
            }
            if (list.Children.Count == 0) list.Children.Add(new TextBlock { Text = "Keine Einträge", Foreground = Look.MutedBrush });
        }
        search.TextChanged += (_, _) => Fill();
        Fill();
        var none = Look.Btn("Alle (Auswahl aufheben)", Icons.FilterRemove, "ghost", () => { Selected.Clear(); UpdateText(); Fill(); Changed?.Invoke(); });
        var fly = new Flyout
        {
            Placement = PlacementMode.BottomEdgeAlignedLeft,
            Content = new StackPanel { Width = 280, Children = { search, new ScrollViewer { Content = list, MaxHeight = 320 }, none } },
        };
        fly.ShowAt(this);
    }
}

/// <summary>
/// Modul Auswertungen (Pflichtenheft 18): Datenabfrage mit strukturierten, Device- und Stichwortfiltern, erweitertem Abfragegenerator,
/// Kennzahlen, Ergebnistabelle (frei wählbare Spalten, Ebenen), Statistik, Diagramme, gespeicherte Abfragen, Berichte,
/// wissenschaftlicher Export (identifizierend / pseudonymisiert / aggregiert, dokumentiert und protokolliert).
/// </summary>
public sealed partial class AnalysisModule : ModuleView
{
    public override string Key => "analysis";
    public override string Title => "Auswertungen";
    static MasterData Md => AppState.Md;

    QueryDefinition _q = new() { Year = null, DateFrom = $"01.01.{DateTime.Today.Year}", DateTo = DateUtil.De2(DateUtil.Today) };
    QueryResult? _res;
    string _page = "query", _tab = "results";
    readonly ContentControl _pageHost = new();
    Action<string>? _setNav;

    // Filter-Steuerelemente
    TextBox _from = null!, _to = null!, _ageMin = null!, _ageMax = null!, _durMin = null!, _durMax = null!, _diag = null!, _indic = null!, _patNo = null!, _caseNo = null!, _notes = null!, _keyword = null!, _exam = null!;
    ComboBox _level = null!, _performed = null!, _itn = null!, _emerg = null!, _year = null!, _month = null!, _resp = null!;
    MultiPick _types = null!, _status = null!, _sex = null!, _station = null!, _workarea = null!, _anest = null!, _urg = null!, _staff = null!, _roles = null!, _consent = null!;
    CheckBox _exams = null!, _wholeWords = null!, _distinct = null!, _matOnly = null!;
    StackPanel _devices = null!, _advanced = null!;
    DockPanel _kpis = null!;
    Border _filterCard = null!;
    TextBlock _resultInfo = null!;
    SheetGrid _grid = null!;
    readonly ContentControl _tabHost = new();
    Action<string>? _setTab;
    bool _loading, _fullscreen;
    DispatcherTimer? _debounce;

    static readonly (long id, string code, string label)[] SexItems = { (1, "m", "männlich"), (2, "w", "weiblich"), (3, "d", "divers"), (4, "u", "unbekannt") };

    // ======================================================================= Aufbau

    protected override void Build()
    {
        var nav = Look.Segmented(new[] { ("query", "Datenabfrage"), ("stats", "Statistik & Kennzahlen"), ("saved", "Gespeicherte Abfragen"), ("reports", "Berichte") }, _page, k => { _page = k; ShowPage(); }, out _setNav);
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var title = Look.H(10, Look.Icon(Icons.ChartLine, 24, Look.B(Look.Blue)), Look.T("Auswertungen", 20, FontWeight.Bold));
        title.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(title, Dock.Left);
        head.Children.Add(title);
        nav.HorizontalAlignment = HorizontalAlignment.Right;
        head.Children.Add(nav);
        BuildFilters();
        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), Margin = new Thickness(18, 12, 18, 14) };
        layout.Children.Add(head);
        Grid.SetRow(_pageHost, 1); layout.Children.Add(_pageHost);
        Content = layout;
        ShowPage();
    }

    void ShowPage()
    {
        _setNav?.Invoke(_page);
        _pageHost.Content = _page switch
        {
            "stats" => BuildStatsPage(),
            "saved" => BuildSavedPage(),
            "reports" => BuildReportsPage(),
            _ => BuildQueryPage(),
        };
    }

    Control? _queryPage;
    Control BuildQueryPage()
    {
        if (_queryPage != null) return _queryPage;
        _kpis = new DockPanel { LastChildFill = true };
        var kpiScroll = new ScrollViewer { Content = _kpis, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Margin = new Thickness(0, 10, 0, 10) };

        _grid = new SheetGrid { GridId = "analysis.result", EmptyText = "Keine Datensätze für die gewählten Filter – Filter anpassen und „Abfrage ausführen“." };
        _grid.RowOpen = r => { if (r is ResRow rr && rr.Iid > 0 && AppState.Can(Perm.View)) _ = AppointmentDetail.Open(rr.Iid); };
        _resultInfo = new TextBlock { Foreground = Brushes.White, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.9, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 520 };
        var tabs = Look.Segmented(new[] { ("results", "Ergebnisse"), ("stats", "Statistik"), ("charts", "Diagramme") }, _tab, k => { _tab = k; ShowTab(); }, out _setTab);
        var tools = Look.H(6,
            Look.IconBtn(Icons.Table, "Ergebnisspalten, Reihenfolge, Sortierung und Gruppierung …", () => _ = ColumnsDialog(), "onblue"),
            Look.IconBtn(Icons.FileExcel, "Export Excel", () => _ = Export("xlsx"), "onblue"),
            Look.IconBtn(Icons.FileDelimited, "Export CSV", () => _ = Export("csv"), "onblue"),
            Look.IconBtn(Icons.FilePdfBox, "Export PDF", () => _ = Export("pdf"), "onblue"),
            Look.IconBtn(Icons.Printer, "Drucken", OnPrint, "onblue"),
            Look.IconBtn(Icons.CursorMove, "Ergebnisbereich maximieren / wiederherstellen", ToggleFullscreen, "onblue"));
        // DockPanel statt StackPanel: die Statuszeile kürzt sich bei schmalen Fenstern (Auslassungspunkte) statt die Symbolleiste zu überdecken
        tabs.Margin = new Thickness(0, 0, 12, 0); DockPanel.SetDock(tabs, Dock.Left);
        _resultInfo.MaxWidth = double.PositiveInfinity;
        ToolTip.SetTip(_resultInfo, "Ergebnisumfang, Auswertungsebene und Rechenzeit – Hinweise zur Zählweise per Klick auf „Hinweise“");
        var card = Look.Card(_tabHost, "Ergebnisse", Icons.Table, tools, true, new DockPanel { ClipToBounds = true, Children = { tabs, _resultInfo } });
        ShowTab();

        var g = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*") };
        g.Children.Add(_filterCard);
        Grid.SetRow(kpiScroll, 1); g.Children.Add(kpiScroll);
        Grid.SetRow(card, 2); g.Children.Add(card);
        _queryPage = g;
        _kpiScroll = kpiScroll;
        RenderKpis();
        return g;
    }
    ScrollViewer? _kpiScroll;

    void ToggleFullscreen()
    {
        _fullscreen = !_fullscreen;
        _filterCard.IsVisible = !_fullscreen;
        if (_kpiScroll != null) _kpiScroll.IsVisible = !_fullscreen;
    }

    void ShowTab()
    {
        _setTab?.Invoke(_tab);
        _tabHost.Content = _tab switch
        {
            "stats" => QuickStats(),
            "charts" => ChartsPanel(),
            _ => _grid,
        };
    }

    // ----------------------------------------------------------------------- Filterbereich

    static TextBox Tb(string wm, double w = 110) => new() { Watermark = wm, Width = w };
    static ComboBox Cb(IEnumerable<string> items, int sel = 0, double w = 150) => new() { ItemsSource = items.ToList(), SelectedIndex = sel, Width = w };
    static Control L(string label, Control c) { var x = Look.Labeled(label, c); x.Margin = new Thickness(0, 0, 10, 8); return x; }
    static IEnumerable<(long, string)> LookupItems(string cat) => Md.Of(cat, true).Select(l => (l.Id, l.Name));
    static IEnumerable<(long, string)> StaffItems() => Md.Staff.OrderBy(s => !s.Active).ThenBy(s => s.Name).Select(s => (s.Id, s.FullName + (s.Active ? "" : " (inaktiv)")));

    void BuildFilters()
    {
        _from = Tb("TT.MM.JJJJ"); _to = Tb("TT.MM.JJJJ");
        _from.Text = _q.DateFrom; _to.Text = _q.DateTo;
        var years = new List<string> { "–" }; for (int y = DateTime.Today.Year; y >= DateTime.Today.Year - 15; y--) years.Add(y.ToString());
        _year = Cb(years, 0, 80);
        _month = Cb(new[] { "–" }.Concat(Enumerable.Range(1, 12).Select(DateUtil.MonthName)), 0, 110);
        void YearMonth()
        {
            if (_year.SelectedIndex <= 0) return;
            var y = int.Parse((string)_year.SelectedItem!);
            if (_month.SelectedIndex <= 0) { _from.Text = $"01.01.{y}"; _to.Text = $"31.12.{y}"; }
            else { var d = new DateOnly(y, _month.SelectedIndex, 1); _from.Text = DateUtil.De2(d); _to.Text = DateUtil.De2(d.AddMonths(1).AddDays(-1)); }
        }
        _year.SelectionChanged += (_, _) => { YearMonth(); Changed(); };
        _month.SelectionChanged += (_, _) => { YearMonth(); Changed(); };
        _level = Cb(Levels.All.Select(l => l.label), 2, 270);
        _performed = Cb(new[] { "nur durchgeführte", "nur geplante", "nur abgesagte", "alle" }, 0, 140);
        _exams = new CheckBox { Content = "Untersuchungen einschließen", VerticalAlignment = VerticalAlignment.Bottom };
        _types = new MultiPick("Interventionsart", () => LookupItems(Cat.InterventionType), 180);
        _status = new MultiPick("Status", () => LookupItems(Cat.Status));
        _sex = new MultiPick("Geschlecht", () => SexItems.Select(x => (x.id, x.label)), 120);
        _station = new MultiPick("Station", () => LookupItems(Cat.Station));
        _workarea = new MultiPick("Arbeitsbereich", () => LookupItems(Cat.Workarea));
        _anest = new MultiPick("Anästhesieverfahren", () => LookupItems(Cat.Anesthesia));
        _urg = new MultiPick("Dringlichkeit", () => LookupItems(Cat.Urgency));
        _consent = new MultiPick("Aufklärungsstatus", () => LookupItems(Cat.ConsentStatus));
        _staff = new MultiPick("Interventionalist / beteiligter Arzt", StaffItems, 190);
        _roles = new MultiPick("Beteiligungsrolle", () => LookupItems(Cat.Role));
        _resp = Cb(new[] { "Alle" }.Concat(StaffItems().Select(x => x.Item2)), 0, 170);
        _itn = Cb(new[] { "Alle", "ja", "nein" }, 0, 80);
        _emerg = Cb(new[] { "Alle", "elektiv", "Notfall" }, 0, 100);
        _ageMin = Tb("≥", 60); _ageMax = Tb("≤", 60); _durMin = Tb("≥ min", 70); _durMax = Tb("≤ min", 70);
        _diag = Tb("enthält …", 160); _indic = Tb("enthält …", 160); _patNo = Tb("Patienten-ID", 110); _caseNo = Tb("Fallnummer", 110); _notes = Tb("enthält …", 140); _exam = Tb("Untersuchung", 140);
        _patNo.IsEnabled = _caseNo.IsEnabled = AppState.Can(Perm.AnalysisIdentifying);
        _keyword = new TextBox { Watermark = "Stichwortsuche in Diagnose, Indikation, Bemerkung, Material … (z. B. „SDH“, „Onyx“, „Sofia“, „HEAL“; UND, ODER, NICHT, \"Phrase\", Klammern, Platzhalter *)", MinWidth = 520, HorizontalAlignment = HorizontalAlignment.Stretch };
        _keyword.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) _ = Run(); };
        _wholeWords = new CheckBox { Content = "nur ganze Wörter", VerticalAlignment = VerticalAlignment.Center };
        foreach (var mp in new[] { _types, _status, _sex, _station, _workarea, _anest, _urg, _staff, _roles, _consent }) mp.Changed += Changed;
        foreach (var cb in new[] { _level, _performed, _itn, _emerg, _resp }) cb.SelectionChanged += (_, _) => Changed();
        _exams.IsCheckedChanged += (_, _) => Changed();

        var row1 = new WrapPanel();
        foreach (var c in new[]
        {
            L("Zeitraum von", _from), L("bis", _to), L("Jahr", _year), L("Monat", _month), L("Interventionsart", _types), L("Status", _status), L("Durchführung", _performed),
            L("Interventionalist / Arzt", _staff), L("Beteiligungsrolle", _roles), L("Verantwortlicher Arzt", _resp),
            L("Alter ≥", _ageMin), L("Alter ≤", _ageMax), L("Geschlecht", _sex), L("Station", _station), L("Arbeitsbereich", _workarea),
            L("Anästhesie", _anest), L("ITN", _itn), L("Dringlichkeit", _urg), L("Elektiv/Notfall", _emerg), L("Aufklärung", _consent),
            L("Dauer ≥", _durMin), L("Dauer ≤", _durMax), L("Diagnose", _diag), L("Indikation", _indic), L("Bemerkungen", _notes), L("Untersuchung", _exam),
            L("Patienten-ID", _patNo), L("Fallnummer", _caseNo), L("Auswertungsebene", _level),
        }) row1.Children.Add(c);
        var exWrap = new Border { Child = _exams, Margin = new Thickness(0, 18, 10, 8) }; row1.Children.Add(exWrap);

        // Device-Filter
        _devices = new StackPanel { Spacing = 6 };
        _distinct = new CheckBox { Content = "Mehrere Device-Bedingungen = unterschiedliche Devices derselben Intervention", IsChecked = true };
        _matOnly = new CheckBox { Content = "Device-Ebene: nur passende Materialpositionen", IsChecked = true };
        ToolTip.SetTip(_distinct, "Aktiviert: jede Device-Zeile muss von einer eigenen Materialposition erfüllt werden (z. B. Aspirationskatheter UND Stent-Retriever).\nDeaktiviert: dieselbe Materialposition darf mehrere Zeilen erfüllen.\nAlle Angaben INNERHALB einer Zeile betreffen immer dasselbe Device.");
        _distinct.IsCheckedChanged += (_, _) => Changed(); _matOnly.IsCheckedChanged += (_, _) => Changed();
        var addDev = Look.Btn("Device-Bedingung", Icons.Plus, "ghost", () => { AddDeviceRow(new DeviceCriterion()); });
        var devBox = Look.V(6, Look.H(14, Look.H(6, Look.Icon(Icons.CubeOutline, 16, Look.B(Look.Blue)), Look.T("Material / Devices", 13, FontWeight.SemiBold)), addDev, _distinct, _matOnly), _devices);

        // Stichwort
        var kwRow = new DockPanel();
        var run = Look.Btn("Abfrage ausführen", Icons.Magnify, "primary", () => _ = Run());
        run.Margin = new Thickness(10, 0, 0, 0);
        DockPanel.SetDock(run, Dock.Right); DockPanel.SetDock(_wholeWords, Dock.Right);
        _wholeWords.Margin = new Thickness(10, 0, 0, 0);
        kwRow.Children.Add(run); kwRow.Children.Add(_wholeWords); kwRow.Children.Add(_keyword);

        // Erweiterter Abfragegenerator
        _advanced = new StackPanel();
        var advExp = new Expander { Header = "Erweiterter Abfragegenerator (Bedingungen, Gruppen, UND/ODER, Ausschluss)", Content = _advanced, HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 8, 0, 0) };
        _q.Advanced ??= new ConditionGroup();
        RenderAdvanced();

        var body = Look.V(4, row1, new Border { Height = 1, Background = Look.B(Look.Line), Margin = new Thickness(0, 2, 0, 8) }, devBox, advExp);
        var bodyHost = new ScrollViewer { Content = new Border { Padding = new Thickness(14, 10, 14, 6), Child = body }, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 300, IsVisible = Prefs.Get("analysis.filters") != "0" };
        // Stichwortsuche + „Abfrage ausführen“ liegen fest unter dem scrollbaren Filterbereich: nie abgeschnitten, auch bei eingeklapptem Filter nutzbar
        var kwHost = new Border { Padding = new Thickness(14, 8, 14, 10), BorderBrush = Look.B(Look.Line), BorderThickness = new Thickness(0, 1, 0, 0), Child = kwRow };
        var filterBody = new DockPanel { Children = { kwHost, bodyHost } };
        DockPanel.SetDock(kwHost, Dock.Bottom);
        var reset = Look.Btn("Zurücksetzen", Icons.Refresh, "header", () => { LoadDefinition(new QueryDefinition { DateFrom = $"01.01.{DateTime.Today.Year}", DateTo = DateUtil.De2(DateUtil.Today) }); });
        ToolTip.SetTip(reset, "Abfrage zurücksetzen");
        var save = Look.Btn("Speichern", Icons.ContentSave, "header", () => _ = SaveCurrent(null));
        ToolTip.SetTip(save, "Abfrage speichern");
        var load = Look.Btn("Gespeicherte laden", Icons.FolderOpen, "header", () => _ = PickSaved());
        var examples = Look.Btn("Beispiele", Icons.School, "header", () => ExamplesMenu());
        Button toggle = null!;
        toggle = Look.IconBtn(bodyHost.IsVisible ? Icons.ChevronUp : Icons.ChevronDown, "Filterbereich ein-/ausklappen", () =>
        {
            bodyHost.IsVisible = !bodyHost.IsVisible; Prefs.Set("analysis.filters", bodyHost.IsVisible ? "1" : "0");
            toggle.Content = Look.Icon(bodyHost.IsVisible ? Icons.ChevronUp : Icons.ChevronDown, 16, Brushes.White);
        }, "onblue");
        var runTop = Look.Btn("Abfrage ausführen", Icons.Magnify, "header", () => _ = Run());
        _filterCard = Look.Card(filterBody, "Filter / Suchkriterien", Icons.Filter, Look.H(8, examples, reset, save, load, runTop, toggle));
        foreach (var t in new[] { _from, _to, _ageMin, _ageMax, _durMin, _durMax, _diag, _indic, _patNo, _caseNo, _notes, _exam })
            t.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) _ = Run(); };
    }

    void Changed()
    {
        if (_loading || _res == null) return;
        _debounce ??= new DispatcherTimer(TimeSpan.FromMilliseconds(700), DispatcherPriority.Background, (_, _) => { _debounce!.Stop(); _ = Run(); });
        _debounce.Stop(); _debounce.Start();
    }

    void AddDeviceRow(DeviceCriterion d)
    {
        if (!_q.Devices.Contains(d)) _q.Devices.Add(d);
        var names = Md.Products.Select(p => p.Name).Distinct().OrderBy(x => x).ToList();
        AutoCompleteBox Ac(string wm, IEnumerable<string> items, string? val, Action<string?> set, double w = 150)
        {
            var a = new AutoCompleteBox { Watermark = wm, ItemsSource = items.ToList(), Text = val, Width = w, FilterMode = AutoCompleteFilterMode.ContainsOrdinal, MinimumPrefixLength = 0 };
            a.LostFocus += (_, _) => { set(string.IsNullOrWhiteSpace(a.Text) ? null : a.Text.Trim()); Changed(); };
            a.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) { set(string.IsNullOrWhiteSpace(a.Text) ? null : a.Text.Trim()); _ = Run(); } };
            return a;
        }
        TextBox Num(string wm, double? val, Action<double?> set, double w = 64)
        {
            var t = new TextBox { Watermark = wm, Text = val?.ToString(CultureInfo.CurrentCulture), Width = w };
            t.LostFocus += (_, _) => { set(Text.ParseNum(t.Text)); Changed(); };
            return t;
        }
        var excl = new CheckBox { Content = "ohne", IsChecked = d.Exclude };
        ToolTip.SetTip(excl, "Ausschluss: Interventionen, bei denen ein solches Device verwendet wurde, werden ausgeschlossen");
        excl.IsCheckedChanged += (_, _) => { d.Exclude = excl.IsChecked == true; Changed(); };
        var impl = Cb(new[] { "implantiert: egal", "implantiert", "nicht implantiert" }, d.Implanted is null ? 0 : d.Implanted == 1 ? 1 : 2, 140);
        impl.SelectionChanged += (_, _) => { d.Implanted = impl.SelectedIndex switch { 1 => 1, 2 => 0, _ => null }; Changed(); };
        var usage = new MultiPick("Verwendungsstatus", () => LookupItems(Cat.UsageStatus), 120);
        usage.Set(d.UsageStatusIds);
        usage.Changed += () => { d.UsageStatusIds = usage.Selected.ToList(); Changed(); };
        Border row = null!;
        var del = Look.IconBtn(Icons.Close, "Device-Bedingung entfernen", () => { _q.Devices.Remove(d); _devices.Children.Remove(row); Changed(); }, "ghost", 14);
        var wrap = new WrapPanel();
        foreach (Control c in new Control[]
        {
            excl,
            L("Produkt / Device", Ac("z. B. Sofia", names, d.ProductName, v => d.ProductName = v, 170)),
            L("Hersteller", Ac("Hersteller", Md.Of(Cat.Manufacturer, true).Select(l => l.Name), d.Manufacturer, v => d.Manufacturer = v, 130)),
            L("Produktkategorie", Ac("Kategorie", Md.Of(Cat.DeviceCategory, true).Select(l => l.Name), d.Category, v => d.Category = v, 150)),
            L("Modell / Variante", Ac("Modell", Md.Products.Where(p => p.Model != null).Select(p => p.Model!).Distinct(), d.Model, v => d.Model = v, 120)),
            L("Größe", Ac("z. B. 4x20", Array.Empty<string>(), d.SizeText, v => d.SizeText = v, 90)),
            L("Ø von", Num("mm", d.DiameterMin, v => d.DiameterMin = v)), L("Ø bis", Num("mm", d.DiameterMax, v => d.DiameterMax = v)),
            L("Länge von", Num("mm", d.LengthMin, v => d.LengthMin = v)), L("Länge bis", Num("mm", d.LengthMax, v => d.LengthMax = v)),
            L("ID von", Num("Zoll/mm", d.InnerMin, v => d.InnerMin = v)), L("ID bis", Num("", d.InnerMax, v => d.InnerMax = v)),
            L("AD von", Num("F/mm", d.OuterMin, v => d.OuterMin = v)), L("AD bis", Num("", d.OuterMax, v => d.OuterMax = v)),
            L("Beschichtung", Ac("z. B. HEAL", Md.Of(Cat.Coating, true).Select(l => l.Name), d.Coating, v => d.Coating = v, 110)),
            L("Zusammensetzung", Ac("", Md.Products.Where(p => p.Composition != null).Select(p => p.Composition!).Distinct(), d.Composition, v => d.Composition = v, 110)),
            L("Generation", Ac("", Md.Products.Where(p => p.Generation != null).Select(p => p.Generation!).Distinct(), d.Generation, v => d.Generation = v, 90)),
            L("REF", Ac("", Array.Empty<string>(), d.RefNo, v => d.RefNo = v, 100)),
            L("LOT / Charge", Ac("", Array.Empty<string>(), d.LotNo, v => d.LotNo = v, 100)),
            L("UDI", Ac("", Array.Empty<string>(), d.Udi, v => d.Udi = v, 110)),
            L("Status", usage), L("Implantat", impl),
            L("Mind. Anzahl", Num("Stück", d.MinCount, v => d.MinCount = v is { } x ? (int)x : null, 60)),
            del,
        }) wrap.Children.Add(c);
        excl.Margin = new Thickness(0, 18, 10, 0); del.Margin = new Thickness(0, 16, 0, 0);
        row = new Border { Child = wrap, Padding = new Thickness(8, 4), CornerRadius = new CornerRadius(6), Background = Look.B("#F6F9FD"), BorderBrush = Look.B(Look.Line), BorderThickness = new Thickness(1) };
        _devices.Children.Add(row);
    }

    // ----------------------------------------------------------------------- Erweiterter Abfragegenerator

    void RenderAdvanced()
    {
        _advanced.Children.Clear();
        _advanced.Children.Add(new TextBlock
        {
            Text = "Bedingungen auf beliebige freigegebene Datenfelder. „gleiches Device“: Device-Bedingungen dieser Gruppe müssen von derselben Materialposition erfüllt werden. Bei Auswahlfeldern mehrere Werte mit Semikolon trennen.",
            TextWrapping = TextWrapping.Wrap, Foreground = Look.MutedBrush, FontSize = 12, Margin = new Thickness(0, 0, 0, 6),
        });
        _advanced.Children.Add(GroupEditor(_q.Advanced!, null));
    }

    Control GroupEditor(ConditionGroup g, ConditionGroup? parent)
    {
        var fields = QueryCatalog.Fields(Md).Where(f => AppState.Can(Perm.AnalysisIdentifying) || f.Key is not ("patient_no" or "case_no" or "last_name" or "first_name" or "birth_date")).ToList();
        var panel = new StackPanel { Spacing = 4 };
        var logic = Cb(new[] { "UND – alle Bedingungen", "ODER – mindestens eine" }, g.Logic == "OR" ? 1 : 0, 190);
        logic.SelectionChanged += (_, _) => { g.Logic = logic.SelectedIndex == 1 ? "OR" : "AND"; Changed(); };
        var neg = new CheckBox { Content = "Ausschluss (NICHT)", IsChecked = g.Negate };
        neg.IsCheckedChanged += (_, _) => { g.Negate = neg.IsChecked == true; Changed(); };
        var same = new CheckBox { Content = "gleiches Device", IsChecked = g.SameDevice };
        same.IsCheckedChanged += (_, _) => { g.SameDevice = same.IsChecked == true; Changed(); };
        var addC = Look.Btn("Bedingung", Icons.Plus, "ghost", () => { g.Conditions.Add(new Condition { Field = fields[0].Key, Op = QueryEngine.OpsFor(fields[0].Type).First().key }); RenderAdvanced(); });
        var addG = Look.Btn("Gruppe", Icons.PlaylistPlus, "ghost", () => { g.Groups.Add(new ConditionGroup()); RenderAdvanced(); });
        var hdr = Look.H(8, logic, neg, same, addC, addG);
        if (parent != null) hdr.Children.Add(Look.IconBtn(Icons.Delete, "Gruppe entfernen", () => { parent.Groups.Remove(g); RenderAdvanced(); Changed(); }, "ghost", 14));
        panel.Children.Add(hdr);
        foreach (var c in g.Conditions.ToList())
        {
            var fi = fields.FindIndex(f => f.Key == c.Field); if (fi < 0) fi = 0;
            var field = new ComboBox { ItemsSource = fields.Select(f => f.ToString()).ToList(), SelectedIndex = fi, Width = 300 };
            var f0 = fields[fi];
            var ops = QueryEngine.OpsFor(f0.Type).ToList();
            var op = new ComboBox { ItemsSource = ops.Select(o => o.label).ToList(), SelectedIndex = Math.Max(0, ops.FindIndex(o => o.key == c.Op)), Width = 150 };
            var v1 = new TextBox { Text = c.Values.Count > 0 ? string.Join("; ", c.Values) : c.Value, Width = 200, Watermark = f0.Type switch { "date" => "TT.MM.JJJJ", "num" => "Zahl", "bool" => "ja / nein", "lookup" or "staff" => "Wert(e); getrennt", _ => "Text" } };
            var v2 = new TextBox { Text = c.Value2, Width = 120, Watermark = "bis", IsVisible = c.Op == "between" };
            void Sync()
            {
                var o = ops[Math.Max(0, op.SelectedIndex)].key; c.Op = o;
                v1.IsVisible = o is not ("empty" or "notempty"); v2.IsVisible = o == "between";
                var txt = (v1.Text ?? "").Trim();
                if (fields[field.SelectedIndex].Type is "lookup" or "staff") { c.Values = txt.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList(); c.Value = null; }
                else { c.Value = txt.Length == 0 ? null : txt; c.Values.Clear(); }
                c.Value2 = string.IsNullOrWhiteSpace(v2.Text) ? null : v2.Text.Trim();
            }
            field.SelectionChanged += (_, _) => { c.Field = fields[field.SelectedIndex].Key; c.Op = QueryEngine.OpsFor(fields[field.SelectedIndex].Type).First().key; c.Value = null; c.Values.Clear(); RenderAdvanced(); };
            op.SelectionChanged += (_, _) => { Sync(); Changed(); };
            v1.LostFocus += (_, _) => { Sync(); Changed(); }; v2.LostFocus += (_, _) => { Sync(); Changed(); };
            v1.IsVisible = c.Op is not ("empty" or "notempty");
            var rm = Look.IconBtn(Icons.Close, "Bedingung entfernen", () => { g.Conditions.Remove(c); RenderAdvanced(); Changed(); }, "ghost", 14);
            panel.Children.Add(Look.H(6, field, op, v1, v2, rm));
        }
        foreach (var sub in g.Groups.ToList()) panel.Children.Add(GroupEditor(sub, g));
        return new Border
        {
            Child = panel, Padding = new Thickness(10, 6), Margin = new Thickness(parent == null ? 0 : 18, 2, 0, 2), CornerRadius = new CornerRadius(6),
            BorderBrush = Look.B(parent == null ? Look.LineStrong : Look.Accent), BorderThickness = new Thickness(parent == null ? 1 : 0, 0, 0, 0) + new Thickness(parent == null ? 0 : 3, 0, 0, 0),
            Background = Look.B(parent == null ? "#FBFCFE" : "#F4F8FD"),
        };
    }

    // ----------------------------------------------------------------------- Definition ⇄ Oberfläche

    static long? IdOfStaffIndex(int idx) => idx <= 0 ? null : StaffItems().ElementAtOrDefault(idx - 1).Item1;

    QueryDefinition ReadDefinition()
    {
        var q = _q;
        q.DateFrom = string.IsNullOrWhiteSpace(_from.Text) ? null : _from.Text.Trim();
        q.DateTo = string.IsNullOrWhiteSpace(_to.Text) ? null : _to.Text.Trim();
        q.Year = null; q.Month = null;
        q.Level = Levels.All[Math.Max(0, _level.SelectedIndex)].key;
        q.PerformedFilter = _performed.SelectedIndex switch { 1 => "planned", 2 => "cancelled", 3 => "all", _ => "performed" };
        q.IncludeExams = _exams.IsChecked == true;
        q.TypeIds = _types.Selected.ToList(); q.StatusIds = _status.Selected.ToList();
        q.Sex = SexItems.Where(x => _sex.Selected.Contains(x.id)).Select(x => x.code).ToList();
        q.StationIds = _station.Selected.ToList(); q.WorkareaIds = _workarea.Selected.ToList(); q.AnesthesiaIds = _anest.Selected.ToList();
        q.UrgencyIds = _urg.Selected.ToList(); q.ConsentStatusIds = _consent.Selected.ToList(); q.StaffIds = _staff.Selected.ToList(); q.RoleIds = _roles.Selected.ToList();
        q.ResponsibleStaffId = IdOfStaffIndex(_resp.SelectedIndex);
        q.Itn = _itn.SelectedIndex switch { 1 => 1, 2 => 0, _ => null };
        q.Emergency = _emerg.SelectedIndex switch { 1 => "elective", 2 => "emergency", _ => null };
        int? I(TextBox t) => int.TryParse(t.Text?.Trim(), out var v) ? v : null;
        string? S(TextBox t) => string.IsNullOrWhiteSpace(t.Text) ? null : t.Text.Trim();
        q.AgeMin = I(_ageMin); q.AgeMax = I(_ageMax); q.DurationMin = I(_durMin); q.DurationMax = I(_durMax);
        q.Diagnosis = S(_diag); q.Indication = S(_indic); q.PatientNo = S(_patNo); q.CaseNo = S(_caseNo); q.Notes = S(_notes); q.ExamText = S(_exam);
        q.Keyword = S(_keyword); q.KeywordWholeWords = _wholeWords.IsChecked == true;
        q.DistinctDevices = _distinct.IsChecked == true; q.MaterialOnlyMatching = _matOnly.IsChecked == true;
        q.Devices = q.Devices.Where(d => !d.IsEmpty).ToList();
        if (q.Advanced is { IsEmpty: true }) { }
        return q;
    }

    public void LoadDefinition(QueryDefinition q)
    {
        _loading = true;
        try
        {
            _q = q; _q.Advanced ??= new ConditionGroup();
            if (!IsBuilt) return;
            _from.Text = q.DateFrom; _to.Text = q.DateTo; _year.SelectedIndex = 0; _month.SelectedIndex = 0;
            if (q.Year is { } y)
            {
                if (q.Month is { } m) { var d = new DateOnly(y, m, 1); _from.Text = DateUtil.De2(d); _to.Text = DateUtil.De2(d.AddMonths(1).AddDays(-1)); }
                else { _from.Text = $"01.01.{y}"; _to.Text = $"31.12.{y}"; }
            }
            _level.SelectedIndex = Math.Max(0, Array.FindIndex(Levels.All, l => l.key == q.Level));
            _performed.SelectedIndex = q.PerformedFilter switch { "planned" => 1, "cancelled" => 2, "all" => 3, _ => 0 };
            _exams.IsChecked = q.IncludeExams;
            _types.Set(q.TypeIds); _status.Set(q.StatusIds); _sex.Set(SexItems.Where(x => q.Sex.Contains(x.code)).Select(x => x.id));
            _station.Set(q.StationIds); _workarea.Set(q.WorkareaIds); _anest.Set(q.AnesthesiaIds); _urg.Set(q.UrgencyIds); _consent.Set(q.ConsentStatusIds);
            _staff.Set(q.StaffIds); _roles.Set(q.RoleIds);
            var si = StaffItems().ToList();
            _resp.SelectedIndex = q.ResponsibleStaffId is { } rid ? si.FindIndex(x => x.Item1 == rid) + 1 : 0;
            _itn.SelectedIndex = q.Itn switch { 1 => 1, 0 => 2, _ => 0 };
            _emerg.SelectedIndex = q.Emergency switch { "elective" => 1, "emergency" => 2, _ => 0 };
            _ageMin.Text = q.AgeMin?.ToString(); _ageMax.Text = q.AgeMax?.ToString(); _durMin.Text = q.DurationMin?.ToString(); _durMax.Text = q.DurationMax?.ToString();
            _diag.Text = q.Diagnosis; _indic.Text = q.Indication; _patNo.Text = q.PatientNo; _caseNo.Text = q.CaseNo; _notes.Text = q.Notes; _exam.Text = q.ExamText;
            _keyword.Text = q.Keyword; _wholeWords.IsChecked = q.KeywordWholeWords; _distinct.IsChecked = q.DistinctDevices; _matOnly.IsChecked = q.MaterialOnlyMatching;
            _devices.Children.Clear();
            foreach (var d in q.Devices.ToList()) AddDeviceRow(d);
            RenderAdvanced();
        }
        finally { _loading = false; }
    }

    // ----------------------------------------------------------------------- Ausführung

    public override async Task Reload() { if (_res != null || _page == "query") await Run(); }

    public async Task Run()
    {
        if (!IsBuilt) return;
        _debounce?.Stop();
        if (!AppState.Can(Perm.Analysis)) { _resultInfo.Text = "Keine Berechtigung für Auswertungen."; return; }
        var q = ReadDefinition();
        _resultInfo.Text = "Abfrage läuft …";
        var res = await Ui.Load(() => AppState.Svc.RunQuery(q.Clone()));
        if (res == null) { _resultInfo.Text = "Abfrage fehlgeschlagen – Filterangaben prüfen."; return; }
        _res = res;
        ShowResult();
    }

    sealed class ResRow { public int I; public long Key; public long Iid; public List<string?> V = new(); }

    void ShowResult()
    {
        var res = _res!;
        _grid.Columns.Clear();
        for (int i = 0; i < res.Columns.Count; i++)
        {
            var ci = i; var col = res.Columns[i];
            var sc = new SheetColumn
            {
                Key = col.Key, Header = col.Label, HeaderTip = col.Description, Width = Math.Max(col.Type switch { "num" => 80, "date" => 92, "bool" => 60, _ => col.Key is "devices" or "participants" or "diagnosis" ? 220 : 140 }, Math.Min(240, col.Label.Length * 7.2 + 24)),
                Kind = CellKind.ReadOnly, Align = col.Type == "num" ? TextAlignment.Right : TextAlignment.Left,
                Get = r => ((ResRow)r).V[ci],
                Display = r => Fmt(((ResRow)r).V[ci], col),
                Tooltip = r => ((ResRow)r).V[ci] is { Length: > 30 } s ? s : null,
            };
            if (col.Type == "num") sc.SortKey = r => Text.ParseNum(((ResRow)r).V[ci]) is { } d ? d : double.MinValue;
            if (col.Key == "status") sc.Pill = r => ((ResRow)r).V[ci] is { } s ? (Planning.Hex(Md.FindByName(Cat.Status, s)?.Color) is { } c ? (Look.Lighten(c, 0.8).ToString(), c.ToString()) : ("#EEF1F5", "#1B2B44")) : null;
            if (col.Key == "sex") sc.Foreground = r => ((ResRow)r).V[ci] switch { "m" => Color.Parse("#1F5FA8"), "w" => Color.Parse("#C2185B"), _ => null };
            _grid.Columns.Add(sc);
        }
        _grid.GridId = "analysis.result." + res.Level;
        _grid.LoadPrefs();
        _grid.SetRows(Enumerable.Range(0, res.Rows.Count).Select(i => (object)new ResRow { I = i, Key = res.RowKeys[i], Iid = res.RowInterventionIds[i], V = res.Rows[i] }));
        var lvl = Levels.All.First(l => l.key == res.Level).label;
        _resultInfo.Text = $"{res.Rows.Count:N0} Datensätze · {lvl} · {res.ElapsedMs:N0} ms" + (res.Notes.Count > 0 ? " · ⓘ Hinweise" : "");
        ToolTip.SetTip(_resultInfo, "Filter: " + res.Description + (res.Notes.Count > 0 ? "\n\n" + string.Join("\n", res.Notes) : ""));
        RenderKpis();
        if (_tab != "results") ShowTab();
    }

    static string? Fmt(string? v, ResultColumn c)
    {
        if (v == null) return null;
        if (c.Type == "date" && v.Length == 10 && DateUtil.ParseDate(v) is { } d) return DateUtil.De2(d);
        if (c.Key == "sex") return Stats.SexLabel(v) is { Length: > 0 } s ? s : v;
        if (c.Type == "num" && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var n)) return n.ToString("0.##", CultureInfo.GetCultureInfo("de-DE"));
        return v;
    }

    // ----------------------------------------------------------------------- Kennzahlen

    static readonly (string key, string label)[] KpiCatalog =
    {
        ("n", "Interventionen"), ("patients", "Patienten"), ("cases", "Behandlungsfälle"), ("male", "Männlich"), ("female", "Weiblich"), ("age", "Durchschnittsalter"),
        ("duration", "Ø Interventionsdauer"), ("devices", "Verwendete Devices"), ("median_age", "Medianalter"), ("median_dur", "Mediane Dauer"), ("emergency", "Notfallanteil"),
        ("itn", "Anteil ITN"), ("implanted", "Implantierte Devices"), ("dev_per", "Ø Devices / Intervention"), ("diverse", "Divers / unbekannt"), ("nocase", "Ohne Behandlungsfall"),
    };

    void RenderKpis()
    {
        if (_kpis == null) return;
        _kpis.Children.Clear();
        var tiles = new Avalonia.Controls.Primitives.UniformGrid { Rows = 1 };
        var k = _res?.Kpis;
        var chosen = (Prefs.Get("analysis.kpis") ?? "n,patients,cases,male,female,age,duration,devices").Split(',').ToList();
        string Pct(int a, int b) => b == 0 ? "–" : (100.0 * a / b).ToString("0", CultureInfo.InvariantCulture) + " %";
        int sexN = k == null ? 0 : k.Male + k.Female + k.Diverse + k.SexMissing;
        foreach (var key in chosen)
        {
            if (k == null) break;
            (string icon, string value, string label, string? sub, string color) t = key switch
            {
                "n" => (Icons.AccountGroup, k.Interventions.ToString("N0"), "Interventionen", null, "#1F5FA8"),
                "patients" => (Icons.Account, k.Patients.ToString("N0"), "Patienten", null, "#1F5FA8"),
                "cases" => (Icons.FileDocumentOutline, k.Cases.ToString("N0"), "Fälle", k.InterventionsWithoutCase > 0 ? $"{k.InterventionsWithoutCase} Interv. ohne Fall" : null, "#1F5FA8"),
                "male" => (Icons.GenderMale, $"{k.Male:N0} ({Pct(k.Male, sexN)})", "Männlich", "bezogen auf Patienten", "#1F5FA8"),
                "female" => (Icons.GenderFemale, $"{k.Female:N0} ({Pct(k.Female, sexN)})", "Weiblich", "bezogen auf Patienten", "#C2185B"),
                "diverse" => (Icons.Account, $"{k.Diverse} / {k.SexMissing}", "Divers / fehlend", null, "#5B6B82"),
                "age" => (Icons.CalendarBlank, k.Age.Mean is { } m ? $"{m:0.0} Jahre" : "–", "Ø Alter", $"SD {Text.Num(k.Age.Sd)}; n={k.Age.N}, fehlend {k.Age.Missing}", "#1F5FA8"),
                "median_age" => (Icons.CalendarBlank, k.Age.Median is { } m2 ? $"{m2:0.#} Jahre" : "–", "Medianalter", $"IQR {Text.Num(k.Age.Q1)}–{Text.Num(k.Age.Q3)}", "#1F5FA8"),
                "duration" => (Icons.ClockOutline, k.Duration.Mean is { } d ? $"{d:0} min" : "–", "Ø Dauer", $"n={k.Duration.N}, fehlend {k.Duration.Missing}", "#1F5FA8"),
                "median_dur" => (Icons.ClockOutline, k.Duration.Median is { } d2 ? $"{d2:0} min" : "–", "Mediane Dauer", $"IQR {Text.Num(k.Duration.Q1)}–{Text.Num(k.Duration.Q3)}", "#1F5FA8"),
                "devices" => (Icons.LayersOutline, k.DevicesUsed.ToString("N0"), "Devices", $"{k.DevicePositions} Positionen", "#1F5FA8"),
                "implanted" => (Icons.Cube, k.DevicesImplanted.ToString("N0"), "Implantierte Devices", null, "#2E9E8F"),
                "dev_per" => (Icons.Sigma, k.Interventions == 0 ? "–" : ((double)k.DevicesUsed / k.Interventions).ToString("0.0", CultureInfo.GetCultureInfo("de-DE")), "Ø Devices je Interv.", null, "#1F5FA8"),
                "emergency" => (Icons.Alert, Pct(k.Emergency, k.Emergency + k.Elective), "Notfallanteil", $"{k.Emergency} Notfall / {k.Elective} elektiv / {k.UrgencyMissing} fehlend", "#C62828"),
                "itn" => (Icons.HeartPulse, Pct(k.ItnYes, k.ItnYes + k.ItnNo), "Anteil ITN", $"{k.ItnYes} ja / {k.ItnNo} nein / {k.ItnMissing} fehlend", "#7A5CC4"),
                "nocase" => (Icons.FileDocumentOutline, k.InterventionsWithoutCase.ToString(), "Ohne Fall", null, "#5B6B82"),
                _ => ("", "", "", null, ""),
            };
            if (t.icon == "") continue;
            var col = Color.Parse(t.color);
            var tile = new Border
            {
                Background = Brushes.White, CornerRadius = new CornerRadius(10), BorderBrush = Look.B(Look.Line), BorderThickness = new Thickness(1), Padding = new Thickness(8, 8), Margin = new Thickness(0, 0, 8, 0), ClipToBounds = true,
                // DockPanel statt StackPanel: die Textspalte erhält eine begrenzte Breite, damit Auslassungspunkte greifen statt hartem Abschneiden
                Child = new DockPanel
                {
                    Children =
                    {
                        new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(14), Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center, Background = Look.B(Look.Lighten(col, 0.86)), Child = Look.Icon(t.icon, 16, Look.B(col)), [DockPanel.DockProperty] = Dock.Left },
                        Look.V(0, new TextBlock { Text = t.value, FontSize = 17, FontWeight = FontWeight.Bold, TextTrimming = TextTrimming.CharacterEllipsis },
                                  new TextBlock { Text = t.label, FontSize = 11.5, Foreground = Look.MutedBrush, TextTrimming = TextTrimming.CharacterEllipsis }),
                    },
                },
            };
            var full = KpiCatalog.FirstOrDefault(x => x.key == key).label ?? t.label;
            ToolTip.SetTip(tile, $"{full}: {t.value}" + (t.sub != null ? "\n" + t.sub + "\n" + k.Reference : ""));
            tiles.Children.Add(tile);
        }
        if (k == null) tiles.Children.Add(new TextBlock { Text = "Kennzahlen erscheinen nach „Abfrage ausführen“.", Foreground = Look.MutedBrush, VerticalAlignment = VerticalAlignment.Center });
        var more = Look.IconBtn(Icons.Tune, "Weitere Kennzahlen auswählen …", () => _ = PickKpis(), "secondary");
        more.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(more, Dock.Right);
        _kpis.Children.Add(more);
        _kpis.Children.Add(tiles);
        FitKpis();
        if (!_kpiHooked) { _kpiHooked = true; _kpis.SizeChanged += (_, _) => FitKpis(); }
    }

    bool _kpiHooked;

    /// <summary>Adaptive Kachelanordnung: mindestens ca. 150 px je Kachel, sonst gleichmäßiger Umbruch auf mehrere Zeilen (z. B. 1280 × 800).</summary>
    void FitKpis()
    {
        if (_kpis.Children.OfType<Avalonia.Controls.Primitives.UniformGrid>().FirstOrDefault() is not { } ug) return;
        int n = Math.Max(1, ug.Children.Count);
        double w = _kpis.Bounds.Width - 48;
        int fit = w <= 0 ? n : Math.Clamp((int)(w / 150), 1, n);
        int rows = (int)Math.Ceiling(n / (double)fit);
        ug.Rows = 0; ug.Columns = (int)Math.Ceiling(n / (double)rows);
    }

    async Task PickKpis()
    {
        var chosen = (Prefs.Get("analysis.kpis") ?? "n,patients,cases,male,female,age,duration,devices").Split(',').ToHashSet();
        var boxes = KpiCatalog.Select(x => new CheckBox { Content = x.label, IsChecked = chosen.Contains(x.key), Tag = x.key }).ToList();
        var wrap = new WrapPanel(); foreach (var b in boxes) { b.Width = 220; wrap.Children.Add(b); }
        if (await Dialogs.Show("Kennzahlen auswählen", wrap, new[] { ("cancel", "Abbrechen", "secondary"), ("ok", "Übernehmen", "primary") }, 500, Icons.Tune) != "ok") return;
        Prefs.Set("analysis.kpis", string.Join(",", boxes.Where(b => b.IsChecked == true).Select(b => (string)b.Tag!)));
        RenderKpis();
    }

    // ----------------------------------------------------------------------- Spalten

    async Task ColumnsDialog()
    {
        var q = ReadDefinition();
        var defs = QueryCatalog.Columns(q.Level, Md);
        bool ident = AppState.Can(Perm.AnalysisIdentifying);
        var current = q.Columns.Count > 0 ? q.Columns.ToList() : defs.Where(d => d.Default).Select(d => d.Key).ToList();
        var order = current.Concat(defs.Select(d => d.Key).Where(k => !current.Contains(k))).ToList();
        var list = new ListBox { Height = 380 };
        var checks = new Dictionary<string, CheckBox>();
        void Fill(string? select = null)
        {
            list.Items.Clear();
            foreach (var k in order)
            {
                var d = defs.First(x => x.Key == k);
                if (!checks.TryGetValue(k, out var cb))
                {
                    cb = new CheckBox { Content = d.Label + (d.Identifying ? "  🔒" : ""), IsChecked = current.Contains(k), IsEnabled = ident || !d.Identifying, Tag = k };
                    if (d.Identifying) ToolTip.SetTip(cb, ident ? "Identifizierendes Merkmal" : "Identifizierendes Merkmal – keine Berechtigung");
                    checks[k] = cb;
                }
                list.Items.Add(cb);
            }
            if (select != null) list.SelectedItem = checks[select];
        }
        Fill();
        void Move(int delta)
        {
            if (list.SelectedItem is not CheckBox cb) return;
            var k = (string)cb.Tag!; var i = order.IndexOf(k); var j = i + delta;
            if (j < 0 || j >= order.Count) return;
            (order[i], order[j]) = (order[j], order[i]);
            Fill(k);
        }
        var sortItems = new[] { "(Standard: Datum)" }.Concat(defs.Select(d => d.Label)).ToList();
        var sort = Cb(sortItems, q.SortBy is { } sb ? defs.FindIndex(d => d.Key == sb) + 1 : 0, 260);
        var desc = new CheckBox { Content = "absteigend", IsChecked = q.SortDesc };
        var group = Cb(new[] { "(keine)" }.Concat(defs.Select(d => d.Label)), q.GroupBy is { } gb ? defs.FindIndex(d => d.Key == gb) + 1 : 0, 260);
        var content = Look.V(10,
            new TextBlock { Text = "Spalten auswählen und mit ↑/↓ anordnen. Auswahl, Reihenfolge, Sortierung und Gruppierung werden mit gespeicherten Abfragen gesichert.", TextWrapping = TextWrapping.Wrap, Foreground = Look.MutedBrush, FontSize = 12 },
            new DockPanel { Children = { new StackPanel { Spacing = 6, Margin = new Thickness(8, 0, 0, 0), [DockPanel.DockProperty] = Dock.Right, Children = { Look.IconBtn(Icons.ArrowUp, "nach oben", () => Move(-1)), Look.IconBtn(Icons.ArrowDown, "nach unten", () => Move(1)) } }, list } },
            Look.H(10, Look.Labeled("Sortierung", sort), desc), Look.Labeled("Gruppierung (Zeilen nach diesem Merkmal zusammenfassen)", group));
        var r = await Dialogs.Show("Ergebnisspalten", content, new[] { ("cancel", "Abbrechen", "secondary"), ("default", "Standard", "secondary"), ("ok", "Übernehmen", "primary") }, 560, Icons.Table);
        if (r == "default") { _q.Columns.Clear(); _q.SortBy = null; _q.GroupBy = null; }
        else if (r == "ok")
        {
            _q.Columns = order.Where(k => checks[k].IsChecked == true).ToList();
            _q.SortBy = sort.SelectedIndex > 0 ? defs[sort.SelectedIndex - 1].Key : null; _q.SortDesc = desc.IsChecked == true;
            _q.GroupBy = group.SelectedIndex > 0 ? defs[group.SelectedIndex - 1].Key : null;
        }
        else return;
        await Run();
    }

    // ----------------------------------------------------------------------- Export und Druck

    async Task Export(string format)
    {
        if (_res == null) { Toasts.Show("Bitte zuerst eine Abfrage ausführen.", "warn"); return; }
        bool cI = AppState.Can(Perm.ExportIdentifying), cP = cI || AppState.Can(Perm.ExportPseudonymized), cA = cP || AppState.Can(Perm.ExportAggregated);
        if (!cA) { await Dialogs.Message("Export nicht erlaubt", "Für Exporte aus Auswertungen fehlt die Berechtigung. Drucken der Kennzahlen ist möglich.", Icons.Lock); return; }
        var modes = new List<(string key, string label)>();
        if (cP) modes.Add(("pseudonymized", "Pseudonymisiert – ohne direkt identifizierende Merkmale, stabile projektbezogene Pseudonyme"));
        if (cI) modes.Add(("identifying", "Personenbezogen (identifizierend)"));
        modes.Add(("aggregated", "Ausschließlich aggregierte Daten (Kennzahlen und Häufigkeiten)"));
        var mode = new ComboBox { ItemsSource = modes.Select(m => m.label).ToList(), SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
        var project = new TextBox { Text = Prefs.Get("analysis.project") ?? "", Watermark = "Projektbezeichnung (z. B. Studie cSDH 2025) – gleiche Bezeichnung = gleiche Pseudonyme" };
        var sel = _grid.SelectedRows();
        var onlySel = new CheckBox { Content = $"Nur ausgewählte Datensätze ({sel.Count})", IsChecked = false, IsEnabled = sel.Count > 0 };
        var visible = new CheckBox { Content = "Nur sichtbare Spalten der Ergebnistabelle", IsChecked = true };
        var info = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12, Foreground = Look.MutedBrush };
        void Upd()
        {
            var k = modes[Math.Max(0, mode.SelectedIndex)].key;
            project.IsEnabled = k == "pseudonymized";
            info.Text = k switch
            {
                "pseudonymized" => "Pseudonymisierte Exporte bleiben datenschutzrechtlich personenbezogene Daten, sofern eine Reidentifizierung möglich ist. Die Zuordnungstabelle Pseudonym ↔ Patient wird getrennt und geschützt lokal gespeichert und NICHT exportiert. Der Export wird protokolliert.",
                "identifying" => "Die Datei enthält direkt identifizierende Patientendaten. Nur auf freigegebenen Klinik-Laufwerken speichern. Der Export wird protokolliert.",
                _ => "Es werden ausschließlich aggregierte Kennzahlen und Häufigkeiten exportiert (keine Einzeldatensätze).",
            };
        }
        mode.SelectionChanged += (_, _) => Upd(); Upd();
        var r = await Dialogs.Show($"Wissenschaftlicher Export ({format.ToUpperInvariant()})", Look.V(10, Look.Labeled("Exportmodus", mode), Look.Labeled("Projekt (Pseudonymisierung)", project), onlySel, visible, info),
            new[] { ("cancel", "Abbrechen", "secondary"), ("ok", "Speichern unter …", "primary") }, 620, Icons.Export);
        if (r != "ok") return;
        var opts = new ExportOptions { Mode = modes[mode.SelectedIndex].key, Project = project.Text, Format = format };
        if (opts.Mode == "pseudonymized" && string.IsNullOrWhiteSpace(opts.Project)) { Toasts.Show("Bitte eine Projektbezeichnung angeben (stabile Pseudonyme je Projekt).", "warn"); return; }
        Prefs.Set("analysis.project", project.Text);
        if (onlySel.IsChecked == true) opts.OnlyKeys = sel.Cast<ResRow>().Select(x => x.Key).ToList();
        if (visible.IsChecked == true) opts.Columns = _grid.Columns.Where(c => c.Visible).Select(c => c.Key).ToList();
        var path = await Exporter.SaveFile("NEOS_Auswertung", format);
        if (path == null) return;
        var q = ReadDefinition().Clone();
        var t = await Ui.Load(() => AppState.Svc.PrepareExport(q, opts));
        if (t == null) return;
        var data = new Sheet { Name = "Daten", Title = t.Title, Headers = t.Columns.Select(c => c.Label).ToList(), Types = t.Columns.Select(c => c.Type).ToList(), Rows = t.Rows };
        var doc = new Sheet { Name = "Dokumentation", Title = "Dokumentation des Exports", Headers = new() { "Bereich", "Merkmal", "Wert / Bedeutung" }, Rows = t.DocRows.Select(x => x.Select(v => (string?)v).ToList()).ToList(), WrapText = true };
        var err = await Task.Run(() =>
        {
            try
            {
                switch (format)
                {
                    case "csv":
                        Tabular.WriteCsv(path, data, Md.Setting("csv_separator", ";"));
                        Tabular.WriteCsv(Path.ChangeExtension(path, null) + "_Dokumentation.csv", doc, Md.Setting("csv_separator", ";"));
                        break;
                    case "pdf": PdfSections.Write(path, new List<(string?, Sheet)> { ("Daten", data), ("Dokumentation", doc) }, Exporter.Meta("NEOS-Auswertung", _res.Description, true, opts.Mode == "identifying" ? null : opts.Mode == "pseudonymized" ? "pseudonymisiert" : "aggregiert")); break;
                    default: Tabular.WriteXlsx(path, new[] { data, doc }); break;
                }
                return (string?)null;
            }
            catch (Exception ex) { ErrorLog.Write("Auswertungsexport", ex); return ex.Message; }
        });
        if (err != null) Toasts.Show("Export fehlgeschlagen: " + err, "error");
        else Toasts.Show($"Export gespeichert ({t.Rows.Count} Zeilen{(format == "csv" ? ", Dokumentation als separate CSV" : "")}).", "ok");
    }

    public override void OnPrint()
    {
        if (_res == null) { Toasts.Show("Bitte zuerst eine Abfrage ausführen.", "warn"); return; }
        var sheets = new List<(string?, Sheet)> { ("Kennzahlen", KpiSheet(_res)) };
        if (_tab == "stats") sheets.AddRange(QuickSheets(_res).Select(s => ((string?)s.Name, s)));
        else if (_tab == "charts") sheets.AddRange(_charts.Select(c => ((string?)c.Title, new Sheet { Name = c.Title ?? "Diagramm", ImagePng = c.ToPng(900, 380) })));
        else sheets.Add(("Ergebnisse", Exporter.SheetOf(_grid, "Ergebnisse", "Ergebnisse", !AppState.Can(Perm.AnalysisIdentifying))));
        _ = Exporter.PrintWith("Auswertung", p => PdfSections.Write(p, sheets, Exporter.Meta("NEOS-Auswertung", _res.Description)));
    }

    public override void OnMasterDataChanged() { if (IsBuilt) { _queryPage = null; Build(); } base.OnMasterDataChanged(); }
}
