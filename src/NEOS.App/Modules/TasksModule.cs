using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using NEOS.App.Shell;
using NEOS.App.UI;
using NEOS.Core.Models;
using NEOS.Core.Util;

namespace NEOS.App.Modules;

/// <summary>
/// Modul Aufgaben (Pflichtenheft 17): direkte Anlage/Bearbeitung wie in Excel, Mehrfachzuständigkeit, farbige Priorität/Status,
/// überfällige Aufgaben, Filter (Zuständigkeit, Priorität, Status, Frist), Stichwortsuche, erledigte/archivierte Aufgaben,
/// wiederkehrende Aufgaben (stabile Serien-/Vorkommens-ID), Wiedervorlage, Hinweise auf fällige Aufgaben, Druck und Export.
/// </summary>
public sealed class TasksModule : ModuleView
{
    public override string Key => "tasks";
    public override string Title => "Aufgaben";

    static MasterData Md => AppState.Md;
    static bool CanEdit => AppState.Can(Perm.TasksEdit);
    static TaskItem T(object r) => (TaskItem)r;

    public static readonly (string key, string label)[] Recurrences =
    {
        ("none", "keine"), ("daily", "täglich"), ("weekly", "wöchentlich"), ("biweekly", "14-tägig"),
        ("monthly", "monatlich"), ("quarterly", "quartalsweise"), ("yearly", "jährlich"),
    };
    static readonly (long id, string label)[] DueFilters =
    {
        (1, "Überfällig"), (2, "Heute fällig"), (3, "Diese Woche"), (4, "Nächste 30 Tage"), (5, "Ohne Frist"), (6, "Wiedervorlage fällig"),
    };

    SheetGrid _grid = null!;
    TextBox _search = null!;
    FilterCombo _staff = null!, _prio = null!, _status = null!, _due = null!;
    CheckBox _showDone = null!, _showArchived = null!;
    StackPanel _summary = null!;
    List<TaskItem> _all = new();

