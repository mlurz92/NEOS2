using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using NEOS.App.Shell;
using NEOS.App.UI;
using NEOS.Core.Models;
using NEOS.Core.Services;
using NEOS.Core.Util;

namespace NEOS.App.Modules;

/// <summary>Patienten: Suche (Name, Fallnummer, Patienten-ID, Geburtsdatum), Stammdaten, Historie, Interventionen, Devices, Fälle, Dublettenzusammenführung, Neuzuordnung mit Protokoll.</summary>
public sealed class PatientsModule : ModuleView
{
    public override string Key => "patients";
    public override string Title => "Patienten";
    static INeosService Svc => AppState.Svc;
    SheetGrid _list = null!;
    TextBox _search = null!;
    TextBlock _listInfo = null!;
    Border _detailHost = null!;
    long? _selected;
    string _detailTab = "apps";
    Patient? _p;
    int _loadSeq;

    protected override void Build()
    {
        _search = Look.SearchBox("Name, Fallnr., Patienten-ID oder Geb.-Datum …", t => _ = LoadList(), 300);
        _listInfo = Look.T("", 12, FontWeight.Normal, Look.MutedBrush);
        _list = new SheetGrid { GridId = "pat.list", RowKey = r => ((Patient)r).Id, EmptyText = "Keine Patienten gefunden", AllowSort = true };
        _list.Columns.Add(new SheetColumn { Key = "name", Header = "Name, Vorname", Width = 170, Stretch = 1, Bold = true, CanHide = false, Get = r => ((Patient)r).FullName });
        _list.Columns.Add(new SheetColumn { Key = "birth", Header = "Geb.", Width = 84, Get = r => ((Patient)r).BirthDisplay, SortKey = r => ((Patient)r).BirthDate ?? ((Patient)r).BirthYear?.ToString() });
        _list.Columns.Add(new SheetColumn { Key = "pid", Header = "Pat.-ID", Width = 80, Get = r => ((Patient)r).PatientNo });
        _list.Columns.Add(new SheetColumn { Key = "n", Header = "Termine", Width = 62, Align = TextAlignment.Right, Get = r => ((Patient)r).AppointmentCount.ToString(), SortKey = r => ((Patient)r).AppointmentCount, HeaderTip = "Anzahl Termine (davon Interventionen im Tooltip)", Tooltip = r => $"{((Patient)r).InterventionCount} Intervention(en)" });
        _list.Columns.Add(new SheetColumn { Key = "last", Header = "Letzter Termin", Width = 110, HeaderTip = "Datum des zuletzt geplanten bzw. durchgeführten Termins", Get = r => DateUtil.ParseDate(((Patient)r).LastDate) is { } d ? DateUtil.De2(d) : null, SortKey = r => ((Patient)r).LastDate });
        _list.LoadPrefs();
        _list.SelectionChanged += () => { if (_list.ActiveRow is Patient p && p.Id != _selected) _ = ShowPatient(p.Id); };
        _list.RowOpen = r => _ = ShowPatient(((Patient)r).Id);
        _list.BuildContextMenu = req =>
        {
            if (req.Row is not Patient p) return;
            req.Add("Öffnen", Icons.Account, () => _ = ShowPatient(p.Id));
            if (Planning.CanPatients)
            {
                req.Add("Mit anderem Patienten zusammenführen …", Icons.Merge, () => _ = Merge(p));
                req.Add("Patient löschen …", Icons.Delete, () => _ = DeletePatient(p));
            }
            req.Add("Änderungsverlauf …", Icons.History, () => _ = Planning.ShowHistory("patients", p.Id, p.FullName));
        };
        var newBtn = Look.Btn("Neuer Patient", Icons.AccountPlus, "header", () => _ = NewPatient());
        newBtn.IsVisible = Planning.CanPatients;
        var top = new DockPanel { Margin = new Thickness(12, 10, 12, 6) };
        DockPanel.SetDock(_listInfo, Dock.Bottom); _listInfo.Margin = new Thickness(2, 6, 0, 0);
        top.Children.Add(_listInfo);
        _search.Width = double.NaN;
        top.Children.Add(_search);
        var listBody = new DockPanel();
        DockPanel.SetDock(top, Dock.Top); listBody.Children.Add(top);
        listBody.Children.Add(new Border { Margin = new Thickness(10, 0, 10, 10), Child = _list });
        var listCard = Look.Card(listBody, "Patienten", Icons.AccountSearch, newBtn);

        _detailHost = new Border();
        ShowEmpty();
        var root = new Grid { ColumnDefinitions = new ColumnDefinitions("560,14,*"), Margin = new Thickness(18, 14, 14, 10) };
        root.Children.Add(listCard);
        var splitter = new GridSplitter { Background = Brushes.Transparent, ResizeDirection = GridResizeDirection.Columns };
        Grid.SetColumn(splitter, 1); root.Children.Add(splitter);
        Grid.SetColumn(_detailHost, 2); root.Children.Add(_detailHost);
        Content = root;
    }

