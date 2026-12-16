using System.Globalization;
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

/// <summary>
/// Modul Einstellungen (Pflichtenheft 19): 17 Unterbereiche. Stammdaten sind vollständig hier integriert (keine eigenen Module
/// Personal/Räume). Gemeinsame Einstellungen werden an alle Clients synchronisiert; gerätespezifische (Port, Name, Datenpfad) bleiben lokal.
/// </summary>
public sealed partial class SettingsModule : ModuleView
{
    public override string Key => "settings";
    public override string Title => "Einstellungen";

    static INeosService Svc => AppState.Svc;
    static MasterData Md => AppState.Md;
    static bool Admin => AppState.Can(Perm.Admin);
    static bool CanMd => AppState.Can(Perm.MasterData);

    record Section(string Key, string Title, string Icon, Func<bool> Allowed, Func<Control> Build);

    readonly List<Section> _sections = new();
    readonly Dictionary<string, Border> _navItems = new();
    Border _body = null!;
    string _current = "general";
    TextBlock _headTitle = null!;

    public SettingsModule()
    {
        _sections.AddRange(new[]
        {
            new Section("general", "Allgemeine Einstellungen", Icons.Tune, () => true, BuildGeneral),
            new Section("users", "Benutzer und Berechtigungen", Icons.AccountKey, () => Admin, BuildUsers),
            new Section("masterdata", "Stammdaten", Icons.FormatListBulleted, () => true, BuildMasterData),
            new Section("workareas", "Arbeitsbereiche", Icons.HospitalBuilding, () => true, BuildWorkareas),
            new Section("tables", "Tabellen und Spalten", Icons.Table, () => true, BuildTables),
            new Section("fields", "Interventionsdatenfelder", Icons.FormTextbox, () => true, BuildFields),
            new Section("material", "Material- und Device-Stammdaten", Icons.PackageVariant, () => true, BuildMaterial),
            new Section("weekplan", "Wochenplanvorlagen", Icons.CalendarWeek, () => true, BuildTemplates),
            new Section("duties", "Dienstplanung", Icons.AccountClock, () => true, BuildDutyTypes),
            new Section("peer", "Datenbank und Peer-Synchronisation", Icons.LanConnect, () => true, BuildPeer),
            new Section("backup", "Datensicherung und Wiederherstellung", Icons.BackupRestore, () => AppState.Can(Perm.Backup) || Admin, BuildBackup),
            new Section("print", "Druck und Export", Icons.Printer, () => true, BuildPrint),
            new Section("audit", "Änderungsprotokoll", Icons.History, () => AppState.Can(Perm.AuditView) || Admin, BuildAudit),
            new Section("system", "Systeminformationen und Fehlerdiagnose", Icons.Monitor, () => true, BuildSystem),
            new Section("conflicts", "Konfliktübersicht und Datenqualität", Icons.AlertOctagon, () => true, BuildConflicts),
            new Section("import", "Datenimport und Migration", Icons.TrayArrowDown, () => Admin, BuildImport),
            new Section("release", "Aktualisierungen und Freigabeinformationen", Icons.ShieldCheckOutline, () => true, BuildRelease),
        });
    }

