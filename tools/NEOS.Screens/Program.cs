using System.Diagnostics;
using System.Reflection;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NEOS.App;
using NEOS.App.Shell;

// Aufruf: NEOS.Screens <Ausgabeordner> [Benutzer] [Passwort] [Breite] [Höhe]
var outDir = args.Length > 0 ? args[0] : Path.Combine(AppContext.BaseDirectory, "screens");
var user = args.Length > 1 ? args[1] : "arzt";
var pw = args.Length > 2 ? args[2] : Environment.GetEnvironmentVariable("NEOS_TEST_PASSWORD") ?? throw new InvalidOperationException("Passwort als Argument oder NEOS_TEST_PASSWORD angeben");
int w = args.Length > 3 ? int.Parse(args[3]) : 1600, h = args.Length > 4 ? int.Parse(args[4]) : 940;
Directory.CreateDirectory(outDir);
// Modus „setup“: nur den Ersteinrichtungs-Assistenten eines neuen Rechners aufnehmen (leerer Datenordner, keine Konfiguration)
var setupOnly = Environment.GetEnvironmentVariable("NEOS_SCREENS_SETUP") == "1";
var cfgPath = Path.Combine(AppContext.BaseDirectory, "NEOS.config.json");
if (setupOnly)
{
    var tmpData = Path.Combine(Path.GetTempPath(), "neos_setup_" + Guid.NewGuid().ToString("N")[..8]);
    File.WriteAllText(cfgPath, "{ \"DataDir\": \"" + tmpData.Replace("\\", "\\\\") + "\", \"SetupDone\": false }");
}
else File.WriteAllText(cfgPath, "{ \"SetupDone\": true, \"DemoDataOnFirstStart\": true, \"TestUsersOnFirstStart\": true }");

AppBuilder.Configure<App>()
    .UseSkia()
    .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
    .WithInterFont()
    .With(new FontManagerOptions { DefaultFamilyName = "fonts:Inter#Inter" })
    .SetupWithoutStarting();

void Pump(int ms)
{
    var sw = Stopwatch.StartNew();
    do
    {
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Thread.Sleep(8);
    } while (sw.ElapsedMilliseconds < ms);
}

T Wait<T>(Task<T> t, int timeoutMs = 30000)
{
    var sw = Stopwatch.StartNew();
    while (!t.IsCompleted && sw.ElapsedMilliseconds < timeoutMs) Pump(10);
    return t.GetAwaiter().GetResult();
}
void WaitT(Task t, int timeoutMs = 30000)
{
    var sw = Stopwatch.StartNew();
    while (!t.IsCompleted && sw.ElapsedMilliseconds < timeoutMs) Pump(10);
    t.GetAwaiter().GetResult();
}

var win = new MainWindow { Width = w, Height = h, WindowState = Avalonia.Controls.WindowState.Normal };
win.Show();
Pump(1500); // Start (Verbindung, Demodaten)
{ var sw0 = Stopwatch.StartNew(); while (!setupOnly && AppState.LocalService == null && sw0.ElapsedMilliseconds < 120000) Pump(100); Pump(800); }
void Shot(string name)
{
    Pump(450);
    var frame = win.CaptureRenderedFrame();
    frame?.Save(Path.Combine(outDir, name + ".png"));
    Console.WriteLine($"  Screenshot {name}.png");
}
if (setupOnly) { Shot("00_setup_assistent"); return 0; }
NEOS.App.UI.Dialogs.CloseTop(); Pump(400); // Erststart-Zugangsdaten
Shot("00_login");

// Aufnahmen als Administrator: Pflicht zur Passwortänderung nur für diese Testdatenbank aufheben
using (var c0 = AppState.LocalContext!.Db.Open()) Dapper.SqlMapper.Execute(c0, "UPDATE users SET must_change_password=0 WHERE username=@u", new { u = user });
var session = Wait(Task.Run(() => AppState.Svc.Login(user, pw)));
var complete = typeof(MainWindow).GetMethod("CompleteLogin", BindingFlags.NonPublic | BindingFlags.Instance)!;
WaitT((Task)complete.Invoke(win, new object[] { session })!);
Pump(1200);
Shot("01_start");