    void ShowEmpty()
    {
        _detailHost.Child = Look.Card(new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Spacing = 10, Margin = new Thickness(30),
            Children =
            {
                Look.Icon(Icons.AccountSearch, 54, Look.LineStrongBrush),
                new TextBlock { Text = "Patient in der Liste auswählen", FontSize = 16, FontWeight = FontWeight.SemiBold, Foreground = Look.MutedBrush, HorizontalAlignment = HorizontalAlignment.Center },
                new TextBlock { Text = "Suche nach Name („Müller, J“), Fallnummer, Patienten-ID oder Geburtsdatum (TT.MM.JJJJ).", FontSize = 12.5, Foreground = Look.MutedBrush, HorizontalAlignment = HorizontalAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 420, TextAlignment = TextAlignment.Center },
            }
        });
    }

    public override async Task Reload()
    {
        await LoadList();
        if (_selected is { } id) await ShowPatient(id, keepTab: true);
    }

    async Task LoadList()
    {
        var text = (_search.Text ?? "").Trim();
        var max = text.Length == 0 ? 300 : 1000;
        var list = await Ui.Load(() => Svc.SearchPatients(text.Length == 0 ? null : text, max));
        if (list == null) return;
        if (text.Length == 0) list = list.OrderByDescending(p => p.LastDate ?? "").ThenBy(p => p.LastName).ToList();
        _list.SetRows(list);
        _listInfo.Text = text.Length == 0 ? $"Zuletzt geplante Patienten ({list.Count}) – Suchbegriff eingeben für alle Treffer" : $"{list.Count} Treffer" + (list.Count >= max ? " (Anzeige begrenzt – Suche verfeinern)" : "");
    }

    /// <summary>Öffnet einen Patienten (auch aus anderen Modulen).</summary>
    public void SelectPatient(long id)
    {
        if (!IsBuilt) { _selected = id; return; }
        _ = ShowPatient(id);
    }

    async Task ShowPatient(long id, bool keepTab = false)
    {
        int seq = ++_loadSeq;
        _selected = id;
        var pT = Ui.Load(() => Svc.GetPatient(id));
        var aT = Ui.Load(() => Svc.GetPatientAppointments(id), true);
        var mT = Ui.Load(() => Svc.GetPatientMaterials(id), true);
        var cT = Ui.Load(() => Svc.GetCases(id), true);
        var p = await pT;
        var apps = await aT ?? new(); var mats = await mT ?? new(); var cases = await cT ?? new();
        if (seq != _loadSeq) return;
        if (p == null) { _selected = null; ShowEmpty(); return; }
        _p = p;
        if (!keepTab) _detailTab = "apps";
        if (_list.FindRow(id) != null) _list.FocusRow(id);
        BuildDetail(p, apps, mats, cases);
    }

    void BuildDetail(Patient p, List<Appointment> apps, List<Material> mats, List<Case> cases)
    {
        bool ed = Planning.CanPatients;
        var age = DateUtil.AgeAt(DateUtil.ParseDate(p.BirthDate), p.BirthYear, DateUtil.Today);
        var headRight = Look.H(8);
        if (ed)
        {
            headRight.Children.Add(Look.Btn("Neuer Termin", Icons.CalendarPlus, "header", () => _ = NewAppointment(p)));
            headRight.Children.Add(Look.IconBtn(Icons.Merge, "Dublette zusammenführen …", () => _ = Merge(p), "onblue"));
        }
        headRight.Children.Add(Look.IconBtn(Icons.Printer, "Patientenübersicht drucken", () => _ = Print(p, apps, mats), "onblue"));
        headRight.Children.Add(Look.IconBtn(Icons.History, "Änderungsverlauf", () => _ = Planning.ShowHistory("patients", p.Id, p.FullName), "onblue"));
        var sub = new TextBlock
        {
            Text = string.Join("  ·  ", new[] { p.BirthDisplay.Length > 0 ? "geb. " + p.BirthDisplay : null, age != null ? $"{age} Jahre" : null, p.Sex switch { "m" => "männlich", "w" => "weiblich", "d" => "divers", _ => null }, p.PatientNo is { Length: > 0 } ? "PID " + p.PatientNo : null }.Where(s => s != null)),
            Foreground = Brushes.White, Opacity = 0.9, FontSize = 13, VerticalAlignment = VerticalAlignment.Center,
        };

        // Stammdatenformular
        var form = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*,*"), ColumnSpacing = 12, RowSpacing = 8, Margin = new Thickness(16, 12, 16, 6) };
        form.RowDefinitions = new RowDefinitions("Auto,Auto,Auto");
        void Field(int r, int c, int span, string label, Control input) { var l = Look.Labeled(label, input); Grid.SetRow(l, r); Grid.SetColumn(l, c); Grid.SetColumnSpan(l, span); form.Children.Add(l); }
        TextBox Tb(string field, string? val, Func<string, object?>? conv = null, Func<string, string?>? validate = null)
        {
            var tb = new TextBox { Text = val ?? "", IsReadOnly = !ed };
            tb.LostFocus += async (_, _) =>
            {
                var v = (tb.Text ?? "").Trim();
                if (v == (val ?? "")) return;
                if (validate?.Invoke(v) is { } err) { Toasts.Show(err, "warn"); tb.Text = val ?? ""; return; }
                object? nv = v.Length == 0 ? null : conv != null ? conv(v) : v;
                if (field == "last_name" && v.Length == 0) { Toasts.Show("Nachname darf nicht leer sein.", "warn"); tb.Text = val ?? ""; return; }
                if (await Ui.Save(() => Svc.Patch("patients", p.Id, new() { [field] = nv }, new() { [field] = field == "birth_date" ? p.BirthDate : val })))
                {
                    val = v;
                    if (field == "birth_date" && nv is string iso) _ = Ui.Save(() => Svc.Patch("patients", p.Id, new() { ["birth_year"] = (long)int.Parse(iso[..4]) }, null));
                }
                else tb.Text = val ?? "";
            };
            return tb;
        }
        Field(0, 0, 1, "Nachname", Tb("last_name", p.LastName));
        Field(0, 1, 1, "Vorname", Tb("first_name", p.FirstName));
        Field(0, 2, 1, "Geburtsdatum (TT.MM.JJJJ)", Tb("birth_date", p.BirthDisplay.Length == 10 ? p.BirthDisplay : null, v => DateUtil.Iso(DateUtil.ParseDate(v)!.Value),
            v => DateUtil.ParseDate(v) is { } d ? (d > DateUtil.Today || d.Year < 1890 ? "Geburtsdatum nicht plausibel." : null) : "Ungültiges Datum (TT.MM.JJJJ)."));
        var sex = new ComboBox { ItemsSource = new[] { "", "männlich", "weiblich", "divers" }, SelectedIndex = p.Sex switch { "m" => 1, "w" => 2, "d" => 3, _ => 0 }, IsEnabled = ed, HorizontalAlignment = HorizontalAlignment.Stretch };
        sex.SelectionChanged += async (_, _) =>
        {
            var v = sex.SelectedIndex switch { 1 => "m", 2 => "w", 3 => "d", _ => null };
            if (v != p.Sex && await Ui.Save(() => Svc.Patch("patients", p.Id, new() { ["sex"] = v }, new() { ["sex"] = p.Sex }))) p.Sex = v;
        };
        Field(0, 3, 1, "Geschlecht", sex);
        Field(1, 0, 1, "Patienten-ID (PID)", Tb("patient_no", p.PatientNo));
        var st = new ComboBox { ItemsSource = new[] { "" }.Concat(AppState.Md.Of(Cat.Station).Select(l => l.Name)).ToList(), SelectedItem = AppState.Md.L(p.StationId)?.Name ?? "", IsEnabled = ed, HorizontalAlignment = HorizontalAlignment.Stretch };
        st.SelectionChanged += async (_, _) =>
        {
            var id = AppState.Md.FindByName(Cat.Station, st.SelectedItem as string)?.Id;
            if (id != p.StationId && await Ui.Save(() => Svc.Patch("patients", p.Id, new() { ["station_id"] = id }, new() { ["station_id"] = p.StationId }))) p.StationId = id;
        };
        Field(1, 1, 1, "Station", st);
        Field(1, 2, 2, "Diagnose", Tb("diagnosis", p.Diagnosis));
        var notes = Tb("notes", p.Notes); notes.AcceptsReturn = true; notes.TextWrapping = TextWrapping.Wrap; notes.MinHeight = 44;
        Field(2, 0, 4, "Bemerkungen", notes);
        var stats = new TextBlock
        {
            Margin = new Thickness(18, 0, 16, 8), FontSize = 12, Foreground = Look.MutedBrush,
            Text = $"{apps.Count} Termin(e), davon {apps.Count(a => a.IsIntervention)} Intervention(en) · {mats.Count} Material-/Device-Position(en), davon {mats.Count(m => m.Implanted == 1)} implantiert" +
                   (p.CreatedAt != null ? $" · angelegt {Labels.Ts(p.CreatedAt, false)} von {p.CreatedBy}" : ""),
        };

        // Reiter
        var tabBar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(14, 6, 14, 0) };
        var tabHost = new Border { Margin = new Thickness(10, 0, 10, 10) };
        var tabs = new (string key, string label, Func<Control> make)[]
        {
            ("apps", $"Termine & Interventionen ({apps.Count})", () => AppsGrid(p, apps)),
            ("mats", $"Material & Devices ({mats.Count})", () => MatsGrid(mats)),
            ("cases", $"Fälle ({cases.Count})", () => CasesGrid(p, cases)),
        };
        var buttons = new List<(string key, Button b)>();
        void Select(string key)
        {
            _detailTab = key;
            foreach (var (k, b) in buttons) b.Classes.Set("selected", k == key);
            tabHost.Child = tabs.First(t => t.key == key).make();
        }
        foreach (var (k, l, _) in tabs)
        {
            var b = new Button { Content = new TextBlock { Text = l, FontWeight = FontWeight.SemiBold, FontSize = 12.5 } };
            b.Classes.Add("side");
            var key = k;
            b.Click += (_, _) => Select(key);
            buttons.Add((k, b));
            tabBar.Children.Add(b);
        }
        Select(tabs.Any(t => t.key == _detailTab) ? _detailTab : "apps");

        var body = new DockPanel();
        foreach (var c in new Control[] { form, stats, tabBar }) { DockPanel.SetDock(c, Dock.Top); body.Children.Add(c); }
        body.Children.Add(tabHost);
        _detailHost.Child = Look.Card(body, p.FullName, Icons.Account, headRight, true, sub);
    }

    Control AppsGrid(Patient p, List<Appointment> apps)
    {
        var cols = Planning.Columns(withDate: true, withWorkarea: true);
        foreach (var k in new[] { "patient", "birth" }) cols.First(c => c.Key == k).Visible = false;
        cols.First(c => c.Key == "caseno").Visible = true;
        cols.Insert(1, new SheetColumn
        {
            Key = "age", Header = "Alter", Width = 52, Kind = CellKind.ReadOnly, Align = TextAlignment.Right, HeaderTip = "Alter des Patienten am Termin-/Interventionstag",
            Get = r => DateUtil.AgeAt(DateUtil.ParseDate(((Appointment)r).BirthDate), ((Appointment)r).BirthYear, ((Appointment)r).DateValue)?.ToString(),
        });
        var g = Planning.CreateGrid("pat.apps", cols, null, null, Reload, false);
        g.SetRows(apps.OrderByDescending(a => a.Date).ThenByDescending(a => a.Time ?? ""));
        g.RowAccent = r => Planning.StationAccent((Appointment)r);
        g.RowBackground = r => ((Appointment)r).DateValue == DateUtil.Today ? Look.Today : null;
        g.EmptyText = "Keine Termine";
        var baseMenu = g.BuildContextMenu;
        g.BuildContextMenu = req =>
        {
            baseMenu?.Invoke(req);
            if (req.Row is Appointment a && Planning.CanPatients)
            {
                req.Separator();
                req.Add("Anderem Patienten zuordnen …", Icons.AccountMultiple, () => _ = Reassign(a));
                req.Add("In Tagesplanung zeigen", Icons.CalendarToday, async () => await MainWindow.Instance!.Navigate("day", a.DateValue));
            }
        };
        return g;
    }

    static Control MatsGrid(List<Material> mats)
    {
        var g = new SheetGrid { GridId = "pat.mats", RowKey = r => ((Material)r).Id, EmptyText = "Keine Materialien/Devices dokumentiert" };
        Material M(object r) => (Material)r;
        g.Columns.Add(new SheetColumn { Key = "date", Header = "Datum", Width = 84, Bold = true, Get = r => DateUtil.ParseDate(M(r).Date) is { } d ? DateUtil.De2(d) : M(r).Date, SortKey = r => M(r).Date });
        g.Columns.Add(new SheetColumn { Key = "product", Header = "Produkt / Device", Width = 190, Get = r => M(r).ProductName });
        g.Columns.Add(new SheetColumn { Key = "size", Header = "Größe", Width = 90, Get = r => M(r).SizeText });
        g.Columns.Add(new SheetColumn { Key = "cat", Header = "Kategorie", Width = 120, Get = r => M(r).Category });
        g.Columns.Add(new SheetColumn { Key = "man", Header = "Hersteller", Width = 110, Get = r => M(r).Manufacturer });
        g.Columns.Add(new SheetColumn { Key = "qty", Header = "Anz.", Width = 44, Align = TextAlignment.Right, Get = r => M(r).Quantity.ToString() });
        g.Columns.Add(new SheetColumn { Key = "usage", Header = "Verwendung", Width = 100, Get = r => Planning.LookupText(M(r).UsageStatusId), Pill = r => Planning.PillOf(M(r).UsageStatusId) });
        g.Columns.Add(new SheetColumn { Key = "impl", Header = "Impl.", Width = 48, Get = r => M(r).Implanted == 1 ? "ja" : null, Bold = true });
        g.Columns.Add(new SheetColumn { Key = "ref", Header = "REF", Width = 90, Get = r => M(r).RefNo });
        g.Columns.Add(new SheetColumn { Key = "lot", Header = "LOT", Width = 90, Get = r => M(r).LotNo });
        g.Columns.Add(new SheetColumn { Key = "udi", Header = "UDI", Width = 150, Stretch = 1, Get = r => M(r).Udi });
        g.LoadPrefs();
        g.RowBackground = r => M(r).Implanted == 1 ? Color.Parse("#EEF7EE") : null;
        g.RowOpen = r => _ = AppointmentDetail.Open(M(r).AppointmentId, "material");
        g.SetRows(mats.OrderByDescending(m => m.Date).ThenBy(m => m.SortOrder));
        return g;
    }

    Control CasesGrid(Patient p, List<Case> cases)
    {
        bool ed = Planning.CanPatients;
        Case K(object r) => (Case)r;
        Task<bool> P(Case c, string f, object? v, object? o) => Ui.Save(() => Svc.Patch("cases", c.Id, new() { [f] = v }, new() { [f] = o }));
        async Task<bool> SetDate(Case c, string f, string v, string? cur)
        {
            string? iso = null;
            if (v.Length > 0) { var d = DateUtil.ParseDate(v); if (d is null) { Toasts.Show("Ungültiges Datum.", "warn"); return false; } iso = DateUtil.Iso(d.Value); }
            return await P(c, f, iso, cur);
        }
        string? De(string? iso) => DateUtil.ParseDate(iso) is { } d ? DateUtil.De2(d) : null;
        var g = new SheetGrid { GridId = "pat.cases", RowKey = r => K(r).Id, EmptyText = "Keine Fälle erfasst", NewRowHint = "Neuer Fall – Fallnummer eintippen …" };
        g.Columns.Add(new SheetColumn { Key = "case_no", Header = "Fallnummer", Width = 120, Bold = true, Editable = _ => ed, Get = r => K(r).CaseNo, Set = (r, v) => P(K(r), "case_no", v.Length == 0 ? null : v, K(r).CaseNo) });
        g.Columns.Add(new SheetColumn { Key = "adm", Header = "Aufnahme", Width = 96, Kind = CellKind.Date, Editable = _ => ed, Get = r => De(K(r).AdmissionDate), SortKey = r => K(r).AdmissionDate, Set = (r, v) => SetDate(K(r), "admission_date", v, K(r).AdmissionDate) });
        g.Columns.Add(new SheetColumn { Key = "dis", Header = "Entlassung", Width = 96, Kind = CellKind.Date, Editable = _ => ed, Get = r => De(K(r).DischargeDate), SortKey = r => K(r).DischargeDate, Set = (r, v) => SetDate(K(r), "discharge_date", v, K(r).DischargeDate) });
        g.Columns.Add(new SheetColumn
        {
            Key = "station", Header = "Station", Width = 96, Kind = CellKind.Choice, OptionsOnly = true, Editable = _ => ed, Options = _ => Planning.Opts(Cat.Station),
            Get = r => Planning.LookupText(K(r).StationId), Pill = r => Planning.PillOf(K(r).StationId),
            Set = async (r, v) => { long? id = v.Length == 0 ? null : Planning.ResolveLookup(Cat.Station, v)?.Id; if (v.Length > 0 && id == null) { Toasts.Show("Station aus der Liste wählen.", "warn"); return false; } return await P(K(r), "station_id", id, K(r).StationId); },
        });
        g.Columns.Add(new SheetColumn { Key = "diag", Header = "Diagnose", Width = 200, Editable = _ => ed, Get = r => K(r).Diagnosis, Set = (r, v) => P(K(r), "diagnosis", v.Length == 0 ? null : v, K(r).Diagnosis) });
        g.Columns.Add(new SheetColumn { Key = "notes", Header = "Bemerkung", Width = 160, Stretch = 1, Editable = _ => ed, Get = r => K(r).Notes, Set = (r, v) => P(K(r), "notes", v.Length == 0 ? null : v, K(r).Notes) });
        g.LoadPrefs();
        if (ed)
        {
            g.NewRow = async (col, text) =>
            {
                var vals = new Dictionary<string, object?> { ["patient_id"] = p.Id };
                if (col == "case_no") vals["case_no"] = text;
                var (ok, id) = await Ui.Save(() => Svc.Insert("cases", vals));
                if (!ok) return null;
                var c = (await Ui.Load(() => Svc.GetCases(p.Id)))?.FirstOrDefault(x => x.Id == id);
                if (c != null && col != "case_no" && g.Columns.FirstOrDefault(x => x.Key == col)?.Set is { } set) await set(c, text);
                return (await Ui.Load(() => Svc.GetCases(p.Id)))?.FirstOrDefault(x => x.Id == id) ?? c;
            };
            g.DeleteRows = async rows =>
            {
                if (!await Dialogs.Confirm("Fall löschen", $"{rows.Count} Fall/Fälle löschen? Verknüpfte Termine behalten ihre Fallnummer-Zuordnung nicht.", "Löschen", true)) return;
                foreach (var r in rows) await Ui.Save(() => Svc.Delete("cases", K(r).Id));
            };
        }
        g.SetRows(cases.OrderByDescending(c => c.AdmissionDate ?? ""));
        return g;
    }

    async Task NewPatient()
    {
        var last = new TextBox(); var first = new TextBox(); var birth = new TextBox { Watermark = "TT.MM.JJJJ oder JJJJ" }; var pid = new TextBox();
        var sex = new ComboBox { ItemsSource = new[] { "", "männlich", "weiblich", "divers" }, SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), RowDefinitions = new RowDefinitions("Auto,Auto,Auto"), ColumnSpacing = 12, RowSpacing = 10 };
        void Add(Control c, int r, int col) { Grid.SetRow(c, r); Grid.SetColumn(c, col); g.Children.Add(c); }
        Add(Look.Labeled("Nachname *", last), 0, 0); Add(Look.Labeled("Vorname", first), 0, 1);
        Add(Look.Labeled("Geburtsdatum", birth), 1, 0); Add(Look.Labeled("Geschlecht", sex), 1, 1);
        Add(Look.Labeled("Patienten-ID", pid), 2, 0);
        Ui.Post(() => last.Focus());
        while (true)
        {
            var r = await Dialogs.Show("Neuer Patient", g, new[] { ("cancel", "Abbrechen", "secondary"), ("ok", "Anlegen", "primary") }, 520, Icons.AccountPlus);
            if (r != "ok") return;
            var ln = (last.Text ?? "").Trim();
            if (ln.Length == 0) { Toasts.Show("Nachname ist erforderlich.", "warn"); continue; }
            var b = (birth.Text ?? "").Trim();
            var bd = DateUtil.ParseDate(b);
            int? by = bd?.Year ?? (int.TryParse(b, out var y) && y > 1890 && y <= DateUtil.Today.Year ? y : null);
            if (b.Length > 0 && bd == null && by == null) { Toasts.Show("Geburtsdatum ungültig (TT.MM.JJJJ oder JJJJ).", "warn"); continue; }
            var np = new Patient { LastName = ln, FirstName = Text.Clean(first.Text), BirthDate = bd is { } d ? DateUtil.Iso(d) : null, BirthYear = by, PatientNo = Text.Clean(pid.Text), Sex = sex.SelectedIndex switch { 1 => "m", 2 => "w", 3 => "d", _ => null } };
            var dups = await Ui.Load(() => Svc.FindDuplicates(np.LastName, np.FirstName, np.BirthDate, np.PatientNo)) ?? new();
            if (dups.Count > 0)
            {
                var lb = new ListBox { ItemsSource = dups.Select(x => x.ToString()).ToList(), SelectedIndex = 0, MaxHeight = 240 };
                var d2 = await Dialogs.Show("Mögliche Dublette", Look.V(10, Look.T("Es existieren bereits ähnliche Patienten. Bitte prüfen, um Doppelanlagen zu vermeiden:", 13), lb),
                    new[] { ("cancel", "Zurück", "secondary"), ("open", "Vorhandenen öffnen", "secondary"), ("new", "Trotzdem neu anlegen", "primary") }, 600, Icons.AccountSearch);
                if (d2 == "open" && lb.SelectedIndex >= 0) { await ShowPatient(dups[lb.SelectedIndex].Id); return; }
                if (d2 != "new") continue;
            }
            var (ok, id) = await Ui.Save(() => Svc.CreatePatient(np, true));
            if (!ok) continue;
            Toasts.Show($"Patient {np.FullName} angelegt.", "ok");
            _search.Text = np.LastName;
            await LoadList();
            await ShowPatient(id);
            return;
        }
    }

    async Task<Patient?> PickPatient(string title, string hint, long? exclude)
    {
        var results = new List<Patient>();
        var lb = new ListBox { MaxHeight = 300, MinHeight = 160 };
        var tb = Look.SearchBox("Name, Fallnr., Patienten-ID …", async t =>
        {
            results = t.Trim().Length < 2 ? new() : (await Ui.Load(() => Svc.SearchPatients(t.Trim(), 100), true) ?? new()).Where(x => x.Id != exclude).ToList();
            lb.ItemsSource = results.Select(x => x.ToString() + $"  –  {x.AppointmentCount} Termin(e)").ToList();
            if (results.Count > 0) lb.SelectedIndex = 0;
        }, 520);
        Ui.Post(() => tb.Focus());
        var r = await Dialogs.Show(title, Look.V(10, Look.T(hint, 12.5, FontWeight.Normal, Look.MutedBrush), tb, lb), new[] { ("cancel", "Abbrechen", "secondary"), ("ok", "Auswählen", "primary") }, 600, Icons.AccountSearch);
        return r == "ok" && lb.SelectedIndex >= 0 && lb.SelectedIndex < results.Count ? results[lb.SelectedIndex] : null;
    }

    async Task Merge(Patient p)
    {
        var other = await PickPatient("Dublette zusammenführen", $"Patient, der mit „{p}“ zusammengeführt werden soll (dessen Termine, Fälle und Aufklärungen werden übernommen, der Datensatz anschließend gelöscht):", p.Id);
        if (other == null) return;
        var keepFirst = new RadioButton { Content = $"Behalten: {p}", IsChecked = true, GroupName = "keep" };
        var keepOther = new RadioButton { Content = $"Behalten: {other}", GroupName = "keep" };
        var reason = new TextBox { Watermark = "Begründung (Pflichtfeld, wird protokolliert)", AcceptsReturn = true, MinHeight = 60, TextWrapping = TextWrapping.Wrap };
        var r = await Dialogs.Show("Zusammenführung bestätigen", Look.V(10, keepFirst, keepOther, reason), new[] { ("cancel", "Abbrechen", "secondary"), ("ok", "Zusammenführen", "danger") }, 600, Icons.Merge);
        if (r != "ok") return;
        if (string.IsNullOrWhiteSpace(reason.Text)) { Toasts.Show("Begründung erforderlich.", "warn"); return; }
        var (keep, remove) = keepFirst.IsChecked == true ? (p, other) : (other, p);
        var why = reason.Text!.Trim();
        if (await Ui.Save(() => Svc.MergePatients(keep.Id, remove.Id, why)))
        {
            Toasts.Show("Patienten zusammengeführt.", "ok");
            await LoadList();
            await ShowPatient(keep.Id);
        }
    }

    async Task Reassign(Appointment a)
    {
        var target = await PickPatient("Termin neu zuordnen", $"Termin {DateUtil.De2(a.DateValue)} {a.Time} „{a.Label}“ einem anderen Patienten zuordnen:", a.PatientId);
        if (target == null) return;
        var reason = await Dialogs.Prompt("Begründung der Neuzuordnung", "Begründung (wird im Änderungsprotokoll festgehalten):", null, "Neu zuordnen", true);
        if (string.IsNullOrWhiteSpace(reason)) { if (reason != null) Toasts.Show("Begründung erforderlich.", "warn"); return; }
        if (await Ui.Save(() => Svc.SetPatientLink(a.Id, target.Id, reason.Trim()))) Toasts.Show($"Termin wurde {target.FullName} zugeordnet.", "ok");
    }

    async Task DeletePatient(Patient p)
    {
        if (p.AppointmentCount > 0) { await Dialogs.Message("Löschen nicht möglich", $"„{p.FullName}“ hat {p.AppointmentCount} Termin(e). Bitte Termine zuerst neu zuordnen oder Dublette zusammenführen.", Icons.Alert); return; }
        if (!await Dialogs.Confirm("Patient löschen", $"Patient „{p}“ löschen? Der Vorgang wird protokolliert.", "Löschen", true)) return;
        if (await Ui.Save(() => Svc.Delete("patients", p.Id))) { if (_selected == p.Id) { _selected = null; ShowEmpty(); } await LoadList(); }
    }

    async Task NewAppointment(Patient p)
    {
        var d = await Dialogs.PickDate("Neuer Termin für " + p.FullName, DateUtil.Today, "Termin wird angelegt und in der Detailansicht geöffnet.");
        if (d == null) return;
        var (ok, id) = await Ui.Save(() => Svc.CreateAppointment(new Appointment { Date = DateUtil.Iso(d.Value), PatientId = p.Id, StationId = p.StationId, DurationPlanned = int.TryParse(AppState.Md.Setting("default_duration", "30"), out var dd) ? dd : null }));
        if (!ok) return;
        await AppointmentDetail.Open(id);
    }

    async Task Print(Patient p, List<Appointment> apps, List<Material> mats)
    {
        var appsGrid = (SheetGrid)AppsGrid(p, apps);
        var matsGrid = (SheetGrid)MatsGrid(mats);
        var title = $"Patientenübersicht {p.FullName}";
        var sub = $"geb. {p.BirthDisplay}" + (p.PatientNo != null ? $" · PID {p.PatientNo}" : "");
        await Exporter.PrintWith(title, path => NEOS.Core.Export.PdfSections.Write(path, new List<(string?, NEOS.Core.Export.Sheet)>
        {
            ("Termine & Interventionen", Exporter.SheetOf(appsGrid, "Termine", null, false)),
            ("Material & Devices", Exporter.SheetOf(matsGrid, "Material", null, false)),
        }, Exporter.Meta(title, sub)));
    }

    public override void OnNew() => _ = NewPatient();
    public override void FocusSearch() { _search.Focus(); _search.SelectAll(); }
    public override void OnPrint() { if (_p != null && _detailHost.Child != null) _ = ShowAndPrint(); }
    async Task ShowAndPrint()
    {
        if (_p == null) return;
        var apps = await Ui.Load(() => Svc.GetPatientAppointments(_p.Id)) ?? new();
        var mats = await Ui.Load(() => Svc.GetPatientMaterials(_p.Id)) ?? new();
        await Print(_p, apps, mats);
    }
}
