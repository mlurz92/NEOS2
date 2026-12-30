using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using NEOS.App.Modules;
using NEOS.App.UI;
using NEOS.Core.Models;
using NEOS.Core.Net;
using NEOS.Core.Sync;
using NEOS.Core.Util;

namespace NEOS.App.Shell;

public sealed class MainWindow : Window
{
    public static MainWindow? Instance { get; private set; }
    private readonly Grid _root = new();
    private readonly Panel _content = new();
    private readonly Panel _dialogHost = new() { IsHitTestVisible = true };
    private readonly StackPanel _toastHost = new() { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 18, 34), Width = 470 };
    private readonly Panel _loginHost = new();
    private readonly StackPanel _nav = new() { Spacing = 1, Margin = new Thickness(0, 10, 0, 0) };
    private readonly List<(string key, Button btn)> _navButtons = new();
    private readonly Dictionary<string, ModuleView> _modules = new();
    private ModuleView? _current;
    private TextBlock _dateText = null!, _userName = null!, _userPos = null!;
    private TextBlock _statusConn = null!, _statusSave = null!, _statusMode = null!;
    private Border _offlineBanner = null!;
    private TextBlock _offlineText = null!;
    private PathIcon _saveIcon = null!;
    private DispatcherTimer? _clock;
    private bool _locked;

    public static Bitmap Asset(string name) => new(AssetLoader.Open(new Uri($"avares://NEOS/Assets/{name}")));

    public MainWindow()
    {
        Instance = this;
        Title = "NEOS – Neuroradiologisches Organisations- und Ressourcen-System";
        Width = 1600; Height = 940; MinWidth = 1100; MinHeight = 680;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        WindowState = WindowState.Maximized;
        Background = Look.PageGradient;
        try { Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://NEOS/Assets/neos.ico"))); } catch { }

        _root.RowDefinitions = new RowDefinitions("Auto,*,Auto");
        _root.ColumnDefinitions = new ColumnDefinitions("Auto,*");
        var header = BuildHeader();
        Grid.SetColumnSpan(header, 2);
        _root.Children.Add(header);
        var side = BuildSidebar();
        Grid.SetRow(side, 1);
        Grid.SetRowSpan(side, 2);
        _root.Children.Add(side);
        var contentWrap = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        _offlineBanner = BuildOfflineBanner();
        contentWrap.Children.Add(_offlineBanner);
        Grid.SetRow(_content, 1);
        _content.Margin = new Thickness(14, 12, 14, 10);
        contentWrap.Children.Add(_content);
        Grid.SetRow(contentWrap, 1); Grid.SetColumn(contentWrap, 1);
        _root.Children.Add(contentWrap);
        var status = BuildStatusBar();
        Grid.SetRow(status, 2); Grid.SetColumn(status, 1);
        _root.Children.Add(status);

        var layers = new Panel();
        layers.Children.Add(_root);
        layers.Children.Add(_loginHost);
        layers.Children.Add(_dialogHost);
        layers.Children.Add(_toastHost);
        Content = layers;
        Dialogs.Host = _dialogHost;
        Toasts.Host = _toastHost;

        AddHandler(KeyDownEvent, OnGlobalKey, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        AddHandler(PointerPressedEvent, (_, _) => AppState.LastActivity = DateTime.Now, Avalonia.Interactivity.RoutingStrategies.Tunnel, true);
        AddHandler(KeyDownEvent, (_, _) => AppState.LastActivity = DateTime.Now, Avalonia.Interactivity.RoutingStrategies.Tunnel, true);
        AppState.DataChanged += ch => { foreach (var m in _modules.Values) m.OnDataChanged(ch); };
        AppState.MasterDataChanged += () => { UpdateHeader(); foreach (var m in _modules.Values) m.OnMasterDataChanged(); };
        AppState.ConnectionChanged += UpdateStatus;
        AppState.SaveStateChanged += UpdateStatus;
        AppState.PeerStatusChanged += UpdateStatus;
        new DispatcherTimer(TimeSpan.FromSeconds(5), DispatcherPriority.Background, (_, _) => { if (AppState.Peer != null) UpdateStatus(); }).Start();
        Opened += async (_, _) => await StartUp();
        Closing += OnClosing;
    }

    // ================================================================ Kopfzeile
    private Control BuildHeader()
    {
        var g = new Grid { Height = 78, ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto,Auto,Auto,Auto") };
        var bg = new Border { Background = Look.HeaderGradient };
        Grid.SetColumnSpan(bg, 7);
        g.Children.Add(bg);
        // dekorative Gehirngrafik im Übergangsbereich
        var brain = new Image { Source = Asset("brain_top.png"), Height = 118, Opacity = 0.42, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, -10, 0, -30), IsHitTestVisible = false };
        Grid.SetColumn(brain, 2);
        brain.RenderTransform = new RotateTransform(90);
        var brainWrap = new Canvas { ClipToBounds = true, IsHitTestVisible = false };
        Grid.SetColumn(brainWrap, 2);
        var brainImg = new Image { Source = Asset("brain_top.png"), Width = 150, Opacity = 0.95 };
        RenderOptions.SetBitmapInterpolationMode(brainImg, BitmapInterpolationMode.HighQuality);
        brainWrap.Children.Add(brainImg);
        brainWrap.SizeChanged += (_, e) => { Canvas.SetLeft(brainImg, Math.Max(0, e.NewSize.Width * 0.30)); Canvas.SetTop(brainImg, -14); };
        g.Children.Add(brainWrap);

        var logo = new Image { Source = Asset("neos_logo_full.png"), Height = 56, Margin = new Thickness(20, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
        RenderOptions.SetBitmapInterpolationMode(logo, BitmapInterpolationMode.HighQuality);
        g.Children.Add(logo);
        var titleBlock = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2, Margin = new Thickness(0, 0, 10, 0) };
        titleBlock.Children.Add(new TextBlock { Text = "Neuroradiologisches Organisations-", FontSize = 15.5, FontWeight = FontWeight.Bold, Foreground = Look.B("#0F2F5E") });
        titleBlock.Children.Add(new TextBlock { Text = "und Ressourcen-System", FontSize = 15.5, FontWeight = FontWeight.Bold, Foreground = Look.B("#0F2F5E") });
        _clinicText = new TextBlock { Text = "Klinik für Neuroradiologie | Klinikum St. Georg Leipzig", FontSize = 12.5, Foreground = Look.B("#1E3F6E"), FontWeight = FontWeight.Medium };
        titleBlock.Children.Add(_clinicText);
        var titleWrap = new Border { BorderBrush = Look.B("#8FA8C8"), BorderThickness = new Thickness(1.5, 0, 0, 0), Padding = new Thickness(12, 0, 0, 0), Margin = new Thickness(0, 14), Child = titleBlock };
        Grid.SetColumn(titleWrap, 1);
        g.Children.Add(titleWrap);

        var slogan = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 22, 0) };
        foreach (var l in new[] { "Effizient planen.", "Sicher behandeln.", "Gemeinsam handeln." })
            slogan.Children.Add(new TextBlock { Text = l, FontSize = 13, FontStyle = FontStyle.Italic, Foreground = Brushes.White, Opacity = 0.95 });
        Grid.SetColumn(slogan, 3);
        g.Children.Add(slogan);

        var dateBlock = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center };
        dateBlock.Children.Add(new PathIcon { Data = Look.Geo(Icons.CalendarMonth), Width = 22, Height = 22, Foreground = Brushes.White });
        var dt = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        dt.Children.Add(new TextBlock { Text = "Heute", FontSize = 12, Foreground = Brushes.White, Opacity = 0.9 });
        _dateText = new TextBlock { FontSize = 13.5, FontWeight = FontWeight.SemiBold, Foreground = Brushes.White };
        dt.Children.Add(_dateText);
        dateBlock.Children.Add(dt);
        var dateWrap = new Border { BorderBrush = new SolidColorBrush(Color.FromArgb(110, 255, 255, 255)), BorderThickness = new Thickness(1, 0, 0, 0), Padding = new Thickness(18, 0), Margin = new Thickness(0, 16), Child = dateBlock };
        Grid.SetColumn(dateWrap, 4);
        g.Children.Add(dateWrap);

        var userBtn = new Button { Background = Brushes.Transparent, BorderThickness = default, Padding = new Thickness(10, 4), Cursor = new Cursor(StandardCursorType.Hand), VerticalAlignment = VerticalAlignment.Center };
        var ub = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        ub.Children.Add(new PathIcon { Data = Look.Geo(Icons.AccountCircle), Width = 30, Height = 30, Foreground = Brushes.White });
        var un = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        _userName = new TextBlock { FontSize = 12.5, FontWeight = FontWeight.SemiBold, Foreground = Brushes.White, MaxWidth = 190 };
        _userPos = new TextBlock { FontSize = 11.5, Foreground = Brushes.White, Opacity = 0.9, MaxWidth = 190 };
        un.Children.Add(_userName); un.Children.Add(_userPos);
        ub.Children.Add(un);
        ub.Children.Add(new PathIcon { Data = Look.Geo(Icons.ChevronDown), Width = 14, Height = 14, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center });
        userBtn.Content = ub;
        userBtn.Click += (_, _) => ShowUserMenu(userBtn);
        var userWrap = new Border { BorderBrush = new SolidColorBrush(Color.FromArgb(110, 255, 255, 255)), BorderThickness = new Thickness(1, 0, 0, 0), Padding = new Thickness(8, 0, 14, 0), Margin = new Thickness(0, 14), Child = userBtn };
        Grid.SetColumn(userWrap, 5);
        g.Children.Add(userWrap);
        var shadow = new Border { Child = g, BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 1, Blur = 6, Color = Color.FromArgb(50, 10, 40, 90) }), ZIndex = 2 };
        return shadow;
    }

    private TextBlock _clinicText = null!;

    private void ShowUserMenu(Control anchor)
    {
        var items = new List<Control>();
        void Add(string h, string icon, Action a)
        {
            var mi = new MenuItem { Header = h, Icon = new PathIcon { Data = Look.Geo(icon), Width = 14, Height = 14 } };
            mi.Click += (_, _) => a();
            items.Add(mi);
        }
        if (AppState.Session != null)
        {
            items.Add(new MenuItem { Header = $"{AppState.Session.DisplayName} ({AppState.Session.Username}) – {Perm.Roles.GetValueOrDefault(AppState.Session.Role).label}", IsEnabled = false });
            items.Add(new Separator());
            Add("Passwort ändern …", Icons.Key, () => _ = ChangePasswordDialog(false));
            Add("Bildschirm sperren (Strg+L)", Icons.Lock, Lock);
            Add("Abmelden", Icons.Logout, () => _ = Logout());
            items.Add(new Separator());
        }
        Add("Tastaturkürzel", Icons.HelpCircleOutline, ShowShortcuts);
        Add("Über NEOS / Versionsinformationen", Icons.InformationOutline, () => _ = Dialogs.Message("Über NEOS", AboutText()));
        new ContextMenu { ItemsSource = items, Placement = PlacementMode.BottomEdgeAlignedRight }.Open(anchor);
    }

    public static string AboutText() =>
        $"NEOS – Neuroradiologisches Organisations- und Ressourcen-System\nVersion {typeof(MainWindow).Assembly.GetName().Version?.ToString(3)}\n" +
        "Klinik für Neuroradiologie · Klinikum St. Georg Leipzig\n\n" +
        $"Betriebsart: {(AppState.Peer != null ? $"Dezentraler Peer-Betrieb – Client „{AppState.Peer.Name}“, Port {AppState.Peer.Port} (TLS 1.2/1.3, gegenseitige Geräteauthentifizierung)" : "Einzelplatzbetrieb ohne Peer-Netz")}\n" +
        $"Lokale Datenbank: {Path.Combine(AppConfig.DataDirectory, "neos.db")}\n" +
        $".NET {Environment.Version} · {System.Runtime.InteropServices.RuntimeInformation.OSDescription}\n\n" +
        "Keine Internetverbindung, keine Cloud, keine Telemetrie.\nIcons: Material Design Icons (Apache License 2.0). Schrift: Inter (SIL Open Font License).\n\n" +
        (AppState.Md.Setting("data_mode", "test") == "test" ? "Datenbestand: TESTBETRIEB – ausschließlich fiktive Patientendaten." : "Datenbestand: Produktivbetrieb im Kliniknetz (Freigabe durch die Klinik-IT).");

    private void ShowShortcuts() => _ = Dialogs.Message("Tastaturkürzel",
        "Tabellen (wie Excel)\n" +
        "  Zelle anklicken und tippen – sofortige Eingabe, Speichern automatisch\n" +
        "  Enter / Tab / Pfeiltasten – Eingabe übernehmen und weiter\n" +
        "  F2 – Zelle bearbeiten · Esc – Eingabe verwerfen\n" +
        "  Alt+↓ oder F4 – Auswahlliste öffnen\n" +
        "  Alt+Enter – Zeilenumbruch (Wochenplan, Bemerkungen)\n" +
        "  Strg+C / Strg+V – Kopieren / Einfügen (auch mehrere Zellen, kompatibel zu Excel)\n" +
        "  Entf – Zellinhalt löschen · Strg+Entf – Zeile löschen (mit Sicherheitsabfrage)\n" +
        "  Strg+Z / Strg+Y – Rückgängig / Wiederholen\n" +
        "  Strg+Enter oder Doppelklick auf Patient – Details öffnen\n" +
        "  Ziehen am linken Zeilenrand – Termin auf anderen Bereich/Tag verschieben (Strg = kopieren)\n\n" +
        "Allgemein\n" +
        "  Strg+1 … Strg+9, Strg+0 – Module wechseln\n" +
        "  Strg+N – Neuer Eintrag · Strg+F – Suche · Strg+P – Drucken/PDF\n" +
        "  F5 – Aktualisieren · Strg+L – Bildschirm sperren\n" +
        "  Alt+← / Alt+→ – vorheriger / nächster Tag bzw. Zeitraum", Icons.HelpCircleOutline);

    // ================================================================ Navigation
    public static readonly (string key, string label, string icon)[] NavItems =
    {
        ("overview", "Übersicht", Icons.Home),
        ("day", "Tagesplanung", Icons.CalendarToday),
        ("month", "Monatsplanung", Icons.CalendarMonth),
        ("interventions", "Interventionen", Icons.Needle),
        ("patients", "Patienten", Icons.Account),
        ("consents", "Aufklärungen", Icons.ShieldCheckOutline),
        ("weekplan", "Wochenplan", Icons.CalendarWeek),
        ("duties", "Dienstplanung", Icons.ClockOutline),
        ("tasks", "Aufgaben", Icons.CheckboxMarkedOutline),
        ("analysis", "Auswertungen", Icons.ChartLine),
        ("settings", "Einstellungen", Icons.Cog),
    };

    private Control BuildSidebar()
    {
        var g = new Grid { Width = 206, RowDefinitions = new RowDefinitions("Auto,*,Auto") };
        var bg = new Border { Background = Look.SidebarGradient };
        Grid.SetRowSpan(bg, 3);
        g.Children.Add(bg);
        foreach (var (key, label, icon) in NavItems)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 13 };
            sp.Children.Add(new PathIcon { Data = Look.Geo(icon), Width = 18, Height = 18, Foreground = Brushes.White });
            sp.Children.Add(new TextBlock { Text = label, FontSize = 13.5, FontWeight = FontWeight.Medium, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center });
            var b = new Button { Content = sp };
            b.Classes.Add("nav");
            var k = key;
            b.Click += async (_, _) => await Navigate(k);
            ToolTip.SetTip(b, $"{label} (Strg+{(Array.FindIndex(NavItems, n => n.key == k) + 1) % 10})");
            _navButtons.Add((key, b));
            _nav.Children.Add(b);
        }
        _navIndicator = new Border
        {
            Background = Look.B("#2C67B5"), CornerRadius = new CornerRadius(7), Margin = new Thickness(8, 0), VerticalAlignment = VerticalAlignment.Top,
            IsHitTestVisible = false, Opacity = 0,
            BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 2, Blur = 8, Color = Color.FromArgb(70, 0, 10, 40) }),
            Child = new Border { Width = 3, CornerRadius = new CornerRadius(2), Background = Look.B("#9CC8FF"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8) },
        };
        var navHost = new Panel { Children = { _navIndicator, _nav } };
        _nav.LayoutUpdated += (_, _) => UpdateNavIndicator(false);
        g.Children.Add(navHost);
        var brain = new Image { Source = Asset("brain_glow.png"), Width = 178, Opacity = 1, Margin = new Thickness(8, 0, 8, 18), VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false };
        RenderOptions.SetBitmapInterpolationMode(brain, BitmapInterpolationMode.HighQuality);
        Grid.SetRow(brain, 2);
        g.Children.Add(brain);
        return g;
    }

    private Border _navIndicator = null!;
    private string? _activeNav;
    private double _indY = double.NaN, _indH = double.NaN;
    private int _navSeq;

    /// <summary>Positioniert den Auswahlbalken der Navigation (gleitend beim Modulwechsel).</summary>
    private void UpdateNavIndicator(bool animate)
    {
        var b = _navButtons.FirstOrDefault(x => x.key == _activeNav).btn;
        if (b == null || !b.IsVisible || b.Bounds.Height <= 0) { if (_navIndicator.Opacity != 0) _navIndicator.Opacity = 0; return; }
        var y = _nav.Margin.Top + b.Bounds.Y;
        var h = b.Bounds.Height;
        if (Math.Abs(y - _indY) < 0.5 && Math.Abs(h - _indH) < 0.5 && _navIndicator.Opacity > 0) return;
        bool first = double.IsNaN(_indY) || _navIndicator.Opacity == 0;
        _indY = y; _indH = h;
        _navIndicator.Height = h;
        Anim.MoveY(_navIndicator, y, animate && !first);
        _navIndicator.Opacity = 1;
    }

    public async Task Navigate(string key, DateOnly? date = null)
    {
        if (AppState.Session == null) return;
        if (!ModuleAllowed(key, AppState.Session)) { Toasts.Show("Für dieses Modul fehlt die Berechtigung.", "warn"); return; }
        var seq = ++_navSeq;
        _activeNav = key;
        foreach (var (k, b) in _navButtons) b.Classes.Set("active", k == key);
        UpdateNavIndicator(true);
        bool isNew = !_modules.TryGetValue(key, out var m);
        if (isNew)
        {
            // Navigation sofort sichtbar reagieren lassen, bevor das Modul aufgebaut wird
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            if (seq != _navSeq) return;
            if (_modules.TryGetValue(key, out var existing)) { m = existing; isNew = false; }
        }
        if (m == null)
        {
            m = key switch
            {
                "overview" => new OverviewModule(),
                "day" => new DayModule(),
                "month" => new MonthModule(),
                "interventions" => new InterventionsModule(),
                "patients" => new PatientsModule(),
                "consents" => new ConsentsModule(),
                "weekplan" => new WeekplanModule(),
                "duties" => new DutiesModule(),
                "tasks" => new TasksModule(),
                "analysis" => new AnalysisModule(),
                "settings" => new SettingsModule(),
                _ => throw new ArgumentException(key)
            };
            _modules[key] = m;
        }
        var old = _current;
        if (old == m)
        {
            try { if (date is { } d0) m.OnNavigateDate(d0); await m.Show(); }
            catch (Exception ex) { ErrorLog.Write("Modul " + key, ex); }
            return;
        }
        _current = m;
        // Module bleiben im visuellen Baum (nur ein-/ausgeblendet) – kein erneuter Aufbau beim Wechsel
        if (!_content.Children.Contains(m)) _content.Children.Add(m);
        if (old != null)
        {
            old.Hide();
            old.IsHitTestVisible = false;
            old.ZIndex = 0;
            var o = old;
            Anim.FadeOut(o, 110, () => { if (_current != o) o.IsVisible = false; o.IsHitTestVisible = true; });
        }
        m.ZIndex = 1;
        m.Opacity = 0;
        m.IsVisible = true;
        m.IsHitTestVisible = true;
        Task load;
        try
        {
            if (date is { } d) m.OnNavigateDate(d);
            load = m.Show();
        }
        catch (Exception ex) { load = Task.FromException(ex); }
        // Beim ersten Öffnen kurz auf die Daten warten, damit nicht eine leere Ansicht aufblitzt
        if (isNew) await Task.WhenAny(load, Task.Delay(320));
        if (seq == _navSeq || _current == m) Anim.FadeIn(m, 10, 230);
        try { await load; }
        catch (Exception ex)
        {
            ErrorLog.Write("Modul " + key, ex);
            Toasts.Show("Das Modul konnte nicht vollständig geladen werden: " + Ui.Msg(ex), "error");
        }
    }

    public T? GetModule<T>() where T : ModuleView => _modules.Values.OfType<T>().FirstOrDefault();

    private async void OnGlobalKey(object? sender, KeyEventArgs e)
    {
        if (_locked || AppState.Session == null || _dialogHost.Children.Count > 0) return;
        bool ctrl = (e.KeyModifiers & KeyModifiers.Control) != 0;
        bool alt = (e.KeyModifiers & KeyModifiers.Alt) != 0;
        if (ctrl && e.Key >= Key.D0 && e.Key <= Key.D9 && (e.KeyModifiers & KeyModifiers.Shift) == 0)
        {
            int idx = e.Key == Key.D0 ? 9 : e.Key - Key.D1;
            if (idx < NavItems.Length) { e.Handled = true; await Navigate(NavItems[idx].key); }
            return;
        }
        if (ctrl && e.Key == Key.L) { e.Handled = true; Lock(); return; }
        if (e.Key == Key.F5) { e.Handled = true; if (_current != null) await _current.Reload(); return; }
        if (FocusManager?.GetFocusedElement() is TextBox) return;
        if (ctrl && e.Key == Key.N) { e.Handled = true; _current?.OnNew(); }
        else if (ctrl && e.Key == Key.P) { e.Handled = true; _current?.OnPrint(); }
        else if (ctrl && e.Key == Key.F) { e.Handled = true; _current?.FocusSearch(); }
        else if (ctrl && e.Key == Key.Z && FocusManager?.GetFocusedElement() is not SheetGrid) { e.Handled = true; await UndoManager.Undo(); }
        else if (ctrl && e.Key == Key.Y && FocusManager?.GetFocusedElement() is not SheetGrid) { e.Handled = true; await UndoManager.Redo(); }
        else if (alt && (e.Key == Key.Left || e.Key == Key.Right) && _current is IDateNavigable dn) { e.Handled = true; dn.Step(e.Key == Key.Left ? -1 : 1); }
    }

    // ================================================================ Statusleiste
    private Control BuildStatusBar()
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Margin = new Thickness(14, 0, 14, 4), Height = 24 };
        _statusConn = new TextBlock { FontSize = 11.5, Foreground = Look.MutedBrush, VerticalAlignment = VerticalAlignment.Center };
        var left = Look.H(6, new PathIcon { Data = Look.Geo(Icons.Database), Width = 13, Height = 13, Foreground = Look.MutedBrush }, _statusConn);
        g.Children.Add(left);
        _saveIcon = new PathIcon { Data = Look.Geo(Icons.CheckCircle), Width = 13, Height = 13, Foreground = Look.B(Look.Ok) };
        _statusSave = new TextBlock { FontSize = 11.5, Foreground = Look.MutedBrush, VerticalAlignment = VerticalAlignment.Center };
        var mid = Look.H(6, _saveIcon, _statusSave);
        mid.HorizontalAlignment = HorizontalAlignment.Center;
        Grid.SetColumn(mid, 1); g.Children.Add(mid);
        _statusMode = new TextBlock { FontSize = 11.5, Foreground = Look.MutedBrush, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(_statusMode, 2); g.Children.Add(_statusMode);
        return g;
    }

    private Border BuildOfflineBanner()
    {
        _offlineText = new TextBlock { Foreground = Brushes.White, FontSize = 13, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
        var retry = Look.Btn("Erneut verbinden", Icons.Refresh, "secondary", async () => await AppState.PollOnce());
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        g.Children.Add(new PathIcon { Data = Look.Geo(Icons.LanDisconnect), Width = 20, Height = 20, Foreground = Brushes.White, Margin = new Thickness(0, 0, 12, 0) });
        Grid.SetColumn(_offlineText, 1); g.Children.Add(_offlineText);
        Grid.SetColumn(retry, 2); g.Children.Add(retry);
        return new Border { Background = Look.B("#C62828"), Padding = new Thickness(16, 8), Child = g, IsVisible = false, Margin = new Thickness(14, 10, 14, 0), CornerRadius = new CornerRadius(8) };
    }

    private void UpdateStatus()
    {
        Dispatcher.UIThread.Post(() =>
        {
            var cfg = AppConfig.Current;
            _statusConn.Text = PeerStatusText();
            _statusConn.Foreground = PeerStatusWarn() ? Look.B("#B86E00") : Look.MutedBrush;
            _offlineBanner.IsVisible = !AppState.Online;
            _offlineText.Text = "Lokale Datenbank nicht verfügbar: " + (AppState.OfflineReason ?? "") + " – Eingaben werden erst nach Wiederherstellung der Verbindung gespeichert; nicht gespeicherte Änderungen werden nicht als gespeichert angezeigt.";
            if (AppState.PendingSaves > 0)
            {
                _statusSave.Text = "Speichere …"; _saveIcon.Data = Look.Geo(Icons.TimerSand); _saveIcon.Foreground = Look.BlueBrush;
                _statusSave.Foreground = Look.BlueBrush;
            }
            else if (AppState.LastSaveError != null)
            {
                _statusSave.Text = "Letzte Änderung NICHT gespeichert: " + AppState.LastSaveError; _saveIcon.Data = Look.Geo(Icons.AlertCircle); _saveIcon.Foreground = Look.B(Look.Danger);
                _statusSave.Foreground = Look.B(Look.Danger);
            }
            else
            {
                _statusSave.Text = AppState.LastSaved is { } t ? $"Alle Änderungen gespeichert · {t:HH:mm:ss}" : "Automatische Speicherung aktiv";
                _saveIcon.Data = Look.Geo(Icons.CheckCircle); _saveIcon.Foreground = Look.B(Look.Ok);
                _statusSave.Foreground = Look.MutedBrush;
            }
            var test = AppState.Md.Setting("data_mode", "test") == "test";
            _statusMode.Text = $"NEOS {typeof(MainWindow).Assembly.GetName().Version?.ToString(3)}" + (test ? " · TESTBETRIEB – nur fiktive Patientendaten" : "");
            _statusMode.Foreground = test ? Look.B("#B86E00") : Look.MutedBrush;
        });
    }

    private void UpdateHeader()
    {
        _dateText.Text = $"{DateUtil.WeekdayShort(DateUtil.Today)}, {DateTime.Now.ToString("d. MMMM yyyy", DateUtil.De)}";
        if (AppState.Session != null)
        {
            _userName.Text = AppState.Session.DisplayName;
            _userPos.Text = AppState.Session.Position ?? Perm.Roles.GetValueOrDefault(AppState.Session.Role).label ?? "";
            _clinicText.Text = $"{AppState.Md.Setting("clinic_name", "Klinik für Neuroradiologie")} | {AppState.Md.Setting("hospital", "Klinikum St. Georg Leipzig")}";
        }
        else { _userName.Text = "Nicht angemeldet"; _userPos.Text = ""; }
    }

    // ================================================================ Start, Anmeldung, Sperre
    private async Task StartUp()
    {
        UpdateHeader();
        ShowBusy("NEOS wird gestartet …");
        var cfg = AppConfig.Current;
        if (!await FirstRunSetup(cfg)) { Close(); return; }
        Exception? err = null;
        await Task.Run(() => { try { AppState.Connect(cfg); } catch (Exception ex) { err = ex; } });
        if (err != null)
        {
            if (err is not NeosException) ErrorLog.Write("Verbindungsaufbau", err);
            ShowLogin(Ui.Msg(err), connectionProblem: true);
            return;
        }
        // Windows-Anmeldung: nur mit Domänenkonto. Ein lokales Windows-Konto gleichen Namens (Domäne = PC-Name) wird nicht
        // akzeptiert, da es auf jedem Rechner beliebig angelegt werden könnte.
        if (!string.Equals(Environment.UserDomainName, Environment.MachineName, StringComparison.OrdinalIgnoreCase))
        {
            var s = await Task.Run(() => { try { return AppState.Svc.LoginWindows(Environment.UserName); } catch { return null; } });
            if (s != null) { await CompleteLogin(s); return; }
        }
        ShowLogin(null, false);
        await ShowInitialCredentials();
        if (_joinHint)
        {
            _joinHint = false;
            await Dialogs.Message("Nächster Schritt: Netz beitreten",
                "1. Mit dem soeben angezeigten Administrator-Zugang anmelden.\n" +
                "2. Einstellungen › Datenbank und Peer-Synchronisation › „Bestehendem Netz beitreten“ wählen.\n" +
                "3. PC-Namen eines laufenden NEOS-Clients eingeben (z. B. NR-ARZT-01), Fingerabdruck abrufen und mit der Anzeige am anderen Rechner vergleichen.\n" +
                "4. Am anderen Rechner diesen Rechner („" + Environment.MachineName + "“) eintragen. Danach wird der vollständige Datenbestand übernommen und NEOS neu gestartet.");
        }
    }

    /// <summary>
    /// Ersteinrichtung auf einem neuen Gerät (noch keine Datenbank): Wahl der Betriebsart. Produktivbetrieb legt eine leere Datenbank
    /// nur mit Administrator an (Personal, Benutzer und Stammdaten pflegt die Klinik); Beitritt zu einem bestehenden NEOS-Netz übernimmt
    /// anschließend den vollständigen Datenbestand eines eingetragenen Clients; der Schulungsbestand enthält ausschließlich fiktive Daten.
    /// </summary>
    private async Task<bool> FirstRunSetup(AppConfig cfg)
    {
        var dir = AppConfig.DataDirectory;
        if (cfg.SetupDone || File.Exists(Path.Combine(dir, "neos.db")) || File.Exists(Path.Combine(dir, "beitritt.db"))) return true;
        _loginHost.Children.Clear();
        _loginHost.Children.Add(new Grid { Background = Look.PageGradient });
        RadioButton Opt(string title, string text, bool check)
        {
            var rb = new RadioButton { GroupName = "mode", IsChecked = check, Margin = new Thickness(0, 2), Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand) };
            rb.Content = Look.V(2, new TextBlock { Text = title, FontWeight = FontWeight.SemiBold, FontSize = 14 },
                new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Foreground = Look.MutedBrush, FontSize = 12, MaxWidth = 520 });
            return rb;
        }
        var prod = Opt("Neues NEOS-Netz – Produktivbetrieb", "Erster Rechner der Klinik: leere Datenbank, nur Administrator-Zugang. Personal, Benutzer und Stammdaten werden anschließend gepflegt; weitere Rechner werden per PC-Name eingetragen.", true);
        var join = Opt("Bestehendem NEOS-Netz beitreten – Produktivbetrieb", "Weiterer Rechner: nach Anmeldung mit dem lokalen Administrator unter Einstellungen › Datenbank und Peer-Synchronisation › Netz beitreten den PC-Namen eines vorhandenen Clients angeben; dessen Datenbestand wird vollständig übernommen.", false);
        var test = Opt("Schulungs-/Testbestand", "Getrennter Übungsbestand mit ausschließlich fiktiven Patienten, Mitarbeitern und Testbenutzern. Nicht für Patientendaten verwenden.", false);
        var info = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12, Foreground = Look.MutedBrush,
            Text = $"Gerät: {Environment.MachineName}  ·  Datenordner: {dir}\nDie Wahl gilt für diesen Datenordner. Test- und Produktivbestand bleiben getrennt (eigener Programm-/Datenordner)." };
        var r = await Dialogs.Show("NEOS einrichten", Look.V(12, new TextBlock { Text = "Wie soll NEOS auf diesem Rechner betrieben werden?", FontSize = 15, FontWeight = FontWeight.SemiBold }, prod, join, test, info),
            new[] { ("cancel", "Beenden", "secondary"), ("ok", "Einrichten", "primary") }, 640, Icons.ServerNetwork);
        if (r != "ok") return false;
        var demo = test.IsChecked == true;
        cfg.DemoDataOnFirstStart = demo;
        cfg.TestUsersOnFirstStart = demo;
        cfg.SetupDone = true;
        try { cfg.Save(); }
        catch (Exception ex) { await Dialogs.Message("Speichern nicht möglich", "NEOS.config.json konnte nicht geschrieben werden: " + ex.Message); return false; }
        _joinHint = join.IsChecked == true;
        return true;
    }
    private bool _joinHint;

    /// <summary>Einmalige Anzeige der beim Erststart zufällig erzeugten Zugangsdaten (nicht im Quellcode hinterlegt, nirgends gespeichert).</summary>
    private async Task ShowInitialCredentials()
    {
        var creds = NEOS.Core.Data.Seed.LastCredentials.ToList();
        if (creds.Count == 0) return;
        NEOS.Core.Data.Seed.LastCredentials.Clear();
        var text = string.Join("\n", creds.GroupBy(c => c.password).Select(g => $"{string.Join(", ", g.Select(c => c.user))}:  {g.Key}{(g.Any(c => c.mustChange) ? "   (Änderung bei erster Anmeldung erforderlich)" : "   (fiktive Testbenutzer)")}"));
        var box = new SelectableTextBlock { Text = text, FontFamily = new Avalonia.Media.FontFamily("Consolas, Cascadia Mono, monospace"), FontSize = 13, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        var info = new TextBlock
        {
            TextWrapping = Avalonia.Media.TextWrapping.Wrap, FontSize = 12.5,
            Text = "Die Datenbank wurde neu angelegt. Die folgenden Erststart-Zugangsdaten wurden zufällig erzeugt und werden NUR JETZT angezeigt. Bitte sicher notieren bzw. an die zuständige Person übergeben. Das Administratorpasswort muss bei der ersten Anmeldung geändert werden.",
        };
        var copy = Look.Btn("In Zwischenablage kopieren", Icons.ContentCopy, "secondary", async () => { if (Clipboard != null) { await Clipboard.SetTextAsync(text); Toasts.Show("Kopiert – Zwischenablage nach Übertragung leeren.", "ok"); } });
        await Dialogs.Show("Erststart – Zugangsdaten", Look.V(12, info, new Border { Background = Look.B("#F4F8FD"), Padding = new Avalonia.Thickness(12), CornerRadius = new Avalonia.CornerRadius(6), Child = box }, copy),
            new[] { ("ok", "Notiert", "primary") }, 620, Icons.Key);
    }

    private void ShowBusy(string text)
    {
        _loginHost.Children.Clear();
        var p = new Grid { Background = Look.PageGradient };
        var sp = Look.V(18);
        sp.HorizontalAlignment = HorizontalAlignment.Center; sp.VerticalAlignment = VerticalAlignment.Center;
        sp.Children.Add(new Image { Source = Asset("neos_logo_full.png"), Height = 110 });
        sp.Children.Add(new ProgressBar { IsIndeterminate = true, Width = 260 });
        sp.Children.Add(new TextBlock { Text = text, HorizontalAlignment = HorizontalAlignment.Center, Foreground = Look.MutedBrush });
        p.Children.Add(sp);
        _loginHost.Children.Add(p);
    }

    public void ShowLogin(string? message, bool connectionProblem, string? lockedUser = null)
    {
        _loginHost.Children.Clear();
        var bg = new Grid { Background = lockedUser != null ? new SolidColorBrush(Color.FromArgb(235, 8, 28, 60)) : Look.SidebarGradient };
        var glow = new Image { Source = Asset("brain_glow.png"), Width = 620, Opacity = 0.16, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, -90, -120), IsHitTestVisible = false };
        bg.Children.Add(glow);
        var form = new StackPanel { Spacing = 12, Width = 360 };
        form.Children.Add(new Image { Source = Asset("neos_logo_full.png"), Height = 92, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 4) });
        form.Children.Add(new TextBlock { Text = "Neuroradiologisches Organisations- und Ressourcen-System", FontSize = 13.5, FontWeight = FontWeight.SemiBold, Foreground = Look.B("#0F2F5E"), HorizontalAlignment = HorizontalAlignment.Center, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center });
        if (lockedUser != null)
            form.Children.Add(new TextBlock { Text = $"Bildschirm gesperrt – Anmeldung von {lockedUser} erforderlich.", Foreground = Look.MutedBrush, HorizontalAlignment = HorizontalAlignment.Center, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center });
        var user = new TextBox { Watermark = "Benutzername", Text = lockedUser ?? Prefs.Get("last_user") ?? LastUser(), IsEnabled = lockedUser == null };
        user.InnerLeftContent = new PathIcon { Data = Look.Geo(Icons.Account), Width = 15, Height = 15, Margin = new Thickness(10, 0, 0, 0), Foreground = Look.MutedBrush };
        var pw = new TextBox { Watermark = "Passwort", PasswordChar = '•', RevealPassword = false };
        pw.InnerLeftContent = new PathIcon { Data = Look.Geo(Icons.Key), Width = 15, Height = 15, Margin = new Thickness(10, 0, 0, 0), Foreground = Look.MutedBrush };
        var msg = new TextBlock { Text = message ?? "", Foreground = Look.B(Look.Danger), TextWrapping = TextWrapping.Wrap, IsVisible = message != null, FontSize = 12.5, TextTrimming = TextTrimming.None };
        var btn = Look.Btn("Anmelden", Icons.Logout, "primary");
        btn.HorizontalAlignment = HorizontalAlignment.Stretch; btn.HorizontalContentAlignment = HorizontalAlignment.Center; btn.MinHeight = 38;
        var busy = new ProgressBar { IsIndeterminate = true, IsVisible = false };
        async Task DoLogin()
        {
            msg.IsVisible = false;
            if (string.IsNullOrWhiteSpace(user.Text) || string.IsNullOrEmpty(pw.Text)) { msg.Text = "Bitte Benutzername und Passwort eingeben."; msg.IsVisible = true; return; }
            btn.IsEnabled = false; busy.IsVisible = true;
            SessionInfo? s = null; Exception? err = null;
            var u = user.Text!.Trim(); var p = pw.Text!;
            await Task.Run(() => { try { s = AppState.Svc.Login(u, p); } catch (Exception ex) { err = ex; } });
            btn.IsEnabled = true; busy.IsVisible = false;
            if (err != null || s == null) { msg.Text = err != null ? Ui.Msg(err) : "Anmeldung fehlgeschlagen."; msg.IsVisible = true; pw.Text = ""; pw.Focus(); return; }
            if (lockedUser != null && !string.Equals(s.Username, lockedUser, StringComparison.OrdinalIgnoreCase)) { msg.Text = "Bitte als gesperrter Benutzer anmelden oder abmelden."; msg.IsVisible = true; return; }
            try { File.WriteAllText(Path.Combine(AppConfig.DataDirectory, "letzter_benutzer.txt"), s.Username); } catch { }
            if (lockedUser != null) { AppState.Session = s; _locked = false; _loginHost.Children.Clear(); AppState.LastActivity = DateTime.Now; return; }
            await CompleteLogin(s);
        }
        btn.Click += async (_, _) => await DoLogin();
        pw.KeyDown += async (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; await DoLogin(); } };
        user.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; pw.Focus(); } };
        if (!connectionProblem)
        {
            form.Children.Add(user); form.Children.Add(pw); form.Children.Add(msg); form.Children.Add(btn); form.Children.Add(busy);
        }
        else
        {
            form.Children.Add(new TextBlock { Text = "Verbindung zum Datenbestand nicht möglich", FontWeight = FontWeight.Bold, FontSize = 15, Foreground = Look.B(Look.Danger), HorizontalAlignment = HorizontalAlignment.Center });
            form.Children.Add(msg);
            form.Children.Add(Look.Btn("Erneut versuchen", Icons.Refresh, "primary", async () => await StartUp()));
        }
        if (lockedUser != null)
            form.Children.Add(Look.Btn("Abmelden", Icons.Logout, "ghost", async () => { _locked = false; await Logout(); }));
        else
        {
            var conn = Look.Btn("Gerät und Peer-Netz …", Icons.ServerNetwork, "ghost", async () => await ConnectionDialog());
            conn.HorizontalAlignment = HorizontalAlignment.Center;
            form.Children.Add(conn);
            var cfg = AppConfig.Current;
            form.Children.Add(new TextBlock
            {
                Text = AppState.Peer != null ? $"Peer-Betrieb · Client „{AppState.Peer.Name}“ · Port {AppState.Peer.Port}" : "Einzelplatzbetrieb · vollständige lokale Datenbank im Programmordner",
                FontSize = 11.5, Foreground = Look.MutedBrush, HorizontalAlignment = HorizontalAlignment.Center, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center
            });
        }
        var card = new Border
        {
            Background = Brushes.White, CornerRadius = new CornerRadius(14), Padding = new Thickness(34, 28), Child = form,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 10, Blur = 50, Color = Color.FromArgb(120, 0, 10, 40) }),
        };
        bg.Children.Add(card);
        var foot = new TextBlock { Text = "Klinik für Neuroradiologie · Klinikum St. Georg Leipzig · Lokale Datenverarbeitung ohne Cloud und Telemetrie", Foreground = Brushes.White, Opacity = 0.7, FontSize = 11.5, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 16) };
        bg.Children.Add(foot);
        _loginHost.Children.Add(bg);
        Dispatcher.UIThread.Post(() => { if (string.IsNullOrEmpty(user.Text)) user.Focus(); else pw.Focus(); }, DispatcherPriority.Loaded);
    }

    private static string? LastUser()
    {
        try { var f = Path.Combine(AppConfig.DataDirectory, "letzter_benutzer.txt"); return File.Exists(f) ? File.ReadAllText(f).Trim() : null; } catch { return null; }
    }

    /// <summary>Patientenbezogene Module nur mit Recht „Patientenbezogene Planungsdaten einsehen“, Auswertungen nur mit Auswertungsrecht.</summary>
    public static bool ModuleAllowed(string key, SessionInfo s) => key switch
    {
        "overview" or "day" or "month" or "interventions" or "patients" or "consents" => s.Can(Perm.PatientsView),
        "analysis" => s.Can(Perm.Analysis),
        _ => true,
    };

    private async Task CompleteLogin(SessionInfo s)
    {
        ShowBusy("Daten werden geladen …");
        Exception? err = null;
        await Task.Run(() => { try { AppState.AfterLogin(s); } catch (Exception ex) { err = ex; } });
        if (err != null) { ShowLogin(Ui.Msg(err), false); return; }
        if (s.MustChangePassword)
        {
            _loginHost.Children.Clear();
            var ok = await ChangePasswordDialog(true);
            if (!ok) { await Logout(); return; }
        }
        _loginHost.Children.Clear();
        UpdateHeader(); UpdateStatus();
        AppState.StartPolling();
        StartClock();
        Anim.Enabled = Prefs.Get("ui.animations") != "0";
        _ = Task.Run(Exporter.CleanupTemp);
        foreach (var (k, b) in _navButtons) b.IsVisible = ModuleAllowed(k, s);
        var start = AppState.Md.Setting("default_view", "overview");
        if (!NavItems.Any(n => n.key == start) || !ModuleAllowed(start, s))
            start = NavItems.Select(n => n.key).FirstOrDefault(k => ModuleAllowed(k, s)) ?? "settings";
        await Navigate(start);
        await TasksModule.NotifyDue();
        if (AppState.SnapshotInstalled != null)
            Toasts.Show("Beitritt abgeschlossen: vollständige Datenkopie übernommen. Die vorherige lokale Datenbank wurde gesichert.", "ok");
    }

    private void StartClock()
    {
        _clock?.Stop();
        _clock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
        _clock.Tick += (_, _) =>
        {
            UpdateHeader();
            var mins = int.TryParse(AppState.Md.Setting("autolock_minutes", "30"), out var m) ? m : 30;
            if (mins > 0 && !_locked && AppState.Session != null && DateTime.Now - AppState.LastActivity > TimeSpan.FromMinutes(mins)) Lock();
        };
        _clock.Start();
    }

    public void Lock()
    {
        if (AppState.Session == null || _locked) return;
        _locked = true;
        foreach (var g in this.GetSelfAndVisualDescendants().OfType<SheetGrid>()) if (g.IsEditing) _ = g.CommitEdit(0, 0, keepFocus: false);
        ShowLogin(null, false, AppState.Session.Username);
    }

    public void SessionExpired()
    {
        if (AppState.Session == null || _locked) return;
        _locked = true;
        ShowLogin("Die Sitzung ist abgelaufen. Bitte erneut anmelden.", false, AppState.Session.Username);
    }

    /// <summary>Datenbestand neu öffnen (nach Beitritt, Wiederherstellung oder Änderung der Peer-Einstellungen).</summary>
    public async Task Reopen()
    {
        AppState.StopPolling();
        _clock?.Stop();
        await Task.Run(() => { try { AppState.Svc.Logout(); } catch { } AppState.StopPeer(); });
        AppState.Session = null!;
        UndoManager.Clear();
        _modules.Clear(); _current = null; _content.Children.Clear(); _activeNav = null; _navIndicator.Opacity = 0; _indY = double.NaN;
        await StartUp();
    }

    public async Task Logout()
    {
        AppState.StopPolling();
        _clock?.Stop();
        await Task.Run(() => { try { AppState.Svc.Logout(); } catch { } });
        AppState.Session = null!;
        UndoManager.Clear();
        _modules.Clear(); _current = null; _content.Children.Clear(); _activeNav = null; _navIndicator.Opacity = 0; _indY = double.NaN;
        _locked = false;
        UpdateHeader();
        ShowLogin(null, false);
    }

    public async Task<bool> ChangePasswordDialog(bool forced)
    {
        var old = new TextBox { PasswordChar = '•', Watermark = "Bisheriges Passwort" };
        var n1 = new TextBox { PasswordChar = '•', Watermark = "Neues Passwort (mind. 10 Zeichen, Buchstabe + Ziffer/Sonderzeichen)" };
        var n2 = new TextBox { PasswordChar = '•', Watermark = "Neues Passwort wiederholen" };
        var info = new TextBlock { Text = forced ? "Bitte vergeben Sie vor der ersten Nutzung ein persönliches Passwort." : "", TextWrapping = TextWrapping.Wrap, Foreground = Look.MutedBrush, IsVisible = forced };
        while (true)
        {
            var r = await Dialogs.Show("Passwort ändern", Look.V(10, info, old, n1, n2), new[] { ("cancel", forced ? "Abmelden" : "Abbrechen", "secondary"), ("ok", "Passwort speichern", "primary") }, 460, Icons.Key);
            if (r != "ok") return false;
            if (n1.Text != n2.Text) { Toasts.Show("Die neuen Passwörter stimmen nicht überein.", "warn"); continue; }
            var o = old.Text ?? ""; var n = n1.Text ?? "";
            if (await Ui.Save(() => AppState.Svc.ChangePassword(o, n), "Passwort geändert.")) return true;
        }
    }

    /// <summary>Gerätespezifische Einstellungen (lokal in NEOS.config.json): Name und Port dieses Clients. Die Netzverwaltung erfolgt in den Einstellungen.</summary>
    private async Task ConnectionDialog()
    {
        var cfg = AppConfig.Load();
        var name = new TextBox { Text = cfg.PeerName ?? "", Watermark = $"Standard: Rechnername ({Environment.MachineName})" };
        var port = new TextBox { Text = cfg.PeerPort.ToString(), Watermark = "Port für eingehende Verbindungen (Standard 47120)" };
        var enabled = new CheckBox { Content = "Peer-Synchronisation in dieser Instanz zulassen", IsChecked = cfg.PeerEnabled };
        string fp = "";
        try { fp = Certificates.Pretty(Certificates.Fingerprint(PeerNode.LoadOrCreateCert(AppConfig.DataDirectory, cfg.EffectivePeerName))); } catch (Exception ex) { fp = "nicht verfügbar: " + ex.Message; }
        var fpBox = new SelectableTextBlock { Text = fp, FontFamily = new FontFamily("Consolas, Cascadia Mono, monospace"), FontSize = 12, TextWrapping = TextWrapping.Wrap };
        var info = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Look.MutedBrush, FontSize = 12, Text = "Kein zentraler Server: Jeder Client hält die vollständige Datenbank lokal. Clients werden nach der Anmeldung unter Einstellungen → Datenbank und Peer-Synchronisation gegenseitig eingetragen. Der Geräte-Fingerabdruck dient der Überprüfung bei der Eintragung auf den anderen Clients." };
        var r = await Dialogs.Show("Gerät und Peer-Netz", Look.V(10, Look.Labeled("Bezeichnung dieses Clients", name), Look.Labeled("Port", port), enabled, Look.Labeled("Geräte-Fingerabdruck (SHA-256)", fpBox), info),
            new[] { ("cancel", "Abbrechen", "secondary"), ("ok", "Speichern und neu starten", "primary") }, 560, Icons.ServerNetwork);
        if (r != "ok") return;
        if (!int.TryParse(port.Text, out var pp) || pp < 1024 || pp > 65535) { Toasts.Show("Ungültiger Port (1024–65535).", "warn"); return; }
        cfg.PeerName = string.IsNullOrWhiteSpace(name.Text) ? null : name.Text.Trim();
        cfg.PeerPort = pp;
        cfg.PeerEnabled = enabled.IsChecked == true;
        try { cfg.Save(); }
        catch (Exception ex) { await Dialogs.Message("Speichern nicht möglich", "Die Konfigurationsdatei NEOS.config.json konnte nicht geschrieben werden: " + ex.Message); return; }
        await StartUp();
    }

    /// <summary>Statuszeile: Synchronisationszustand gemäß Pflichtenheft 21.4.</summary>
    public static string PeerStatusText()
    {
        var p = AppState.Peer;
        if (p == null) return "Einzelplatzbetrieb · vollständige lokale Datenbank · kein Peer-Netz eingerichtet";
        try
        {
            var st = p.Status();
            var en = st.Peers.Count(x => x.Enabled);
            if (!st.Listening) return $"Peer-Netz: {st.ListenError} · nur lokal gespeichert";
            if (!AppState.StartSyncDone) return "Startabgleich läuft …";
            if (st.Syncing) return $"Synchronisiert … · {st.Reachable}/{en} Clients erreichbar";
            var parts = new List<string>();
            if (st.Reachable == 0) parts.Add($"OFFLINE – kein Client erreichbar (0/{en}) · lokale Speicherung");
            else parts.Add($"{st.Reachable}/{en} Clients erreichbar");
            if (st.UnconfirmedAnywhere > 0) parts.Add($"{st.UnconfirmedAnywhere} Änderung(en) nur lokal");
            else if (st.UnconfirmedAll > 0) parts.Add($"{st.UnconfirmedAll} Änderung(en) noch nicht auf allen Clients");
            else parts.Add("vollständig abgeglichen");
            if (st.OpenConflicts > 0) parts.Add($"{st.OpenConflicts} ungelöste Konflikt(e)");
            if (st.Pending > 0) parts.Add($"{st.Pending} zurückgestellt");
            if (st.LastSync != null) parts.Add("letzter Abgleich " + st.LastSync[^8..]);
            return "Peer-Netz · " + string.Join(" · ", parts);
        }
        catch (Exception ex) { return "Peer-Status nicht verfügbar: " + ex.Message; }
    }

    public static bool PeerStatusWarn()
    {
        var p = AppState.Peer;
        if (p == null) return false;
        try { var st = p.Status(); return !st.Listening || st.Reachable == 0 || st.OpenConflicts > 0 || st.UnconfirmedAnywhere > 0 || st.Pending > 0; } catch { return true; }
    }

    private bool _closingConfirmed;
    private async void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_closingConfirmed) return;
        var editing = this.GetSelfAndVisualDescendants().OfType<SheetGrid>().Where(g => g.IsEditing).ToList();
        if (editing.Count == 0 && AppState.PendingSaves == 0) { Shutdown(); return; }
        e.Cancel = true;
        foreach (var g in editing) await g.CommitEdit(0, 0, keepFocus: false);
        for (int i = 0; i < 50 && AppState.PendingSaves > 0; i++) await Task.Delay(100);
        _closingConfirmed = true;
        Shutdown();
        Close();
    }

    private void Shutdown()
    {
        AppState.StopPolling();
        AppState.StopPeer(); // beim Schließen endet jede Peer-Kommunikation
        try { if (AppState.Session != null) AppState.Svc.Logout(); } catch { }
    }
}

/// <summary>Module mit Datumsnavigation (Alt+←/→).</summary>
public interface IDateNavigable
{
    void Step(int direction);
}
