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
var pw = args.Length > 2 ? args[2] : "NEOS-Test-2026";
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
// Animationsverlauf beim Wechsel (Einzelbilder)
var t2 = win.Navigate("overview");
for (int f = 0; f < 6; f++) { Pump(45); win.CaptureRenderedFrame()?.Save(Path.Combine(outDir, $"anim_{f}.png")); }
WaitT(t2);
var log = Path.Combine(NEOS.App.AppConfig.DataDirectory, "Logs");
if (Directory.Exists(log))
    foreach (var f in Directory.GetFiles(log, "neos_*.log")) { var txt = File.ReadAllText(f); if (txt.Length > 0) { Console.WriteLine("--- Fehlerprotokoll " + Path.GetFileName(f)); Console.WriteLine(txt.Length > 6000 ? txt[^6000..] : txt); } }
Console.WriteLine(errors == 0 ? "OK" : $"{errors} Fehler");
return errors;
