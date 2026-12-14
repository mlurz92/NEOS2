using System.Diagnostics;
using System.Reflection;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Threading;
using NEOS.App;
using NEOS.App.Shell;

// Aufruf: NEOS.Screens <Ausgabeordner> [Benutzer] [Passwort] [Breite] [Höhe]
var outDir = args.Length > 0 ? args[0] : Path.Combine(AppContext.BaseDirectory, "screens");
var user = args.Length > 1 ? args[1] : "arzt";
var pw = args.Length > 2 ? args[2] : Environment.GetEnvironmentVariable("NEOS_TEST_PASSWORD") ?? throw new InvalidOperationException("Passwort als Argument oder NEOS_TEST_PASSWORD angeben");
int w = args.Length > 3 ? int.Parse(args[3]) : 1600, h = args.Length > 4 ? int.Parse(args[4]) : 940;
Directory.CreateDirectory(outDir);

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
void Shot(string name)
{
    Pump(450);
    var frame = win.CaptureRenderedFrame();
    frame?.Save(Path.Combine(outDir, name + ".png"));
    Console.WriteLine($"  Screenshot {name}.png");
}
Shot("00_login");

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
// Einstellungen: alle Abschnitte
try
{
    WaitT(win.Navigate("settings"));
    var st = (NEOS.App.Modules.SettingsModule)mods["settings"];
    foreach (var sec in new[] { "general", "users", "masterdata", "workareas", "tables", "fields", "material", "weekplan", "duties", "print", "peer", "backup", "audit", "system", "conflicts", "import", "release" })
    {
        try { st.OpenSection(sec); Pump(500); Shot("30_settings_" + sec); }
        catch (Exception ex) { errors++; Console.WriteLine($"FEHLER Einstellungen {sec}: {ex}"); }
    }
}
catch (Exception ex) { errors++; Console.WriteLine("FEHLER Einstellungen: " + ex); }
// Animationsverlauf beim Wechsel (Einzelbilder)
var t2 = win.Navigate("overview");
for (int f = 0; f < 6; f++) { Pump(45); win.CaptureRenderedFrame()?.Save(Path.Combine(outDir, $"anim_{f}.png")); }
WaitT(t2);
var log = Path.Combine(NEOS.App.AppConfig.DataDirectory, "Logs");
if (Directory.Exists(log))
    foreach (var f in Directory.GetFiles(log, "neos_*.log")) { var txt = File.ReadAllText(f); if (txt.Length > 0) { Console.WriteLine("--- Fehlerprotokoll " + Path.GetFileName(f)); Console.WriteLine(txt.Length > 6000 ? txt[^6000..] : txt); } }
Console.WriteLine(errors == 0 ? "OK" : $"{errors} Fehler");
return errors;