    protected override void Build()
    {
        var nav = new StackPanel { Spacing = 2, Margin = new Thickness(8) };
        foreach (var s in _sections)
        {
            var item = new Border
            {
                CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 8), Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand),
                Child = Look.H(10, Look.Icon(s.Icon, 17, Look.BlueBrush), new TextBlock { Text = s.Title, FontSize = 13, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 210 }),
                Background = Brushes.Transparent,
            };
            var key = s.Key;
            item.PointerPressed += (_, _) => OpenSection(key);
            if (!s.Allowed()) { item.Opacity = 0.45; ToolTip.SetTip(item, "Für diesen Bereich fehlt die Berechtigung (Ansicht eingeschränkt)."); }
            _navItems[s.Key] = item;
            nav.Children.Add(item);
        }
        var navCard = new Border
        {
            Background = Brushes.White, CornerRadius = new CornerRadius(12), BorderBrush = Look.LineBrush, BorderThickness = new Thickness(1),
            Child = new ScrollViewer { Content = nav }, Width = 290, Margin = new Thickness(0, 0, 14, 0),
        };
        _headTitle = new TextBlock { FontSize = 18, FontWeight = FontWeight.Bold, Foreground = Look.NavyBrush, Margin = new Thickness(0, 0, 0, 10) };
        _body = new Border();
        var right = new DockPanel();
        DockPanel.SetDock(_headTitle, Dock.Top); right.Children.Add(_headTitle);
        right.Children.Add(_body);
        var root = new DockPanel { Margin = new Thickness(18, 14, 18, 14) };
        DockPanel.SetDock(navCard, Dock.Left); root.Children.Add(navCard);
        root.Children.Add(right);
        Content = root;
    }

    public void OpenSection(string key)
    {
        if (!IsBuilt) { _current = key; return; }
        var s = _sections.FirstOrDefault(x => x.Key == key) ?? _sections[0];
        _current = s.Key;
        foreach (var (k, b) in _navItems)
        {
            b.Background = k == s.Key ? Look.B(Look.BlueLight) : Brushes.Transparent;
            if (b.Child is StackPanel sp && sp.Children.LastOrDefault() is TextBlock tb) tb.FontWeight = k == s.Key ? FontWeight.SemiBold : FontWeight.Normal;
        }
        _headTitle.Text = s.Title;
        try { _body.Child = s.Build(); }
        catch (Exception ex) { ErrorLog.Write("Einstellungen " + s.Key, ex); _body.Child = Info("Bereich konnte nicht geladen werden: " + Ui.Msg(ex), true); }
        Anim.FadeIn(_body);
    }

    public override Task Reload()
    {
        OpenSection(_current);
        return Task.CompletedTask;
    }

    protected override bool Affects(IReadOnlyList<ChangeInfo> changes) =>
        _current is "conflicts" or "users" or "peer" && changes.Count > 0;

    public override void OnMasterDataChanged()
    {
        // Stammdaten-Tabellen aktualisieren sich selbst über Reload des Bereichs, Eingabe läuft nicht über Neuaufbau verloren
        if (IsBuilt && IsActive && _current is "general" or "print") return;
        base.OnMasterDataChanged();
    }

    // ================================================================ Hilfsfunktionen

    static Control Info(string text, bool warn = false) => new Border
    {
        Background = Look.B(warn ? "#FFF4E0" : "#EEF5FD"), BorderBrush = Look.B(warn ? "#F0C987" : "#C9DCF3"), BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 9), Margin = new Thickness(0, 0, 0, 10),
        Child = InfoBody(text, warn),
    };

    static Control InfoBody(string text, bool warn)
    {
        var icon = Look.Icon(warn ? Icons.Alert : Icons.InformationOutline, 16, Look.B(warn ? "#B86E00" : "#1F5FA8"));
        icon.Margin = new Thickness(0, 1, 10, 0); icon.VerticalAlignment = VerticalAlignment.Top;
        DockPanel.SetDock(icon, Dock.Left);
        var dp = new DockPanel { LastChildFill = true };
        dp.Children.Add(icon);
        dp.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 12.5, MaxWidth = 1100, HorizontalAlignment = HorizontalAlignment.Left });
        return dp;
    }

    static Control Scroll(params Control[] items) => new ScrollViewer { Content = Look.V(12, items), HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };

    static Border Group(string title, string icon, Control body, Control? right = null) => Look.Card(body, title, icon, right, true);

    static Control Readonly(string reason) => Info(reason + " Änderungen sind nur mit entsprechender Berechtigung möglich.", true);

    static Task<bool> P(string table, long id, string field, object? v, object? orig) =>
        Ui.Save(() => Svc.Patch(table, id, new() { [field] = v }, new() { [field] = orig }));

    static string? Nz(string v) => v.Length == 0 ? null : v;

    static Color? Swatch(string? hex) => hex != null && Color.TryParse(hex, out var c) ? c : null;
    /// <summary>Lesbare Schriftfarbe auf einem Farbfeld (Kontrast nach relativer Leuchtdichte).</summary>
    static Color? OnSwatch(string? hex) => Swatch(hex) is { } c ? (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B > 150 ? Color.Parse("#1B2A3D") : Colors.White) : null;

    static bool ValidColor(string v) => v.Length == 0 || Color.TryParse(v, out _);

    /// <summary>Gemeinsame Einstellung als Eingabezeile (wird synchronisiert und protokolliert).</summary>
    static Control SettingRow(string key, string label, string def, string kind = "text", IReadOnlyList<(string v, string l)>? options = null, string? hint = null, bool adminOnly = true, Func<string, string?>? validate = null)
    {
        var editable = adminOnly ? Admin : (Admin || CanMd);
        var cur = Md.Setting(key, def);
        Control input;
        async Task Save(string v)
        {
            if (v == Md.Setting(key, def)) return;
            if (validate?.Invoke(v) is { } err) { Toasts.Show(err, "warn"); return; }
            if (await Ui.Save(() => Svc.SetSetting(key, v))) { Toasts.Show($"„{label}“ gespeichert.", "ok", 1500); AppState.ReloadMasterData(); }
        }
        switch (kind)
        {
            case "bool":
                var cb = new CheckBox { IsChecked = cur == "1", IsEnabled = editable, Content = hint ?? "" };
                cb.IsCheckedChanged += async (_, _) => await Save(cb.IsChecked == true ? "1" : "0");
                input = cb; hint = null;
                break;
            case "choice":
                var opts = options ?? Array.Empty<(string, string)>();
                var combo = new ComboBox { ItemsSource = opts.Select(o => o.l).ToList(), SelectedIndex = Math.Max(0, opts.ToList().FindIndex(o => o.v == cur)), IsEnabled = editable, MinWidth = 260, MaxWidth = 520, HorizontalAlignment = HorizontalAlignment.Left };
                combo.SelectionChanged += async (_, _) => { if (combo.SelectedIndex >= 0) await Save(opts[combo.SelectedIndex].v); };
                input = combo;
                break;
            default:
                var tb = new TextBox { Text = cur, IsReadOnly = !editable, MinWidth = 260, MaxWidth = 520, HorizontalAlignment = HorizontalAlignment.Left };
                tb.LostFocus += async (_, _) => await Save((tb.Text ?? "").Trim());
                tb.KeyDown += async (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) await Save((tb.Text ?? "").Trim()); };
                input = tb;
                break;
        }
        var g = new Avalonia.Controls.Grid { ColumnDefinitions = new ColumnDefinitions("260,*"), Margin = new Thickness(0, 0, 0, 8) };
        var lbl = new TextBlock { Text = label, FontWeight = FontWeight.SemiBold, FontSize = 12.5, Foreground = Look.TextBrush, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        g.Children.Add(lbl);
        var right = hint == null ? input : Look.V(3, input, new TextBlock { Text = hint, FontSize = 11.5, Foreground = Look.MutedBrush, TextWrapping = TextWrapping.Wrap });
        Avalonia.Controls.Grid.SetColumn(right, 1); g.Children.Add(right);
        return g;
    }

    static SheetGrid Grid(string id, double height = 420) => new() { GridId = id, Height = height, EmptyText = "Keine Einträge", VerticalAlignment = VerticalAlignment.Top };

    // ================================================================ 1 Allgemeine Einstellungen

    Control BuildGeneral()
    {
        var modules = MainWindow.NavItems.Select(n => (n.key, n.label)).ToList();
        string? Time(string v) => DateUtil.ParseTime(v) is null ? "Ungültige Uhrzeit (z. B. 07:00)." : null;
        string? Int(string v, int min, int max) => int.TryParse(v, out var i) && i >= min && i <= max ? null : $"Bitte eine Zahl zwischen {min} und {max} eingeben.";
        var clinic = Look.V(0,
            SettingRow("clinic_name", "Klinikbezeichnung", "Klinik für Neuroradiologie"),
            SettingRow("hospital", "Krankenhaus", "Klinikum St. Georg Leipzig"),
            SettingRow("location", "Standort", "Leipzig"));
        var work = Look.V(0,
            SettingRow("default_view", "Startmodul nach der Anmeldung", "overview", "choice", modules),
            SettingRow("work_start", "Arbeitsbeginn", "07:00", validate: Time),
            SettingRow("work_end", "Arbeitsende", "17:00", validate: Time),
            SettingRow("default_duration", "Standarddauer neuer Termine (Minuten)", "30", validate: v => Int(v, 5, 600)),
            SettingRow("autolock_minutes", "Automatische Sperre nach Inaktivität (Minuten)", "30", hint: "0 = keine automatische Sperre (nicht empfohlen)", validate: v => Int(v, 0, 480)),
            SettingRow("poll_seconds", "Aktualisierungsintervall der Anzeige (Sekunden)", "3", validate: v => Int(v, 1, 60)),
            SettingRow("font_scale", "Schriftgröße (Faktor)", "1.0", "choice", new[] { ("0.9", "klein (90 %)"), ("1.0", "normal (100 %)"), ("1.1", "groß (110 %)"), ("1.2", "sehr groß (120 %)") }),
            SettingRow("windows_login", "Windows-Anmeldung", "1", "bool", hint: "Automatische Anmeldung, wenn ein NEOS-Benutzer mit passender Windows-Kennung hinterlegt ist"));
        var mode = Md.Setting("data_mode", "test");
        var modeInfo = Info(mode == "test"
            ? "TESTBETRIEB: Bis zur erfolgreichen Sicherheitsprüfung und schriftlichen Freigabe durch die Klinik-IT dürfen ausschließlich fiktive Patientendaten verwendet werden. Test- und Produktivdatenbestände sind vollständig getrennt zu halten (eigene Datenordner)."
            : "PRODUKTIVBETRIEB: Betrieb im Kliniknetz durch die Klinik-IT freigegeben. Test-/Schulungsbestände nur in getrennten Programm-/Datenordnern führen.", mode == "test");
        var modeRow = SettingRow("data_mode", "Datenbestand", "test", "choice", new[] { ("test", "Testbetrieb – nur fiktive Daten"), ("prod", "Produktivbetrieb (Kliniknetz, freigegeben)") },
            hint: "Kennzeichnung in Statuszeile, Ausdrucken und Exporten. Die Umstellung wird protokolliert.");
        var local = new CheckBox { Content = "Sanfte Animationen beim Modulwechsel (nur dieser Benutzer)", IsChecked = Prefs.Get("ui.animations") != "0" };
        local.IsCheckedChanged += (_, _) => { Prefs.Set("ui.animations", local.IsChecked == true ? "1" : "0"); Anim.Enabled = local.IsChecked == true; };
        var device = Look.V(8,
            local,
            Look.Btn("Gerät und Peer-Netz dieses Clients …", Icons.ServerNetwork, "secondary", () => OpenSection("peer")));
        return Scroll(
            Admin ? new Control() : Readonly("Gemeinsame Einstellungen gelten für alle Clients."),
            Group("Klinik", Icons.HospitalBuilding, new Border { Padding = new Thickness(14), Child = clinic }),
            Group("Arbeitsweise", Icons.Tune, new Border { Padding = new Thickness(14), Child = work }),
            Group("Test- und Produktivbetrieb", Icons.ShieldCheckOutline, new Border { Padding = new Thickness(14), Child = Look.V(6, modeInfo, modeRow) }),
            Group("Persönliche und gerätespezifische Einstellungen (nicht synchronisiert)", Icons.AccountCircle, new Border { Padding = new Thickness(14), Child = device }));
    }

    // ================================================================ 2 Benutzer und Berechtigungen

    Control BuildUsers()
    {
        if (!Admin) return Readonly("Die Benutzerverwaltung ist Administratoren vorbehalten.");
        var g = Grid("set.users", 460);
        g.ShrinkToFit = true; g.ShrinkLimit = 0.75; // alle Spalten inkl. „Aktiv“ ohne Querbildlauf sichtbar (ab ca. 1440 px Fensterbreite)
        UserAccount U(object r) => (UserAccount)r;
        var roles = Perm.Roles.Select(r => (r.Key, r.Value.label)).ToList();
        g.RowKey = r => U(r).Id;
        g.Columns.Add(new SheetColumn { Key = "user", Header = "Benutzername", Width = 112, Bold = true, Get = r => U(r).Username, Editable = _ => true, Set = (r, v) => v.Length < 3 ? Fail("Benutzername zu kurz.") : P("users", U(r).Id, "username", v.ToLowerInvariant(), U(r).Username) });
        g.Columns.Add(new SheetColumn { Key = "display", Header = "Anzeigename", Width = 160, Get = r => U(r).DisplayName, Editable = _ => true, Set = (r, v) => P("users", U(r).Id, "display_name", Nz(v), U(r).DisplayName) });
        g.Columns.Add(new SheetColumn { Key = "active", Header = "Aktiv", Width = 54, Kind = CellKind.Bool, Get = r => U(r).Active ? "ja" : "nein", Editable = r => U(r).Username != AppState.Session.Username, Set = (r, v) => P("users", U(r).Id, "active", v == "ja" ? 1L : 0L, U(r).Active ? 1L : 0L) });
        g.Columns.Add(new SheetColumn { Key = "pos", Header = "Funktion", Width = 136, Get = r => U(r).Position, Editable = _ => true, Set = (r, v) => P("users", U(r).Id, "position", Nz(v), U(r).Position), Kind = CellKind.Choice, Options = _ => NEOS.Core.Models.StaffFunctions.With(new[] { "Systemverwaltung", "Wissenschaft", "Gast" }.Concat(Md.Staff.Select(s => s.Function))) });
        g.Columns.Add(new SheetColumn
        {
            Key = "staff", Header = "Mitarbeiter", Width = 96, Kind = CellKind.Choice, OptionsOnly = true, Options = _ => Planning.StaffOpts(), Editable = _ => true,
            Get = r => Md.S(U(r).StaffId)?.Display, Tooltip = r => Md.S(U(r).StaffId)?.FullName,
            Set = async (r, v) => { long? id = null; if (v.Length > 0) { var s = Md.FindStaff(v); if (s == null) return await Fail("Unbekannter Mitarbeiter."); id = s.Id; } return await P("users", U(r).Id, "staff_id", id, U(r).StaffId); },
        });
        g.Columns.Add(new SheetColumn
        {
            Key = "role", Header = "Rolle", Width = 176, Kind = CellKind.Choice, OptionsOnly = true, Options = _ => roles.Select(x => x.label).ToList(), Editable = _ => true,
            Get = r => Perm.Roles.TryGetValue(U(r).Role, out var x) ? x.label : U(r).Role,
            Set = async (r, v) => { var k = roles.FirstOrDefault(x => x.label == v).Key; return k == null ? await Fail("Bitte Rolle aus der Liste wählen.") : await P("users", U(r).Id, "role", k, U(r).Role); },
        });
        g.Columns.Add(new SheetColumn { Key = "perms", Header = "Rechte", Width = 96, Visible = false, HeaderTip = "Individuelle Rechte (abweichend von der Rolle) – über das Menü „…“ bearbeiten", Get = r => string.IsNullOrWhiteSpace(U(r).Permissions) ? "gemäß Rolle" : $"{U(r).Permissions!.Split(',').Length} Rechte", Tooltip = r => U(r).Permissions });
        g.Columns.Add(new SheetColumn { Key = "win", Header = "Win-Login", Width = 84, Kind = CellKind.Bool, Get = r => U(r).WindowsLogin ? "ja" : "nein", Editable = _ => true, Set = (r, v) => P("users", U(r).Id, "windows_login", v == "ja" ? 1L : 0L, U(r).WindowsLogin ? 1L : 0L), HeaderTip = "Automatische Anmeldung, wenn der Windows-Benutzername dem NEOS-Benutzernamen entspricht" });
        g.Columns.Add(new SheetColumn { Key = "must", Header = "PW-Wechsel", Width = 92, Kind = CellKind.Bool, Get = r => U(r).MustChangePassword ? "ja" : "nein", Editable = _ => true, Set = (r, v) => P("users", U(r).Id, "must_change_password", v == "ja" ? 1L : 0L, U(r).MustChangePassword ? 1L : 0L), HeaderTip = "Passwortänderung bei nächster Anmeldung erzwingen" });
        g.Columns.Add(new SheetColumn { Key = "last", Header = "Letzte Anmeldung", Width = 136, Get = r => Labels.Ts(U(r).LastLogin, false), SortKey = r => U(r).LastLogin });
        g.Columns.Add(new SheetColumn { Key = "more", Header = "", Width = 30, MinWidth = 30, Kind = CellKind.Action, ActionIcon = Icons.DotsHorizontal, Sortable = false, CanHide = false });
        g.LoadPrefs();
        async Task Load() { var l = await Ui.Load(() => Svc.GetUsers()); if (l != null) g.SetRows(l.OrderBy(u => u.Username).ToList()); }
        async Task UserMenu(UserAccount u)
        {
            var r = await Dialogs.Show($"Benutzer {u.Username}", Look.V(8,
                new TextBlock { Text = "Aktion wählen:", Foreground = Look.MutedBrush }),
                new[] { ("cancel", "Schließen", "secondary"), ("perms", "Individuelle Rechte …", "secondary"), ("pw", "Passwort zurücksetzen …", "primary") }, 520, Icons.AccountKey);
            if (r == "pw") await ResetPassword(u);
            if (r == "perms") await EditPerms(u);
            await Load();
        }
        foreach (var c in g.Columns.Where(c => c.Key == "more")) c.Click = (r, ctl) => _ = UserMenu(U(r));
        g.RowOpen = r => _ = UserMenu(U(r));
        var add = Look.Btn("Neuer Benutzer", Icons.AccountPlus, "header", async () => { await NewUser(); await Load(); });
        _ = Load();
        return Scroll(
            Info("Passwörter werden ausschließlich als gesalzener PBKDF2-Hash gespeichert. Benutzerkonten und Rechte werden an alle Clients synchronisiert. " +
                 "Sicherheitskritische Aktionen (Benutzer-/Rechteverwaltung, Wiederherstellung, Peer-Verwaltung) erfordern die Administratorrolle."),
            Group("Benutzerkonten", Icons.AccountMultiple, g, add),
            Group("Rollen", Icons.ShieldAccount, new Border { Padding = new Thickness(14), Child = RoleTable() }));
    }

    static Task<bool> Fail(string msg) { Toasts.Show(msg, "warn"); return Task.FromResult(false); }

    static Control RoleTable()
    {
        var sp = new StackPanel { Spacing = 6 };
        foreach (var (k, (label, perms)) in Perm.Roles)
            sp.Children.Add(new TextBlock
            {
                TextWrapping = TextWrapping.Wrap, FontSize = 12.5,
                Inlines = new Avalonia.Controls.Documents.InlineCollection
                {
                    new Avalonia.Controls.Documents.Run(label + ": ") { FontWeight = FontWeight.SemiBold },
                    new Avalonia.Controls.Documents.Run(k == "admin" ? "alle Rechte" : string.Join(", ", perms.Select(p => Perm.All.FirstOrDefault(x => x.key == p).label ?? p))),
                },
            });
        return sp;
    }

    static async Task NewUser()
    {
        var user = new TextBox { Watermark = "z. B. mmustermann" };
        var display = new TextBox { Watermark = "Anzeigename" };
        var role = new ComboBox { ItemsSource = Perm.Roles.Select(r => r.Value.label).ToList(), SelectedIndex = 3, HorizontalAlignment = HorizontalAlignment.Stretch };
        var pw = new TextBox { PasswordChar = '•', Watermark = "Initialpasswort (mind. 10 Zeichen)" };
        var r = await Dialogs.Show("Neuer Benutzer", Look.V(10, Look.Labeled("Benutzername", user), Look.Labeled("Anzeigename", display), Look.Labeled("Rolle", role), Look.Labeled("Initialpasswort", pw),
            new TextBlock { Text = "Der Benutzer muss das Passwort bei der ersten Anmeldung ändern.", FontSize = 11.5, Foreground = Look.MutedBrush }),
            new[] { ("cancel", "Abbrechen", "secondary"), ("ok", "Anlegen", "primary") }, 480, Icons.AccountPlus);
        if (r != "ok") return;
        var u = new UserAccount { Username = (user.Text ?? "").Trim().ToLowerInvariant(), DisplayName = (display.Text ?? "").Trim(), Role = Perm.Roles.Keys.ElementAt(Math.Max(0, role.SelectedIndex)), MustChangePassword = true, Active = true };
        var p = pw.Text ?? "";
        await Ui.Save(() => Svc.CreateUser(u, p), "Benutzer angelegt.");
    }

    static async Task ResetPassword(UserAccount u)
    {
        var pw = await Dialogs.Prompt($"Passwort für {u.Username} zurücksetzen", "Neues Initialpasswort (mind. 10 Zeichen; Änderung bei nächster Anmeldung erzwungen)");
        if (string.IsNullOrEmpty(pw)) return;
        if (await Ui.Save(() => Svc.SetUserPassword(u.Id, pw), "Passwort zurückgesetzt."))
            await P("users", u.Id, "must_change_password", 1L, u.MustChangePassword ? 1L : 0L);
    }

    static async Task EditPerms(UserAccount u)
    {
        var current = Perm.Resolve(u.Role, u.Permissions).ToHashSet();
        var custom = new CheckBox { Content = "Individuelle Rechte statt Rollenrechten verwenden", IsChecked = !string.IsNullOrWhiteSpace(u.Permissions) };
        var boxes = Perm.All.Select(p => new CheckBox { Content = p.label, Tag = p.key, IsChecked = current.Contains(p.key) || current.Contains(Perm.Admin) }).ToList();
        var list = new StackPanel { Spacing = 2 };
        foreach (var b in boxes) list.Children.Add(b);
        list.IsEnabled = custom.IsChecked == true;
        custom.IsCheckedChanged += (_, _) => list.IsEnabled = custom.IsChecked == true;
        var r = await Dialogs.Show($"Rechte von {u.Username}", Look.V(10, custom, new ScrollViewer { Content = list, MaxHeight = 420 }),
            new[] { ("cancel", "Abbrechen", "secondary"), ("ok", "Speichern", "primary") }, 520, Icons.ShieldAccount);
        if (r != "ok") return;
        string? perms = custom.IsChecked == true ? string.Join(",", boxes.Where(b => b.IsChecked == true).Select(b => (string)b.Tag!)) : null;
        await P("users", u.Id, "permissions", perms, u.Permissions);
    }

    // ================================================================ 3 Stammdaten / 4 Arbeitsbereiche / 9 Dienstplanung (Lookup-Tabellen)

    static readonly (string cat, string label, string icon)[] GeneralCats =
    {
        (Cat.Station, "Stationen", Icons.HospitalBuilding),
        (Cat.Status, "Terminstatus", Icons.Flag),
        (Cat.Exam, "Untersuchungen (Vorschlagsliste)", Icons.Stethoscope),
        (Cat.Modality, "Modalitäten", Icons.Monitor),
        (Cat.Urgency, "Dringlichkeiten", Icons.AlertCircle),
        (Cat.Anesthesia, "Anästhesieformen", Icons.HeartPulse),
        (Cat.ConsentStatus, "Aufklärungsstatus", Icons.ShieldCheckOutline),
        (Cat.ConsentCategory, "Aufklärungskategorien", Icons.ShieldCheckOutline),
        (Cat.Priority, "Aufgabenprioritäten", Icons.AlertCircle),
        (Cat.TaskStatus, "Aufgabenstatus", Icons.CheckboxMarkedOutline),
    };

    static readonly Dictionary<string, (LookupFlags flag, string label)[]> FlagsByCat = new()
    {
        [Cat.Status] = new[] { (LookupFlags.Planned, "geplant"), (LookupFlags.Running, "läuft"), (LookupFlags.Performed, "durchgeführt"), (LookupFlags.Cancelled, "abgesagt") },
        [Cat.Urgency] = new[] { (LookupFlags.Emergency, "Notfall") },
        [Cat.Anesthesia] = new[] { (LookupFlags.Itn, "ITN/Allgemeinanästhesie") },
        [Cat.ConsentStatus] = new[] { (LookupFlags.Pending, "offen"), (LookupFlags.Done, "erledigt") },
        [Cat.TaskStatus] = new[] { (LookupFlags.Pending, "offen"), (LookupFlags.Done, "erledigt") },
        [Cat.DutyType] = new[] { (LookupFlags.Absence, "Abwesenheit"), (LookupFlags.Exclusive, "exklusiv (1 Person/Tag)"), (LookupFlags.RequiredDaily, "täglich zu besetzen") },
        [Cat.Workarea] = new[] { (LookupFlags.ShowInOverview, "in Übersicht") },
        [Cat.UsageStatus] = new[] { (LookupFlags.Planned, "geplant"), (LookupFlags.Used, "verwendet"), (LookupFlags.Implanted, "implantiert") },
        [Cat.Role] = new[] { (LookupFlags.MainOperator, "Hauptinterventionalist"), (LookupFlags.Supervisor, "Supervisor"), (LookupFlags.Assistant, "Assistenz") },
    };

    /// <summary>Editierbare Stammdatentabelle einer Kategorie (wie Excel). Löschen nur, wenn nicht verwendet – sonst deaktivieren.</summary>
    static SheetGrid LookupGrid(string cat, string? editPerm = null, double height = 360)
    {
        var can = CanMd || (editPerm != null && AppState.Can(editPerm)) || Admin;
        Lookup L(object r) => (Lookup)r;
        var g = Grid("set.lk." + cat, height);
        g.RowKey = r => L(r).Id;
        g.Columns.Add(new SheetColumn { Key = "name", Header = "Bezeichnung", Width = 220, Bold = true, CanHide = false, Editable = _ => can, Get = r => L(r).Name, Set = (r, v) => v.Length == 0 ? Fail("Bezeichnung erforderlich.") : P("lookups", L(r).Id, "name", v, L(r).Name) });
        g.Columns.Add(new SheetColumn { Key = "short", Header = "Kürzel", Width = 80, Editable = _ => can, Get = r => L(r).ShortCode, Set = (r, v) => P("lookups", L(r).Id, "short_code", Nz(v), L(r).ShortCode) });
        g.Columns.Add(new SheetColumn { Key = "color", Header = "Farbe", Width = 90, Editable = _ => can, Get = r => L(r).Color, CellBackground = r => Swatch(L(r).Color), Foreground = r => OnSwatch(L(r).Color), HeaderTip = "Hex-Farbwert, z. B. #1F5FA8", Set = (r, v) => ValidColor(v) ? P("lookups", L(r).Id, "color", Nz(v), L(r).Color) : Fail("Ungültige Farbe (z. B. #1F5FA8).") });
        g.Columns.Add(new SheetColumn { Key = "text", Header = "Textfarbe", Width = 90, Editable = _ => can, Get = r => L(r).TextColor, CellBackground = r => string.IsNullOrWhiteSpace(L(r).TextColor) ? null : Swatch(L(r).Color) ?? Colors.White, Foreground = r => Swatch(L(r).TextColor), HeaderTip = "Schriftfarbe; Vorschau auf der Hintergrundfarbe (leer = automatisch kontrastierend)", Visible = cat is Cat.Station or Cat.Status or Cat.Workarea or Cat.DutyType or Cat.ConsentStatus, Set = (r, v) => ValidColor(v) ? P("lookups", L(r).Id, "text_color", Nz(v), L(r).TextColor) : Fail("Ungültige Farbe.") });
        if (FlagsByCat.TryGetValue(cat, out var flags))
            g.Columns.Add(new SheetColumn
            {
                Key = "flags", Header = "Kennzeichen", Width = 210, Kind = CellKind.Multi, Separators = ",", Editable = _ => can, Options = _ => flags.Select(f => f.label).ToList(),
                Get = r => string.Join(", ", flags.Where(f => L(r).Has(f.flag)).Select(f => f.label)),
                Set = async (r, v) =>
                {
                    var keep = L(r).Flags & ~flags.Aggregate(0, (a, f) => a | (int)f.flag);
                    foreach (var part in v.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        var f = flags.FirstOrDefault(x => string.Equals(x.label, part, StringComparison.OrdinalIgnoreCase));
                        if (f.label == null) return await Fail($"Unbekanntes Kennzeichen „{part}“.");
                        keep |= (int)f.flag;
                    }
                    return await P("lookups", L(r).Id, "flags", (long)keep, (long)L(r).Flags);
                },
            });
        g.Columns.Add(new SheetColumn { Key = "sort", Header = "Reihenfolge", Width = 84, Kind = CellKind.Number, Align = TextAlignment.Right, Editable = _ => can, Get = r => L(r).SortOrder.ToString(), SortKey = r => L(r).SortOrder, Set = (r, v) => int.TryParse(v, out var i) ? P("lookups", L(r).Id, "sort_order", (long)i, (long)L(r).SortOrder) : Fail("Bitte eine Zahl eingeben.") });
        g.Columns.Add(new SheetColumn { Key = "active", Header = "Aktiv", Width = 54, Kind = CellKind.Bool, Editable = _ => can, Get = r => L(r).Active ? "ja" : "nein", Set = (r, v) => P("lookups", L(r).Id, "active", v == "ja" ? 1L : 0L, L(r).Active ? 1L : 0L), HeaderTip = "Inaktive Einträge bleiben in historischen Daten erhalten, werden aber nicht mehr angeboten" });
        g.LoadPrefs();
        g.RowMuted = r => !L(r).Active;
        void Fill() => g.SetRows(Md.Of(cat, true).ToList());
        Fill();
        AppState.MasterDataChanged += () => { if (g.IsEffectivelyVisible && !g.IsEditing) Fill(); };
        if (can)
        {
            g.NewRowHint = "Neuer Eintrag – hier direkt eintippen …";
            g.NewRow = async (colKey, text) =>
            {
                if (colKey != "name") { Toasts.Show("Bitte zuerst die Bezeichnung eingeben.", "warn"); return null; }
                var sort = (Md.Of(cat, true).Select(l => l.SortOrder).DefaultIfEmpty(0).Max() / 10 + 1) * 10;
                var (ok, id) = await Ui.Save(() => Svc.Insert("lookups", new() { ["category"] = cat, ["name"] = text, ["sort_order"] = (long)sort, ["active"] = 1L }));
                if (!ok) return null;
                AppState.ReloadMasterData();
                return new Lookup { Id = id, Category = cat, Name = text, SortOrder = sort, Active = true };
            };
            g.DeleteRowsLabel = "Eintrag löschen …";
            g.DeleteRows = async rows =>
            {
                var l = rows.OfType<Lookup>().ToList();
                if (l.Count == 0 || !await Dialogs.Confirm("Löschen", $"{l.Count} Eintrag/Einträge endgültig löschen?\n\nBereits verwendete Einträge können nicht gelöscht werden – deaktivieren Sie diese stattdessen (Spalte „Aktiv“), damit historische Daten erhalten bleiben.", "Löschen", true)) return;
                foreach (var x in l) await Ui.Save(() => Svc.Delete("lookups", x.Id));
                AppState.ReloadMasterData();
            };
        }
        return g;
    }

    Control BuildMasterData()
    {
        var host = new Border();
        string sel = Prefs.Get("set.md.cat") ?? Cat.Station;
        var tabs = new WrapPanel();
        var buttons = new Dictionary<string, Button>();
        void Show(string cat)
        {
            sel = cat; Prefs.Set("set.md.cat", cat);
            foreach (var (k, b) in buttons) Look.SetBtnKind(b, k == cat ? "primary" : "secondary");
            if (cat == "staff") { host.Child = StaffGrid(); return; }
            var def = GeneralCats.First(c => c.cat == cat);
            host.Child = Group(def.label, def.icon, LookupGrid(cat, height: 440));
        }
        var all = new List<(string key, string label, string icon)> { ("staff", "Mitarbeiter", Icons.AccountMultiple) };
        all.AddRange(GeneralCats);
        foreach (var (k, label, icon) in all)
        {
            var b = Look.Btn(label, icon, "secondary", () => Show(k));
            b.Margin = new Thickness(0, 0, 6, 6);
            buttons[k] = b; tabs.Children.Add(b);
        }
        Show(all.Any(a => a.key == sel) ? sel : "staff");
        return new DockPanel
        {
            Children =
            {
                new StackPanel { [DockPanel.DockProperty] = Dock.Top, Children = { CanMd ? new Control() : Readonly("Stammdaten werden für alle Clients gemeinsam gepflegt."), tabs } },
                host,
            },
        };
    }

    static Control StaffGrid()
    {
        Staff S(object r) => (Staff)r;
        var g = Grid("set.staff", 460);
        g.RowKey = r => S(r).Id;
        bool Ed(object _) => CanMd;
        g.Columns.Add(new SheetColumn { Key = "name", Header = "Nachname", Width = 150, Bold = true, CanHide = false, Editable = Ed, Get = r => S(r).Name, Set = (r, v) => v.Length == 0 ? Fail("Nachname erforderlich.") : P("staff", S(r).Id, "name", v, S(r).Name) });
        g.Columns.Add(new SheetColumn { Key = "first", Header = "Vorname", Width = 130, Editable = Ed, Get = r => S(r).FirstName, Set = (r, v) => P("staff", S(r).Id, "first_name", Nz(v), S(r).FirstName) });
        g.Columns.Add(new SheetColumn { Key = "title", Header = "Titel", Width = 90, Editable = Ed, Get = r => S(r).Title, Set = (r, v) => P("staff", S(r).Id, "title", Nz(v), S(r).Title) });
        g.Columns.Add(new SheetColumn
        {
            Key = "short", Header = "Kürzel", Width = 80, Editable = Ed, Get = r => S(r).ShortCode,
            Set = (r, v) => v.Length > 0 && Md.Staff.Any(s => s.Id != S(r).Id && string.Equals(s.ShortCode, v, StringComparison.OrdinalIgnoreCase)) ? Fail("Kürzel bereits vergeben.") : P("staff", S(r).Id, "short_code", Nz(v), S(r).ShortCode),
        });
        g.Columns.Add(new SheetColumn { Key = "func", Header = "Funktion", Width = 150, Editable = Ed, Get = r => S(r).Function, Set = (r, v) => P("staff", S(r).Id, "function", Nz(v), S(r).Function), Options = _ => NEOS.Core.Models.StaffFunctions.With(Md.Staff.Select(s => s.Function)), Kind = CellKind.Choice, Tooltip = _ => "Auswahl (Chefarzt/Chefärztin, Leitender Oberarzt, Oberarzt, Facharzt, Assistenzarzt, MTR, Pflege, Sekretariat …) oder freie Eingabe" });
        g.Columns.Add(new SheetColumn { Key = "color", Header = "Farbe", Width = 90, Editable = Ed, Get = r => S(r).Color, CellBackground = r => Swatch(S(r).Color), Foreground = r => OnSwatch(S(r).Color), Set = (r, v) => ValidColor(v) ? P("staff", S(r).Id, "color", Nz(v), S(r).Color) : Fail("Ungültige Farbe.") });
        g.Columns.Add(new SheetColumn { Key = "sort", Header = "Reihenfolge", Width = 84, Kind = CellKind.Number, Align = TextAlignment.Right, Editable = Ed, Get = r => S(r).SortOrder.ToString(), SortKey = r => S(r).SortOrder, Set = (r, v) => int.TryParse(v, out var i) ? P("staff", S(r).Id, "sort_order", (long)i, (long)S(r).SortOrder) : Fail("Bitte eine Zahl eingeben.") });
        g.Columns.Add(new SheetColumn { Key = "active", Header = "Aktiv", Width = 54, Kind = CellKind.Bool, Editable = Ed, Get = r => S(r).Active ? "ja" : "nein", Set = (r, v) => P("staff", S(r).Id, "active", v == "ja" ? 1L : 0L, S(r).Active ? 1L : 0L) });
        g.LoadPrefs();
        g.RowMuted = r => !S(r).Active;
        void Fill() => g.SetRows(Md.Staff.OrderBy(s => s.SortOrder).ThenBy(s => s.Name).ToList());
        Fill();
        AppState.MasterDataChanged += () => { if (g.IsEffectivelyVisible && !g.IsEditing) Fill(); };
        if (CanMd)
        {
            g.NewRowHint = "Neuer Mitarbeiter – Nachname eintippen …";
            g.NewRow = async (colKey, text) =>
            {
                if (colKey != "name") { Toasts.Show("Bitte zuerst den Nachnamen eingeben.", "warn"); return null; }
                var sort = (Md.Staff.Select(s => s.SortOrder).DefaultIfEmpty(0).Max() / 10 + 1) * 10;
                var (ok, id) = await Ui.Save(() => Svc.Insert("staff", new() { ["name"] = text, ["sort_order"] = (long)sort, ["active"] = 1L }));
                if (!ok) return null;
                AppState.ReloadMasterData();
                return new Staff { Id = id, Name = text, SortOrder = sort, Active = true };
            };
            g.DeleteRowsLabel = "Mitarbeiter löschen …";
            g.DeleteRows = async rows =>
            {
                var l = rows.OfType<Staff>().ToList();
                if (l.Count == 0 || !await Dialogs.Confirm("Löschen", $"{l.Count} Mitarbeiter löschen?\n\nMitarbeiter mit Diensten, Beteiligungen oder Aufgaben können nicht gelöscht werden – bitte stattdessen deaktivieren.", "Löschen", true)) return;
                foreach (var x in l) await Ui.Save(() => Svc.Delete("staff", x.Id));
                AppState.ReloadMasterData();
            };
        }
        return Group("Mitarbeiter", Icons.AccountMultiple, g);
    }

    Control BuildWorkareas() => Scroll(
        Info("Arbeitsbereiche erscheinen als Spalten bzw. Karten in Übersicht, Tages- und Monatsplanung. Das Kennzeichen „in Übersicht“ steuert die Anzeige auf der Startseite."),
        Group("Arbeitsbereiche", Icons.HospitalBuilding, LookupGrid(Cat.Workarea, height: 300)),
        Group("Räume", Icons.Store, LookupGrid(Cat.Room, height: 240)));

    // ================================================================ 5 Tabellen und Spalten

    Control BuildTables()
    {
        var names = new Dictionary<string, string>
        {
            ["overview"] = "Übersicht", ["day"] = "Tagesplanung", ["month"] = "Monatsplanung", ["int"] = "Interventionen", ["pat"] = "Patienten",
            ["consents"] = "Aufklärungen", ["wp"] = "Wochenplan", ["duty"] = "Dienstplanung", ["tasks"] = "Aufgaben", ["an"] = "Auswertungen",
            ["set"] = "Einstellungen", ["materials"] = "Material (Termindetails)", ["participants"] = "Beteiligte (Termindetails)",
        };
        string Label(string gridId)
        {
            var head = gridId.Split('.')[0];
            return (names.TryGetValue(head, out var n) ? n : head) + (gridId.Contains('.') ? " – " + gridId[(gridId.IndexOf('.') + 1)..] : "");
        }
        var list = new StackPanel { Spacing = 6 };
        void Fill()
        {
            list.Children.Clear();
            var ids = Prefs.Keys.Where(k => k.StartsWith("grid.", StringComparison.Ordinal))
                .Select(k => k[5..]).Select(k => k[..Math.Max(0, k.LastIndexOf('.', k.LastIndexOf('.') - 1))]).Where(k => k.Length > 0).Distinct().OrderBy(k => k).ToList();
            if (ids.Count == 0) { list.Children.Add(new TextBlock { Text = "Keine individuellen Tabellenanpassungen gespeichert.", Foreground = Look.MutedBrush }); return; }
            foreach (var id in ids)
            {
                var gid = id;
                list.Children.Add(Look.H(10,
                    new TextBlock { Text = Label(gid), Width = 300, VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeight.SemiBold },
                    Look.Btn("Zurücksetzen", Icons.Refresh, "secondary", () =>
                    {
                        Prefs.RemovePrefix($"grid.{gid}.");
                        Toasts.Show($"{Label(gid)}: Tabellenansicht zurückgesetzt (wirksam nach Neustart von NEOS).", "ok");
                        Fill();
                    })));
            }
            list.Children.Add(Look.Btn("Alle Tabellenansichten zurücksetzen", Icons.FilterRemove, "secondary", () => { Prefs.RemovePrefix("grid."); Toasts.Show("Alle Tabellenansichten zurückgesetzt (wirksam nach Neustart).", "ok"); Fill(); }));
        }
        Fill();
        return Scroll(
            Info("Tabellen werden direkt wie in Excel bearbeitet. Spalten lassen sich per Rechtsklick auf die Kopfzeile ein-/ausblenden, durch Ziehen der Spaltengrenze in der Breite ändern und per Klick sortieren. " +
                 "Diese Anpassungen werden je Benutzer lokal gespeichert und können hier zurückgesetzt werden. Zusätzliche Datenfelder für Interventionen werden unter „Interventionsdatenfelder“ angelegt."),
            Group("Persönliche Tabellenansichten", Icons.Table, new Border { Padding = new Thickness(14), Child = list }),
            Group("Tastaturbedienung", Icons.InformationOutline, new Border
            {
                Padding = new Thickness(14),
                Child = new TextBlock
                {
                    TextWrapping = TextWrapping.Wrap, FontSize = 12.5,
                    Text = "Zelle wählen und tippen: sofortige Eingabe · Enter/Tab: übernehmen und weiter · Esc: verwerfen · Alt+↓: Auswahlliste · Entf: Inhalt löschen · " +
                           "Strg+C/Strg+V: Kopieren/Einfügen (auch Bereiche aus Excel) · Strg+Z/Strg+Y: Rückgängig/Wiederholen · Doppelklick: Detailansicht · Rechtsklick: Kontextmenü.",
                },
            }));
    }

    // ================================================================ 6 Interventionsdatenfelder

    Control BuildFields()
    {
        CustomField F(object r) => (CustomField)r;
        var g = Grid("set.fields", 380);
        g.RowKey = r => F(r).Id;
        bool Ed(object _) => CanMd;
        var types = CustomField.Types;
        var scopes = Md.Of(Cat.InterventionType, true).ToList();
        g.Columns.Add(new SheetColumn { Key = "name", Header = "Feldname", Width = 180, Bold = true, CanHide = false, Editable = Ed, Get = r => F(r).Name, Set = (r, v) => v.Length == 0 ? Fail("Feldname erforderlich.") : P("custom_fields", F(r).Id, "name", v, F(r).Name) });
        g.Columns.Add(new SheetColumn
        {
            Key = "type", Header = "Feldtyp", Width = 150, Kind = CellKind.Choice, OptionsOnly = true, Editable = Ed, Options = _ => types.Select(t => t.label).ToList(),
            Get = r => types.FirstOrDefault(t => t.key == F(r).FieldType).label ?? F(r).FieldType,
            Set = async (r, v) => { var k = types.FirstOrDefault(t => t.label == v).key; return k == null ? await Fail("Bitte Feldtyp wählen.") : await P("custom_fields", F(r).Id, "field_type", k, F(r).FieldType); },
        });
        g.Columns.Add(new SheetColumn
        {
            Key = "scope", Header = "Interventionsart", Width = 160, Kind = CellKind.Choice, OptionsOnly = true, Editable = Ed, Options = _ => new[] { "alle" }.Concat(scopes.Select(s => s.Name)).ToList(),
            Get = r => F(r).ScopeId is { } s ? Md.L(s)?.Name : "alle",
            Set = async (r, v) => { long? id = v is "" or "alle" ? null : scopes.FirstOrDefault(s => s.Name == v)?.Id; return await P("custom_fields", F(r).Id, "scope_id", id, F(r).ScopeId); },
        });
        g.Columns.Add(new SheetColumn { Key = "unit", Header = "Einheit", Width = 70, Editable = Ed, Get = r => F(r).Unit, Set = (r, v) => P("custom_fields", F(r).Id, "unit", Nz(v), F(r).Unit) });
        g.Columns.Add(new SheetColumn { Key = "options", Header = "Auswahlwerte (;-getrennt)", Width = 200, Stretch = 1, Editable = Ed, Get = r => F(r).Options, Set = (r, v) => P("custom_fields", F(r).Id, "options", Nz(v), F(r).Options) });
        g.Columns.Add(new SheetColumn { Key = "min", Header = "Min", Width = 60, Kind = CellKind.Number, Editable = Ed, Get = r => F(r).MinValue?.ToString(CultureInfo.CurrentCulture), Set = (r, v) => NumField(F(r), "min_value", v, F(r).MinValue) });
        g.Columns.Add(new SheetColumn { Key = "max", Header = "Max", Width = 60, Kind = CellKind.Number, Editable = Ed, Get = r => F(r).MaxValue?.ToString(CultureInfo.CurrentCulture), Set = (r, v) => NumField(F(r), "max_value", v, F(r).MaxValue) });
        g.Columns.Add(new SheetColumn { Key = "req", Header = "Pflicht", Width = 56, Kind = CellKind.Bool, Editable = Ed, Get = r => F(r).Required ? "ja" : "nein", Set = (r, v) => P("custom_fields", F(r).Id, "required", v == "ja" ? 1L : 0L, F(r).Required ? 1L : 0L) });
        g.Columns.Add(new SheetColumn { Key = "query", Header = "Abfrage", Width = 64, Kind = CellKind.Bool, Editable = Ed, Get = r => F(r).InQuery ? "ja" : "nein", Set = (r, v) => P("custom_fields", F(r).Id, "in_query", v == "ja" ? 1L : 0L, F(r).InQuery ? 1L : 0L), HeaderTip = "In Auswertungen filterbar" });
        g.Columns.Add(new SheetColumn { Key = "export", Header = "Export", Width = 60, Kind = CellKind.Bool, Editable = Ed, Get = r => F(r).InExport ? "ja" : "nein", Set = (r, v) => P("custom_fields", F(r).Id, "in_export", v == "ja" ? 1L : 0L, F(r).InExport ? 1L : 0L) });
        g.Columns.Add(new SheetColumn { Key = "active", Header = "Aktiv", Width = 54, Kind = CellKind.Bool, Editable = Ed, Get = r => F(r).Active ? "ja" : "nein", Set = (r, v) => P("custom_fields", F(r).Id, "active", v == "ja" ? 1L : 0L, F(r).Active ? 1L : 0L) });
        g.LoadPrefs();
        g.RowMuted = r => !F(r).Active;
        void Fill() => g.SetRows(Md.CustomFields.OrderBy(f => f.SortOrder).ThenBy(f => f.Name).ToList());
        Fill();
        AppState.MasterDataChanged += () => { if (g.IsEffectivelyVisible && !g.IsEditing) Fill(); };
        if (CanMd)
        {
            g.NewRowHint = "Neues Datenfeld – Feldname eintippen …";
            g.NewRow = async (colKey, text) =>
            {
                if (colKey != "name") { Toasts.Show("Bitte zuerst den Feldnamen eingeben.", "warn"); return null; }
                var sort = (Md.CustomFields.Select(s => s.SortOrder).DefaultIfEmpty(0).Max() / 10 + 1) * 10;
                var (ok, id) = await Ui.Save(() => Svc.Insert("custom_fields", new() { ["module"] = "intervention", ["name"] = text, ["field_type"] = "text", ["sort_order"] = (long)sort, ["active"] = 1L, ["visible"] = 1L, ["in_query"] = 1L, ["in_export"] = 1L }));
                if (!ok) return null;
                AppState.ReloadMasterData();
                return new CustomField { Id = id, Name = text, SortOrder = sort };
            };
        }
        return Scroll(
            Info("Interventionsspezifische Datenfelder werden in der Termindetailansicht erfasst und stehen in Auswertungen und Exporten zur Verfügung. " +
                 "Felder werden nie gelöscht, sondern deaktiviert, damit historische Werte erhalten bleiben (Pflichtenheft 11.4/20.5)."),
            Group("Individuelle Datenfelder", Icons.FormTextbox, g),
            Group("Interventionsarten", Icons.Needle, LookupGrid(Cat.InterventionType, height: 280)),
            Group("Beteiligungsrollen", Icons.AccountGroup, LookupGrid(Cat.Role, height: 220)));
    }

    static Task<bool> NumField(CustomField f, string field, string v, double? cur)
    {
        if (v.Length == 0) return P("custom_fields", f.Id, field, null, cur);
        return double.TryParse(v.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? P("custom_fields", f.Id, field, d, cur) : Fail("Bitte eine Zahl eingeben.");
    }

    // ================================================================ 7 Material- und Device-Stammdaten

    Control BuildMaterial()
    {
        var can = CanMd || AppState.Can(Perm.MaterialMasterData);
        Product Pr(object r) => (Product)r;
        var g = Grid("set.products", 460);
        g.RowKey = r => Pr(r).Id;
        bool Ed(object _) => can;
        Task<bool> PP(object r, string f, object? v, object? o) => P("products", Pr(r).Id, f, v, o);
        SheetColumn T(string key, string header, double w, Func<Product, string?> get, string field, bool vis = true) =>
            new() { Key = key, Header = header, Width = w, Visible = vis, Editable = Ed, Get = r => get(Pr(r)), Set = (r, v) => PP(r, field, Nz(v), get(Pr(r))) };
        g.Columns.Add(new SheetColumn { Key = "fav", Header = "★", Width = 34, Kind = CellKind.Bool, Editable = Ed, Get = r => Pr(r).Favorite ? "ja" : "nein", Set = (r, v) => PP(r, "favorite", v == "ja" ? 1L : 0L, Pr(r).Favorite ? 1L : 0L), HeaderTip = "Favorit (oben in Auswahllisten)" });
        g.Columns.Add(new SheetColumn { Key = "name", Header = "Produkt", Width = 200, Bold = true, CanHide = false, Editable = Ed, Get = r => Pr(r).Name, Set = (r, v) => v.Length == 0 ? Fail("Produktname erforderlich.") : PP(r, "name", v, Pr(r).Name) });
        g.Columns.Add(new SheetColumn
        {
            Key = "man", Header = "Hersteller", Width = 130, Kind = CellKind.Choice, OptionsOnly = true, Editable = Ed, Options = _ => Planning.Opts(Cat.Manufacturer),
            Get = r => Planning.LookupText(Pr(r).ManufacturerId),
            Set = async (r, v) => { long? id = null; if (v.Length > 0) { var l = Planning.ResolveLookup(Cat.Manufacturer, v); if (l == null) return await Fail("Hersteller nicht gefunden – bitte unten anlegen."); id = l.Id; } return await PP(r, "manufacturer_id", id, Pr(r).ManufacturerId); },
        });
        g.Columns.Add(new SheetColumn
        {
            Key = "cat", Header = "Kategorie", Width = 160, Kind = CellKind.Choice, OptionsOnly = true, Editable = Ed, Options = _ => Planning.Opts(Cat.DeviceCategory),
            Get = r => Planning.LookupText(Pr(r).CategoryId),
            Set = async (r, v) => { long? id = null; if (v.Length > 0) { var l = Planning.ResolveLookup(Cat.DeviceCategory, v); if (l == null) return await Fail("Kategorie nicht gefunden."); id = l.Id; } return await PP(r, "category_id", id, Pr(r).CategoryId); },
        });
        g.Columns.Add(T("model", "Modell", 110, p => p.Model, "model"));
        g.Columns.Add(T("sizes", "Größen", 140, p => p.Sizes, "sizes"));
        g.Columns.Add(T("ref", "REF", 100, p => p.RefNo, "ref_no"));
        g.Columns.Add(T("aliases", "Suchbegriffe/Aliasse", 150, p => p.Aliases, "aliases"));
        g.Columns.Add(T("coating", "Beschichtung", 110, p => p.Coating, "coating", false));
        g.Columns.Add(T("comp", "Material/Zusammensetzung", 140, p => p.Composition, "composition", false));
        g.Columns.Add(T("gen", "Generation", 80, p => p.Generation, "generation", false));
        g.Columns.Add(T("id", "Innendurchm.", 90, p => p.InnerDiameter, "inner_diameter", false));
        g.Columns.Add(T("od", "Außendurchm.", 90, p => p.OuterDiameter, "outer_diameter", false));
        g.Columns.Add(T("props", "Merkmale", 150, p => p.Properties, "properties", false));
        g.Columns.Add(T("notes", "Bemerkungen", 150, p => p.Notes, "notes"));
        g.Columns.Add(new SheetColumn { Key = "active", Header = "Aktiv", Width = 54, Kind = CellKind.Bool, Editable = Ed, Get = r => Pr(r).Active ? "ja" : "nein", Set = (r, v) => PP(r, "active", v == "ja" ? 1L : 0L, Pr(r).Active ? 1L : 0L) });
        g.LoadPrefs();
        g.RowMuted = r => !Pr(r).Active;
        var search = Look.SearchBox("Produkte durchsuchen …", _ => { }, 260);
        void Fill()
        {
            var q = (search.Text ?? "").Trim();
            g.SetRows(Md.Products.Where(p => q.Length == 0 || $"{p.Name} {p.Model} {p.Aliases} {p.RefNo} {Planning.LookupText(p.ManufacturerId)} {Planning.LookupText(p.CategoryId)}".Contains(q, StringComparison.CurrentCultureIgnoreCase))
                .OrderByDescending(p => p.Favorite).ThenBy(p => p.Name).ToList());
        }
        search.TextChanged += (_, _) => Fill();
        Fill();
        AppState.MasterDataChanged += () => { if (g.IsEffectivelyVisible && !g.IsEditing) Fill(); };
        if (can)
        {
            g.NewRowHint = "Neues Produkt – Name eintippen …";
            g.NewRow = async (colKey, text) =>
            {
                if (colKey != "name") { Toasts.Show("Bitte zuerst den Produktnamen eingeben.", "warn"); return null; }
                var (ok, id) = await Ui.Save(() => Svc.Insert("products", new() { ["name"] = text, ["active"] = 1L }));
                if (!ok) return null;
                AppState.ReloadMasterData();
                return new Product { Id = id, Name = text, Active = true };
            };
        }
        return Scroll(
            can ? new Control() : Readonly("Materialstammdaten werden gemeinsam gepflegt."),
            Group("Produkte / Devices", Icons.PackageVariant, g, search),
            Group("Hersteller", Icons.Store, LookupGrid(Cat.Manufacturer, Perm.MaterialMasterData, 240)),
            Group("Device-Kategorien", Icons.ShapeOutline, LookupGrid(Cat.DeviceCategory, Perm.MaterialMasterData, 280)),
            Group("Beschichtungen", Icons.LayersOutline, LookupGrid(Cat.Coating, Perm.MaterialMasterData, 200)),
            Group("Verwendungsstatus", Icons.Flag, LookupGrid(Cat.UsageStatus, Perm.MaterialMasterData, 200)));
    }

    // ================================================================ 8 Wochenplanvorlagen

    Control BuildTemplates()
    {
        var host = new Border();
        var tplList = new ListBox { MinHeight = 200, MaxHeight = 260 };
        WpTemplate? sel = null;
        void FillList()
        {
            var cur = sel?.Id;
            tplList.ItemsSource = Md.Templates.OrderByDescending(t => t.IsDefault).ThenBy(t => t.Name).ToList();
            tplList.SelectedItem = Md.Templates.FirstOrDefault(t => t.Id == cur) ?? Md.Templates.FirstOrDefault(t => t.IsDefault) ?? Md.Templates.FirstOrDefault();
        }
        tplList.SelectionChanged += (_, _) => { sel = tplList.SelectedItem as WpTemplate; host.Child = sel == null ? Info("Keine Vorlage gewählt.") : TemplateRows(sel); };
        var btns = Look.H(8,
            Look.Btn("Kopieren …", Icons.ContentCopy, "secondary", async () =>
            {
                if (sel == null) return;
                var name = await Dialogs.Prompt("Vorlage kopieren", "Name der neuen Vorlage", sel.Name + " (Kopie)");
                if (string.IsNullOrWhiteSpace(name)) return;
                var (ok, _) = await Ui.Save(() => Svc.CopyTemplate(sel.Id, name.Trim()), "Vorlage kopiert.");
                if (ok) AppState.ReloadMasterData();
            }),
            Look.Btn("Als Standard", Icons.Star, "secondary", async () =>
            {
                if (sel == null) return;
                if (await Ui.Save(() => Svc.SetDefaultTemplate(sel.Id), "Standardvorlage festgelegt.")) AppState.ReloadMasterData();
            }),
            Look.Btn("Umbenennen …", Icons.Pencil, "secondary", async () =>
            {
                if (sel == null) return;
                var name = await Dialogs.Prompt("Vorlage umbenennen", "Neuer Name", sel.Name);
                if (string.IsNullOrWhiteSpace(name)) return;
                if (await P("wp_templates", sel.Id, "name", name.Trim(), sel.Name)) AppState.ReloadMasterData();
            }),
            Look.Btn("Löschen …", Icons.Delete, "secondary", async () =>
            {
                if (sel == null) return;
                if (sel.IsDefault) { Toasts.Show("Die Standardvorlage kann nicht gelöscht werden.", "warn"); return; }
                if (!await Dialogs.Confirm("Vorlage löschen", $"Vorlage „{sel.Name}“ löschen? Bereits angelegte Wochen bleiben unverändert erhalten.", "Löschen", true)) return;
                if (await Ui.Save(() => Svc.Delete("wp_templates", sel.Id), "Vorlage gelöscht.")) { sel = null; AppState.ReloadMasterData(); }
            }));
        btns.IsEnabled = CanMd;
        FillList();
        AppState.MasterDataChanged += () => { if (tplList.IsEffectivelyVisible) FillList(); };
        return Scroll(
            Info("Vorlagen legen Zeilen, Gruppen, Farben und Symbole neu angelegter Kalenderwochen fest. Bereits gespeicherte Wochen bleiben bei Vorlagenänderungen unverändert (Archivierung jeder Kalenderwoche). " +
                 "Über den Wochenplan kann die Zeilenstruktur einer einzelnen Woche bei Bedarf durch eine Vorlage ersetzt werden."),
            Group("Vorlagen", Icons.CalendarWeek, new Border { Padding = new Thickness(12), Child = Look.V(10, tplList, btns) }),
            host);
    }

    static Control TemplateRows(WpTemplate t)
    {
        WpRow R(object r) => (WpRow)r;
        var g = Grid("set.tplrows", 480);
        g.RowKey = r => R(r).Id;
        g.AllowSort = false;
        bool Ed(object _) => CanMd;
        Task<bool> PR(object r, string f, object? v, object? o) => P("wp_template_rows", R(r).Id, f, v, o);
        var icons = new[] { "board", "conference", "stethoscope", "bell", "phone", "note", "brain", "needle", "school", "wrench", "calendar" };
        g.Columns.Add(new SheetColumn { Key = "sort", Header = "Pos.", Width = 56, Kind = CellKind.Number, Align = TextAlignment.Right, Editable = Ed, Get = r => R(r).SortOrder.ToString(), Set = (r, v) => int.TryParse(v, out var i) ? PR(r, "sort_order", (long)i, (long)R(r).SortOrder) : Fail("Zahl erwartet.") });
        g.Columns.Add(new SheetColumn { Key = "group", Header = "Gruppe", Width = 150, Editable = Ed, Get = r => R(r).GroupLabel, Set = (r, v) => PR(r, "group_label", Nz(v), R(r).GroupLabel) });
        g.Columns.Add(new SheetColumn { Key = "label", Header = "Zeile", Width = 260, Bold = true, Editable = Ed, Get = r => R(r).Label, Set = (r, v) => v.Length == 0 ? Fail("Zeilenbezeichnung erforderlich.") : PR(r, "label", v, R(r).Label) });
        g.Columns.Add(new SheetColumn { Key = "time", Header = "Zeit", Width = 110, Editable = Ed, Get = r => R(r).TimeText, Set = (r, v) => PR(r, "time_text", Nz(v), R(r).TimeText) });
        g.Columns.Add(new SheetColumn { Key = "color", Header = "Farbe", Width = 90, Editable = Ed, Get = r => R(r).Color, CellBackground = r => Swatch(R(r).Color), Foreground = r => OnSwatch(R(r).Color), Set = (r, v) => ValidColor(v) ? PR(r, "color", Nz(v), R(r).Color) : Fail("Ungültige Farbe.") });
        g.Columns.Add(new SheetColumn { Key = "icon", Header = "Symbol", Width = 100, Kind = CellKind.Choice, Options = _ => icons, Editable = Ed, Get = r => R(r).Icon, Set = (r, v) => PR(r, "icon", Nz(v), R(r).Icon) });
        g.Columns.Add(new SheetColumn { Key = "h", Header = "Min. Höhe", Width = 76, Kind = CellKind.Number, Editable = Ed, Get = r => R(r).MinHeight?.ToString(), Set = (r, v) => v.Length == 0 ? PR(r, "min_height", null, R(r).MinHeight) : int.TryParse(v, out var i) && i is >= 20 and <= 300 ? PR(r, "min_height", (long)i, R(r).MinHeight) : Fail("20–300 Pixel.") });
        g.Columns.Add(new SheetColumn { Key = "key", Header = "Schlüssel", Width = 110, Visible = false, Get = r => R(r).RowKey, HeaderTip = "Stabiler Zeilenschlüssel (Verknüpfung mit Diensten und wiederkehrenden Einträgen)" });
        g.LoadPrefs();
        async Task Load() { var rows = await Ui.Load(() => Svc.GetTemplateRows(t.Id)); if (rows != null) g.SetRows(rows.OrderBy(r => r.SortOrder).ToList()); }
        _ = Load();
        if (CanMd)
        {
            g.NewRowHint = "Neue Zeile – Bezeichnung eintippen …";
            g.NewRow = async (colKey, text) =>
            {
                var cur = g.Rows.OfType<WpRow>().Select(r => r.SortOrder).DefaultIfEmpty(0).Max() + 10;
                var key = "z" + Guid.NewGuid().ToString("N")[..8];
                var vals = new Dictionary<string, object?> { ["template_id"] = t.Id, ["sort_order"] = (long)cur, ["label"] = colKey == "label" ? text : "Neue Zeile", ["row_key"] = key };
                if (colKey == "group") vals["group_label"] = text;
                var (ok, id) = await Ui.Save(() => Svc.Insert("wp_template_rows", vals));
                if (!ok) return null;
                await Load();
                return g.Rows.OfType<WpRow>().FirstOrDefault(r => r.Id == id);
            };
            g.DeleteRowsLabel = "Zeile(n) löschen …";
            g.DeleteRows = async rows =>
            {
                var l = rows.OfType<WpRow>().ToList();
                if (l.Count == 0 || !await Dialogs.Confirm("Zeilen löschen", $"{l.Count} Zeile(n) aus der Vorlage löschen? Bereits angelegte Wochen bleiben unverändert.", "Löschen", true)) return;
                foreach (var x in l) await Ui.Save(() => Svc.Delete("wp_template_rows", x.Id));
                await Load();
            };
        }
        return Group($"Zeilen der Vorlage „{t.Name}“", Icons.FormatListNumbered, g);
    }

    // ================================================================ 9 Dienstplanung

    Control BuildDutyTypes() => Scroll(
        Info("Diensttypen mit Kürzel und Farbe werden in der Dienstplanung als Codes eingetragen. „Exklusiv“: höchstens ein Mitarbeiter je Tag. „Täglich zu besetzen“: fehlende Besetzung wird markiert. " +
             "„Abwesenheit“: Urlaub, Krankheit, Fortbildung – Dienste an solchen Tagen werden als Konflikt angezeigt. Die Übernahme in den Wochenplan erfolgt über die Zeilenzuordnung (Feld „Zusatz“: Zeilenschlüssel)."),
        Group("Diensttypen", Icons.AccountClock, LookupGrid(Cat.DutyType, Perm.DutyEdit, 460)));

    // ================================================================ 12 Druck und Export

    Control BuildPrint() => Scroll(
        Group("Druck", Icons.Printer, new Border
        {
            Padding = new Thickness(14),
            Child = Look.V(0,
                SettingRow("paper", "Papierformat", "A4", "choice", new[] { ("A4", "DIN A4"), ("A3", "DIN A3") }),
                SettingRow("print_logo", "Logo und Klinikbezeichnung", "1", "bool", hint: "Kopfzeile mit Logo auf Ausdrucken und PDF")),
        }),
        Group("Export", Icons.Export, new Border
        {
            Padding = new Thickness(14),
            Child = Look.V(0,
                SettingRow("csv_separator", "CSV-Trennzeichen", ";", "choice", new[] { (";", "Semikolon (Excel, deutsch)"), (",", "Komma"), ("\t", "Tabulator") }),
                SettingRow("export_dir", "Standard-Exportordner", "", hint: "Leer = Dokumente des Benutzers. Exporte mit Patientendaten nur auf freigegebenen Laufwerken speichern.")),
        }),
        Info("Personenbezogene Exporte erfordern die Berechtigung „Personenbezogene Exporte“ und werden im Änderungsprotokoll festgehalten. Wissenschaftliche Exporte erfolgen pseudonymisiert; " +
             "die Zuordnungstabelle verbleibt lokal und getrennt im Datenordner (Unterordner Pseudonyme)."));
}