    public static bool IsDone(TaskItem t) => Md.L(t.StatusId)?.Has(LookupFlags.Done) == true;
    public static bool IsOverdue(TaskItem t) => !IsDone(t) && DateUtil.ParseDate(t.DueDate) is { } d && d < DateUtil.Today;
    public static bool FollowupDue(TaskItem t) => !IsDone(t) && DateUtil.ParseDate(t.FollowupDate) is { } d && d <= DateUtil.Today;
    static IEnumerable<long> Assignees(TaskItem t) => (t.AssigneeIds ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(x => long.TryParse(x, out var v) ? v : 0).Where(v => v > 0);
    static string AssigneeText(TaskItem t) => string.Join(", ", Assignees(t).Select(id => Md.S(id)?.Display ?? "?"));
    static string RecText(string? r) => Recurrences.FirstOrDefault(x => x.key == (r ?? "none")).label ?? "keine";

    static Task<bool> Patch(TaskItem t, string field, object? value, object? original) =>
        Ui.Save(() => AppState.Svc.Patch("tasks", t.Id, new() { [field] = value }, new() { [field] = original }));

    static async Task<bool> SetDate(TaskItem t, string field, string v, string? cur)
    {
        string? iso = null;
        if (v.Length > 0)
        {
            var d = DateUtil.ParseDate(v);
            if (d is null) { Toasts.Show("Ungültiges Datum (TT.MM.JJJJ, z. B. 15.3. oder +7).", "warn"); return false; }
            iso = DateUtil.Iso(d.Value);
        }
        return iso == cur || await Patch(t, field, iso, cur);
    }

    static async Task<bool> SetLookup(TaskItem t, string field, string cat, string text, long? cur)
    {
        long? id = null;
        if (text.Length > 0)
        {
            var l = Planning.ResolveLookup(cat, text);
            if (l == null) { Toasts.Show($"„{text}“ ist kein gültiger Eintrag. Bitte aus der Liste wählen (Alt+↓).", "warn"); return false; }
            id = l.Id;
        }
        if (id == cur) return true;
        // Status „erledigt“ über die Fachfunktion setzen (Erledigungsdatum, Folgeaufgabe bei Wiederholung)
        if (field == "status_id" && id is { } sid && Md.L(sid)?.Has(LookupFlags.Done) == true) return await Complete(t);
        var ok = await Patch(t, field, id, cur);
        if (ok && field == "status_id" && t.DoneDate != null) await Patch(t, "done_date", null, t.DoneDate);
        return ok;
    }

    static async Task<bool> Complete(TaskItem t)
    {
        var (ok, next) = await Ui.Save(() => AppState.Svc.CompleteTask(t.Id));
        if (ok) Toasts.Show(next != null ? "Aufgabe erledigt – Folgeaufgabe der Serie angelegt." : "Aufgabe erledigt.", "ok");
        return ok;
    }

    static List<SheetColumn> Columns()
    {
        bool Ed(object r) => CanEdit && !T(r).Archived;
        return new List<SheetColumn>
        {
            new()
            {
                Key = "done", Header = "", Width = 34, MinWidth = 34, Kind = CellKind.Action, CanHide = false, Sortable = false, HeaderTip = "Erledigt",
                ActionIcon = Icons.CheckCircle,
                Icon = r => IsDone(T(r)) ? Icons.CheckCircle : Icons.Circle,
                IconColor = r => IsDone(T(r)) ? Look.Ok : Color.Parse("#9AA6B8"),
                Click = async (r, _) =>
                {
                    if (!Ed(r)) return;
                    if (IsDone(T(r)))
                    {
                        var open = Md.Of(Cat.TaskStatus).FirstOrDefault(l => !l.Has(LookupFlags.Done));
                        if (open != null) await SetLookup(T(r), "status_id", Cat.TaskStatus, open.Display, T(r).StatusId);
                    }
                    else await Complete(T(r));
                },
            },
            new()
            {
                Key = "title", Header = "Aufgabe", Width = 220, Bold = true, CanHide = false, Editable = Ed, Get = r => T(r).Title,
                Foreground = r => IsOverdue(T(r)) ? Look.Danger : null,
                Icon = r => T(r).Recurrence is { } x && x != "none" ? Icons.Refresh : null,
                Tooltip = r => T(r).Recurrence is { } x && x != "none" ? $"Wiederkehrende Aufgabe ({RecText(x)})" : null,
                Set = async (r, v) =>
                {
                    if (v.Length == 0) { Toasts.Show("Die Aufgabenbezeichnung darf nicht leer sein.", "warn"); return false; }
                    return v == T(r).Title || await Patch(T(r), "title", v, T(r).Title);
                },
            },
            new() { Key = "description", Header = "Beschreibung", Width = 220, Stretch = 1, Editable = Ed, Get = r => T(r).Description, Set = (r, v) => Patch(T(r), "description", v.Length == 0 ? null : v, T(r).Description) },
            new()
            {
                Key = "assignees", Header = "Verantwortlich", Width = 150, Kind = CellKind.Multi, Separators = ",;+", Editable = Ed,
                Get = r => AssigneeText(T(r)), Options = _ => Planning.StaffOpts(),
                Tooltip = r => string.Join("\n", Assignees(T(r)).Select(id => Md.S(id)?.FullName ?? "?")),
                Set = async (r, v) =>
                {
                    var ids = new List<long>();
                    foreach (var part in v.Split(new[] { ',', ';', '+' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        var s = Md.FindStaff(part);
                        if (s == null) { Toasts.Show($"Unbekannter Mitarbeiter „{part}“.", "warn"); return false; }
                        ids.Add(s.Id);
                    }
                    return await Ui.Save(() => AppState.Svc.SetTaskAssignees(T(r).Id, ids));
                },
            },
            new()
            {
                Key = "priority", Header = "Priorität", Width = 92, Kind = CellKind.Choice, OptionsOnly = true, Editable = Ed, Align = TextAlignment.Center,
                Get = r => Planning.LookupText(T(r).PriorityId), Pill = r => Planning.PillOf(T(r).PriorityId), Options = _ => Planning.Opts(Cat.Priority),
                SortKey = r => Md.L(T(r).PriorityId)?.SortOrder ?? 99,
                Set = (r, v) => SetLookup(T(r), "priority_id", Cat.Priority, v, T(r).PriorityId),
            },
            new() { Key = "created", Header = "Erstellt", Width = 78, Get = r => DateUtil.ParseDate(T(r).CreatedDate) is { } d ? DateUtil.DeShort(d) : null, SortKey = r => T(r).CreatedDate, Visible = false },
            new()
            {
                Key = "due", Header = "Frist", Width = 84, Kind = CellKind.Date, Editable = Ed,
                Get = r => DateUtil.ParseDate(T(r).DueDate) is { } d ? DateUtil.DeShort(d) : null, SortKey = r => T(r).DueDate ?? "9999",
                Foreground = r => IsOverdue(T(r)) ? Look.Danger : null,
                Icon = r => IsOverdue(T(r)) ? Icons.AlertCircle : null, IconColor = _ => Look.Danger,
                Tooltip = r => IsOverdue(T(r)) && DateUtil.ParseDate(T(r).DueDate) is { } d ? $"Überfällig seit {DateUtil.Today.DayNumber - d.DayNumber} Tag(en)" : null,
                Set = (r, v) => SetDate(T(r), "due_date", v, T(r).DueDate),
            },
            new()
            {
                Key = "status", Header = "Status", Width = 104, Kind = CellKind.Choice, OptionsOnly = true, Editable = Ed, Align = TextAlignment.Center,
                Get = r => Planning.LookupText(T(r).StatusId), Pill = r => Planning.PillOf(T(r).StatusId), Options = _ => Planning.Opts(Cat.TaskStatus),
                SortKey = r => Md.L(T(r).StatusId)?.SortOrder ?? 99,
                Set = (r, v) => SetLookup(T(r), "status_id", Cat.TaskStatus, v, T(r).StatusId),
            },
            new()
            {
                Key = "followup", Header = "Wiedervorlage", Width = 112, Kind = CellKind.Date, Editable = Ed,
                Get = r => DateUtil.ParseDate(T(r).FollowupDate) is { } d ? DateUtil.DeShort(d) : null, SortKey = r => T(r).FollowupDate ?? "9999",
                Icon = r => FollowupDue(T(r)) ? Icons.BellOutline : null, IconColor = _ => Color.Parse("#B86E00"),
                Set = (r, v) => SetDate(T(r), "followup_date", v, T(r).FollowupDate),
            },
            new()
            {
                Key = "recurrence", Header = "Wiederholung", Width = 104, Kind = CellKind.Choice, OptionsOnly = true, Editable = Ed,
                Get = r => RecText(T(r).Recurrence), Options = _ => Recurrences.Select(x => x.label).ToList(),
                Set = async (r, v) =>
                {
                    var key = Recurrences.FirstOrDefault(x => string.Equals(x.label, v, StringComparison.OrdinalIgnoreCase)).key ?? (v.Length == 0 ? "none" : null);
                    if (key == null) { Toasts.Show("Bitte Wiederholung aus der Liste wählen.", "warn"); return false; }
                    var val = key == "none" ? null : key;
                    if (val == T(r).Recurrence) return true;
                    var ok = await Patch(T(r), "recurrence", val, T(r).Recurrence);
                    if (ok && val != null && T(r).SeriesId == null) await Patch(T(r), "series_id", T(r).Id, null);
                    return ok;
                },
            },
            new() { Key = "notes", Header = "Bemerkungen", Width = 170, Stretch = 1, Editable = Ed, Get = r => T(r).Notes, Set = (r, v) => Patch(T(r), "notes", v.Length == 0 ? null : v, T(r).Notes) },
            new() { Key = "donedate", Header = "Erledigt am", Width = 86, Get = r => DateUtil.ParseDate(T(r).DoneDate) is { } d ? DateUtil.DeShort(d) : null, SortKey = r => T(r).DoneDate ?? "" },
            new() { Key = "more", Header = "", Width = 30, MinWidth = 30, Kind = CellKind.Action, ActionIcon = Icons.DotsHorizontal, CanHide = false, Sortable = false },
        };
    }

    protected override void Build()
    {
        _search = new TextBox { Watermark = "Stichwortsuche in Aufgaben …", Width = 300, VerticalAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(_search, "Durchsucht Aufgabe, Beschreibung, Bemerkungen und Verantwortliche");
        _search.TextChanged += (_, _) => Apply();
        _staff = new FilterCombo("Zuständigkeit", () => Md.Staff.Where(s => s.Active).OrderBy(s => s.Name).Select(s => (s.Id, s.Display)).ToList());
        _prio = new FilterCombo("Priorität", () => Md.Of(Cat.Priority).Select(l => (l.Id, l.Display)).ToList(), minWidth: 100);
        _status = new FilterCombo("Status", () => Md.Of(Cat.TaskStatus).Select(l => (l.Id, l.Display)).ToList(), minWidth: 110);
        _due = new FilterCombo("Frist", () => DueFilters.ToList(), minWidth: 120);
        foreach (var f in new[] { _staff, _prio, _status, _due }) f.Changed += Apply;
        _showDone = new CheckBox { Content = "Erledigte anzeigen", IsChecked = Prefs.Get("tasks.done") == "1", VerticalAlignment = VerticalAlignment.Center };
        _showDone.IsCheckedChanged += (_, _) => { Prefs.Set("tasks.done", _showDone.IsChecked == true ? "1" : "0"); Apply(); };
        _showArchived = new CheckBox { Content = "Archiv", IsChecked = false, VerticalAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(_showArchived, "Archivierte (abgeschlossene) Aufgaben einblenden");
        _showArchived.IsCheckedChanged += (_, _) => _ = Reload();
        var filterBar = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
        foreach (Control c in new Control[] { _search, _staff, _prio, _status, _due, _showDone, _showArchived }) { c.Margin = new Thickness(0, 0, 10, 4); filterBar.Children.Add(c); }
        var reset = Look.Btn("Filter zurücksetzen", Icons.FilterRemove, "ghost", () =>
        {
            _search.Text = ""; _staff.Set(null); _prio.Set(null); _status.Set(null); _due.Set(null); Apply();
        });
        filterBar.Children.Add(reset);

        _grid = new SheetGrid { ShrinkToFit = true, ShrinkLimit = 0.85, GridId = "tasks.main", RowKey = r => T(r).Id, EmptyText = "Keine Aufgaben für die gewählten Filter", NewRowHint = "Neue Aufgabe – hier direkt eintippen …" };
        _grid.Columns.AddRange(Columns());
        _grid.LoadPrefs();
        _grid.RowMuted = r => IsDone(T(r)) || T(r).Archived;
        _grid.RowAccent = r => Planning.Hex(Md.L(T(r).PriorityId)?.Color);
        _grid.RowBackground = r => IsOverdue(T(r)) ? Color.Parse("#FFF4F4") : FollowupDue(T(r)) ? Color.Parse("#FFF9EC") : null;
        _grid.RowOpen = r => _ = Details(T(r));
        _grid.BuildContextMenu = Menu;
        foreach (var c in _grid.Columns.Where(c => c.Key == "more")) c.Click = (r, ctl) => _ = Details(T(r));
        if (CanEdit)
        {
            _grid.DeleteRows = DeleteRows;
            _grid.DeleteRowsLabel = "Aufgabe(n) löschen …";
            _grid.NewRow = async (colKey, text) =>
            {
                var t = new TaskItem { Title = colKey == "title" ? text : "Neue Aufgabe" };
                if (_staff.Value is { } sid) t.AssigneeIds = sid.ToString();
                var (ok, nid) = await Ui.Save(() => AppState.Svc.CreateTask(t));
                if (!ok) return null;
                var created = (await Ui.Load(() => AppState.Svc.GetTasks(false)))?.FirstOrDefault(x => x.Id == nid);
                if (created == null) return null;
                if (colKey != "title" && _grid.Columns.FirstOrDefault(c => c.Key == colKey) is { Set: { } set } col)
                {
                    if (!await set(created, text)) Toasts.Show($"Aufgabe angelegt, Eingabe im Feld „{col.Header}“ jedoch nicht übernommen.", "warn");
                    created = (await Ui.Load(() => AppState.Svc.GetTasks(false)))?.FirstOrDefault(x => x.Id == nid) ?? created;
                }
                return created;
            };
        }
        _summary = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        var newBtn = Look.Btn("Neue Aufgabe", Icons.Plus, "header", () => _grid.FocusNewRow("title"));
        newBtn.IsVisible = CanEdit;
        var archive = Look.IconBtn(Icons.Archive, "Erledigte Aufgaben archivieren", async () =>
        {
            if (!await Dialogs.Confirm("Archivieren", "Alle erledigten Aufgaben archivieren? Archivierte Aufgaben bleiben über „Archiv“ einsehbar.", "Archivieren")) return;
            var (ok, n) = await Ui.Save(() => AppState.Svc.ArchiveDoneTasks());
            if (ok) Toasts.Show($"{n} Aufgabe(n) archiviert.", "ok");
        }, "onblue");
        archive.IsVisible = CanEdit;
        var card = Look.Card(_grid, "Aufgaben", Icons.CheckboxMarkedOutline,
            Look.H(8, archive, Look.IconBtn(Icons.Printer, "Drucken", OnPrint, "onblue"), Look.IconBtn(Icons.FileExcel, "Als Excel exportieren", () => _ = Exporter.ExportGrid(_grid, "Aufgaben", "Aufgaben", false), "onblue"), newBtn), true, _summary);
        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), Margin = new Thickness(18, 14, 18, 14) };
        layout.Children.Add(filterBar);
        Grid.SetRow(card, 1); layout.Children.Add(card);
        Content = layout;
    }

    public override async Task Reload()
    {
        var arch = _showArchived.IsChecked == true;
        var data = await Ui.Load(() => AppState.Svc.GetTasks(arch));
        if (data == null) return;
        _all = data;
        Apply();
    }

    public override void OnMasterDataChanged()
    {
        if (IsBuilt) { _staff.Refresh(); _prio.Refresh(); _status.Refresh(); }
        base.OnMasterDataChanged();
    }

    protected override bool Affects(IReadOnlyList<ChangeInfo> changes) => changes.Any(c => c.Entity is "tasks" or "task_assignees" or "staff" or "lookups" or "restore");

    void Apply()
    {
        if (!IsBuilt) return;
        var q = (_search.Text ?? "").Trim();
        var today = DateUtil.Today;
        var week = (from: today.AddDays(-(((int)today.DayOfWeek + 6) % 7)), to: today.AddDays(6 - (((int)today.DayOfWeek + 6) % 7)));
        bool Match(TaskItem t)
        {
            if (_showDone.IsChecked != true && IsDone(t) && !t.Archived) return false;
            if (_staff.Value is { } s && !Assignees(t).Contains(s)) return false;
            if (_prio.Value is { } p && t.PriorityId != p) return false;
            if (_status.Value is { } st && t.StatusId != st) return false;
            var due = DateUtil.ParseDate(t.DueDate);
            switch (_due.Value)
            {
                case 1 when !IsOverdue(t): return false;
                case 2 when due != today || IsDone(t): return false;
                case 3 when due is null || due < week.from || due > week.to: return false;
                case 4 when due is null || due < today || due > today.AddDays(30): return false;
                case 5 when due != null: return false;
                case 6 when !FollowupDue(t): return false;
            }
            if (q.Length > 0)
            {
                var hay = $"{t.Title} {t.Description} {t.Notes} {AssigneeText(t)} {Planning.LookupText(t.StatusId)} {Planning.LookupText(t.PriorityId)}";
                if (!q.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(w => hay.Contains(w, StringComparison.CurrentCultureIgnoreCase))) return false;
            }
            return true;
        }
        var rows = _all.Where(Match)
            .OrderBy(t => IsDone(t) ? 1 : 0).ThenBy(t => IsOverdue(t) ? 0 : 1).ThenBy(t => t.DueDate ?? "9999").ThenBy(t => Md.L(t.PriorityId)?.SortOrder ?? 99).ThenBy(t => t.Id).ToList();
        _grid.SetRows(rows);
        _summary.Children.Clear();
        var open = _all.Where(t => !IsDone(t) && !t.Archived).ToList();
        _summary.Children.Add(Look.Pill($"Offen: {open.Count}", "#E3ECFA", "#1F4E99"));
        var over = open.Count(IsOverdue);
        if (over > 0) _summary.Children.Add(Look.Pill($"Überfällig: {over}", "#FDE2E2", "#B3261E"));
        var todayCount = open.Count(t => t.DueDate == DateUtil.Iso(today));
        if (todayCount > 0) _summary.Children.Add(Look.Pill($"Heute fällig: {todayCount}", "#FFF1D6", "#8A5300"));
        var fu = open.Count(FollowupDue);
        if (fu > 0) _summary.Children.Add(Look.Pill($"Wiedervorlage: {fu}", "#FFF1D6", "#8A5300"));
    }

    void Menu(SheetGrid.ContextMenuRequest req)
    {
        if (req.Row is not TaskItem t) return;
        var sel = req.SelectedRows.OfType<TaskItem>().ToList();
        if (sel.Count == 0) sel.Add(t);
        if (CanEdit && !t.Archived)
        {
            req.Add(sel.Count > 1 ? $"{sel.Count} Aufgaben erledigt" : "Als erledigt markieren", Icons.CheckCircle, async () => { foreach (var x in sel.Where(x => !IsDone(x))) await Complete(x); });
            var st = req.Sub("Status setzen", Icons.Flag);
            st.ItemsSource = Md.Of(Cat.TaskStatus).Select(l =>
            {
                var mi = new MenuItem { Header = l.Name, Icon = Look.Dot(l.Color) };
                mi.Click += async (_, _) => { foreach (var x in sel) await SetLookup(x, "status_id", Cat.TaskStatus, l.Display, x.StatusId); };
                return mi;
            }).ToList();
            var pr = req.Sub("Priorität setzen", Icons.AlertCircle);
            pr.ItemsSource = Md.Of(Cat.Priority).Select(l =>
            {
                var mi = new MenuItem { Header = l.Name, Icon = Look.Dot(l.Color) };
                mi.Click += async (_, _) => { foreach (var x in sel) await SetLookup(x, "priority_id", Cat.Priority, l.Display, x.PriorityId); };
                return mi;
            }).ToList();
            req.Add("Wiedervorlage in 7 Tagen", Icons.BellOutline, async () => { foreach (var x in sel) await Patch(x, "followup_date", DateUtil.Iso(DateUtil.Today.AddDays(7)), x.FollowupDate); });
            req.Separator();
        }
        if (CanEdit && t.Archived)
            req.Add("Aus dem Archiv zurückholen", Icons.Archive, async () => { foreach (var x in sel) await Patch(x, "archived", 0L, 1L); });
        req.Add("Änderungsverlauf …", Icons.History, () => _ = Planning.ShowHistory("tasks", t.Id, $"Aufgabe „{t.Title}“"));
    }

    static async Task DeleteRows(IReadOnlyList<object> rows)
    {
        var list = rows.OfType<TaskItem>().ToList();
        if (list.Count == 0) return;
        var txt = list.Count == 1 ? $"Aufgabe „{list[0].Title}“ löschen?" : $"{list.Count} Aufgaben löschen?";
        if (!await Dialogs.Confirm("Aufgabe löschen", txt + "\n\nDer Vorgang wird im Änderungsprotokoll festgehalten.", "Löschen", true)) return;
        int n = 0;
        foreach (var t in list) if (await Ui.Save(() => AppState.Svc.Delete("tasks", t.Id))) n++;
        if (n > 0) Toasts.Show($"{n} Aufgabe(n) gelöscht.", "ok");
    }

    /// <summary>Formularansicht einer Aufgabe (alle Felder, inkl. mehrzeiliger Beschreibung).</summary>
    static async Task Details(TaskItem t)
    {
        var cols = Columns().Where(x => x.Kind != CellKind.Action).ToList();
        var panel = new Grid { ColumnDefinitions = new ColumnDefinitions("140,*"), RowSpacing = 8, ColumnSpacing = 10 };
        int row = 0;
        foreach (var col in cols)
        {
            panel.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var lbl = new TextBlock { Text = col.Header, Foreground = Look.MutedBrush, FontWeight = FontWeight.SemiBold, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetRow(lbl, row); panel.Children.Add(lbl);
            Control input;
            var editable = col.IsEditable(t);
            if (col.Kind == CellKind.Choice && col.OptionsOnly)
            {
                var opts = new[] { "" }.Concat(col.Options?.Invoke(t) ?? Array.Empty<string>()).ToList();
                var cb = new ComboBox { ItemsSource = opts, SelectedItem = col.Get(t) ?? "", IsEnabled = editable, HorizontalAlignment = HorizontalAlignment.Stretch };
                var colRef = col;
                cb.SelectionChanged += async (_, _) => { if (cb.SelectedItem is string s && s != (colRef.Get(t) ?? "") && colRef.Set != null) await colRef.Set(t, s); };
                input = cb;
            }
            else
            {
                var multi = col.Key is "description" or "notes";
                var tb = new TextBox { Text = col.Get(t) ?? "", IsReadOnly = !editable, AcceptsReturn = multi, TextWrapping = TextWrapping.Wrap, MinHeight = multi ? 70 : 0 };
                if (col.Kind == CellKind.Multi && col.Key == "assignees") tb.Watermark = "Kürzel oder Namen, durch Komma getrennt";
                var colRef = col;
                tb.LostFocus += async (_, _) => { var v = (tb.Text ?? "").Trim(); if (v != (colRef.Get(t) ?? "") && colRef.Set != null) await colRef.Set(t, v); };
                input = tb;
            }
            Grid.SetRow(input, row); Grid.SetColumn(input, 1); panel.Children.Add(input);
            row++;
        }
        await Dialogs.Show("Aufgabe – " + t.Title, new ScrollViewer { Content = panel, MaxHeight = 620 }, new[] { ("ok", "Schließen", "primary") }, 640, Icons.CheckboxMarkedOutline);
    }

    /// <summary>Hinweis auf überfällige bzw. heute fällige Aufgaben und Wiedervorlagen (nach der Anmeldung; keine Benachrichtigung nach Programmende).</summary>
    public static async Task NotifyDue()
    {
        if (!AppState.Can(Perm.View)) return;
        var list = await Task.Run(() => { try { return AppState.Svc.GetTasks(false); } catch { return new List<TaskItem>(); } });
        var me = AppState.Md.Staff.FirstOrDefault(s => s.Id == AppState.Session.StaffId);
        var mine = list.Where(t => !IsDone(t) && (me == null || Assignees(t).Contains(me.Id) || !Assignees(t).Any())).ToList();
        var over = mine.Count(IsOverdue);
        var today = mine.Count(t => t.DueDate == DateUtil.Iso(DateUtil.Today));
        var fu = mine.Count(FollowupDue);
        if (over + today + fu == 0) return;
        var parts = new List<string>();
        if (over > 0) parts.Add($"{over} überfällig");
        if (today > 0) parts.Add($"{today} heute fällig");
        if (fu > 0) parts.Add($"{fu} zur Wiedervorlage");
        Toasts.Show("Aufgaben: " + string.Join(", ", parts) + (me != null ? " (Ihnen zugeordnet oder ohne Zuständigkeit)" : ""), over > 0 ? "warn" : "info");
    }

    public override void OnNew() => _grid.FocusNewRow("title");
    public override void FocusSearch() => _search.Focus();
    public override void OnPrint() => _ = Exporter.PrintGrid(_grid, "Aufgaben");
}