string[] keys = { "overview", "day", "month", "interventions", "patients", "consents", "weekplan", "duties", "tasks", "analysis", "settings" };
int i = 2;
var errors = 0;
foreach (var k in keys)
{
    var sw = Stopwatch.StartNew();
    try { WaitT(win.Navigate(k)); }
    catch (Exception ex) { errors++; Console.WriteLine($"FEHLER {k}: {ex}"); }
    Console.WriteLine($"{k,-14} erstes Öffnen: {sw.ElapsedMilliseconds,5} ms");
    Shot($"{i++:00}_{k}");
}
// Zweiter Durchlauf: Umschaltzeit bereits geladener Module
foreach (var k in keys)
{
    var sw = Stopwatch.StartNew();
    WaitT(win.Navigate(k));
    Console.WriteLine($"{k,-14} erneut:        {sw.ElapsedMilliseconds,5} ms");
}
// Auswertungen: Abfrage ausführen, Registerkarten und Seiten
var mods = (Dictionary<string, ModuleView>)typeof(MainWindow).GetField("_modules", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(win)!;
try
{
    WaitT(win.Navigate("analysis"));
    var an = (NEOS.App.Modules.AnalysisModule)mods["analysis"];
    an.LoadDefinition(new NEOS.Core.Query.QueryDefinition { DateFrom = "01.01.2020", DateTo = "31.12.2030" });
    WaitT(an.Run());
    Shot("20_analysis_results");
    var tabF = typeof(NEOS.App.Modules.AnalysisModule).GetField("_tab", BindingFlags.NonPublic | BindingFlags.Instance)!;
    var showTab = typeof(NEOS.App.Modules.AnalysisModule).GetMethod("ShowTab", BindingFlags.NonPublic | BindingFlags.Instance)!;
    var pageF = typeof(NEOS.App.Modules.AnalysisModule).GetField("_page", BindingFlags.NonPublic | BindingFlags.Instance)!;
    var showPage = typeof(NEOS.App.Modules.AnalysisModule).GetMethod("ShowPage", BindingFlags.NonPublic | BindingFlags.Instance)!;
    foreach (var t in new[] { "stats", "charts" }) { tabF.SetValue(an, t); showTab.Invoke(an, null); Shot("21_analysis_tab_" + t); }
    foreach (var p in new[] { "stats", "saved", "reports" }) { pageF.SetValue(an, p); showPage.Invoke(an, null); Pump(600); Shot("22_analysis_page_" + p); }
    pageF.SetValue(an, "query"); showPage.Invoke(an, null);
}
catch (Exception ex) { errors++; Console.WriteLine("FEHLER Auswertungen: " + ex); }
// Peer-Netz für die Aufnahmen: Netz gründen und Clients per PC-Name eintragen (fiktive Rechner, nicht erreichbar → Diagnose sichtbar)
try
{
    using var c = AppState.LocalContext!.Db.Open();
    NEOS.Core.Sync.PeerNode.CreateNetwork(c);
    string Fp() => Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
    foreach (var (n, host) in new[] { ("Arztarbeitsplatz 1", "NR-ARZT-01"), ("Angio-Steuerraum", "NR-ANGIO-01"), ("Sekretariat", "NR-SEK-01"), ("Befundplatz CT/MRT", "nr-befund-02.klinik.local") })
        NEOS.Core.Sync.PeerNode.AddPeer(c, new NEOS.Core.Sync.PeerInfo { Name = n, Host = host, Port = 47120, Fingerprint = Fp() }, "admin");
    AppState.StartPeer(NEOS.App.AppConfig.Current);
    Pump(4000);
}
catch (Exception ex) { errors++; Console.WriteLine("FEHLER Peer-Netz: " + ex); }
// Einstellungen: alle Abschnitte
try
{
    WaitT(win.Navigate("settings"));
    var st = (NEOS.App.Modules.SettingsModule)mods["settings"];
    foreach (var sec in new[] { "general", "users", "masterdata", "workareas", "tables", "fields", "material", "weekplan", "duties", "print", "peer", "backup", "audit", "system", "conflicts", "import", "release" })
    {
        try
        {
            if (sec == "masterdata") NEOS.App.Shell.Prefs.Set("set.md.cat", "station");
            st.OpenSection(sec); Pump(500); Shot("30_settings_" + sec);
            if (sec == "masterdata")
            {
                // Stammdaten › Mitarbeiter (Funktion inkl. Chefarzt/Chefärztin als Auswahl)
                NEOS.App.Shell.Prefs.Set("set.md.cat", "staff"); st.OpenSection("general"); Pump(200); st.OpenSection("masterdata"); Pump(600);
                Shot("30_settings_masterdata_staff");
            }
            if (sec == "peer")
            {
                var stT = typeof(NEOS.App.Modules.SettingsModule);
                stT.GetMethod("AddPeerDialog", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(st, null);
                Pump(500); Shot("31_peer_client_eintragen"); NEOS.App.UI.Dialogs.CloseTop(); Pump(300);
                stT.GetMethod("BulkPeerDialog", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(st, new object[] { new List<NEOS.Core.Sync.PeerInfo>() });
                Pump(500);
                // Eingabe und Prüfung vorführen: localhost (eigener Peer-Port antwortet) und ein nicht auflösbarer Name
                var host = NEOS.App.UI.Dialogs.Host!;
                var tb = host.GetVisualDescendants().OfType<Avalonia.Controls.TextBox>().First(t => t.AcceptsReturn);
                tb.Text = "localhost\nNR-ARZT-01\nNR-ANGIO-01";
                var btn = host.GetVisualDescendants().OfType<Avalonia.Controls.Button>().First(b => b.GetVisualDescendants().OfType<Avalonia.Controls.TextBlock>().Any(t => t.Text == "PC-Namen prüfen"));
                btn.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
                Pump(9000);
                Shot("32_peer_mehrere_pcs"); NEOS.App.UI.Dialogs.CloseTop(); Pump(300);
                st.OpenSection(sec); Pump(300);
            }
        }
        catch (Exception ex) { errors++; Console.WriteLine($"FEHLER Einstellungen {sec}: {ex}"); }
    }
}
catch (Exception ex) { errors++; Console.WriteLine("FEHLER Einstellungen: " + ex); }
// Dialoge: Tastaturkürzel, Info
try
{
    typeof(MainWindow).GetMethod("ShowShortcuts", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(win, null);
    Pump(500); Shot("40_tastaturkuerzel"); NEOS.App.UI.Dialogs.CloseTop(); Pump(300);
    _ = NEOS.App.UI.Dialogs.Message("Über NEOS", MainWindow.AboutText());
    Pump(500); Shot("41_ueber_neos"); NEOS.App.UI.Dialogs.CloseTop(); Pump(300);
}
catch (Exception ex) { errors++; Console.WriteLine("FEHLER Dialoge: " + ex); }
// Animationsverlauf beim Wechsel (Einzelbilder)
var t2 = win.Navigate("overview");
for (int f = 0; f < 6; f++) { Pump(45); win.CaptureRenderedFrame()?.Save(Path.Combine(outDir, $"anim_{f}.png")); }
WaitT(t2);
var log = Path.Combine(NEOS.App.AppConfig.DataDirectory, "Logs");
if (Directory.Exists(log))
    foreach (var f in Directory.GetFiles(log, "neos_*.log")) { var txt = File.ReadAllText(f); if (txt.Length > 0) { Console.WriteLine("--- Fehlerprotokoll " + Path.GetFileName(f)); Console.WriteLine(txt.Length > 6000 ? txt[^6000..] : txt); } }
Console.WriteLine(errors == 0 ? "OK" : $"{errors} Fehler");
return errors;
