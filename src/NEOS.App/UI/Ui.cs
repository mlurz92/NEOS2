using Avalonia.Controls.Primitives;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using NEOS.App.Shell;
using NEOS.Core.Models;

namespace NEOS.App.UI;

/// <summary>
/// Ausführung von Dienstaufrufen außerhalb des UI-Threads (keine blockierende Oberfläche) mit einheitlicher Fehlerbehandlung.
/// Schreibvorgänge melden ihren Zustand an die Statusleiste: nicht gespeicherte Änderungen werden nie als gespeichert dargestellt.
/// </summary>
public static class Ui
{
    /// <summary>Lesender Aufruf. Liefert default bei Fehler (Fehlermeldung wird angezeigt).</summary>
    public static async Task<T?> Load<T>(Func<T> f, bool quiet = false)
    {
        try
        {
            var r = await Task.Run(f);
            AppState.SetOnline(true, null);
            return r;
        }
        catch (Exception ex)
        {
            HandleError(ex, quiet);
            return default;
        }
    }

    /// <summary>Schreibender Aufruf. true = erfolgreich gespeichert.</summary>
    public static async Task<bool> Save(Action f, string? successToast = null)
    {
        AppState.SaveStarted();
        try
        {
            await Task.Run(f);
            AppState.SaveFinished(true, null);
            AppState.SetOnline(true, null);
            if (successToast != null) Toasts.Show(successToast, "ok");
            _ = AppState.PollOnce();
            return true;
        }
        catch (Exception ex)
        {
            AppState.SaveFinished(false, Msg(ex));
            HandleError(ex, false);
            _ = AppState.PollOnce();
            return false;
        }
    }

    public static async Task<(bool ok, T? value)> Save<T>(Func<T> f, string? successToast = null)
    {
        AppState.SaveStarted();
        try
        {
            var r = await Task.Run(f);
            AppState.SaveFinished(true, null);
            AppState.SetOnline(true, null);
            if (successToast != null) Toasts.Show(successToast, "ok");
            _ = AppState.PollOnce();
            return (true, r);
        }
        catch (Exception ex)
        {
            AppState.SaveFinished(false, Msg(ex));
            HandleError(ex, false);
            _ = AppState.PollOnce();
            return (false, default);
        }
    }

    public static string Msg(Exception ex) => ex switch
    {
        NeosException ne => ne.Message,
        AggregateException ae when ae.InnerException != null => Msg(ae.InnerException),
        System.Net.Sockets.SocketException => "Keine Verbindung zum NEOS-Server. Änderungen wurden NICHT gespeichert.",
        IOException => "Datei- oder Netzwerkfehler: " + ex.Message,
        _ => "Unerwarteter Fehler: " + ex.Message + " (Details im Fehlerprotokoll)"
    };

    public static void HandleError(Exception ex, bool quiet)
    {
        if (ex is AggregateException { InnerException: { } inner }) ex = inner;
        var code = (ex as NeosException)?.Code;
        if (code is "offline" or "uncertain" || ex is System.Net.Sockets.SocketException or IOException)
            AppState.SetOnline(false, Msg(ex));
        if (ex is not NeosException) ErrorLog.Write("Dienstaufruf", ex);
        if (code == "auth") { MainWindow.Instance?.SessionExpired(); return; }
        if (!quiet) Toasts.Show(Msg(ex), code is "validation" or "conflict" or "forbidden" or "duplicate" or "confirm" ? "warn" : "error");
    }

    public static void Post(Action a) => Dispatcher.UIThread.Post(a);
}

/// <summary>Kurze, nicht blockierende Hinweise unten rechts.</summary>
public static class Toasts
{
    public static Panel? Host { get; set; }

    public static void Show(string text, string kind = "info", int ms = 0)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (Host is null) return;
            var (bg, icon) = kind switch
            {
                "ok" => ("#2E8B3A", Icons.CheckCircle),
                "warn" => ("#B86E00", Icons.Alert),
                "error" => ("#C62828", Icons.AlertCircle),
                _ => ("#1F5FA8", Icons.InformationOutline),
            };
            var close = new Button { Content = new PathIcon { Data = Look.Geo(Icons.Close), Width = 12, Height = 12, Foreground = Brushes.White }, Background = Brushes.Transparent, BorderThickness = default, Padding = new Thickness(4), VerticalAlignment = VerticalAlignment.Top, Cursor = new Cursor(StandardCursorType.Hand) };
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
            g.Children.Add(new PathIcon { Data = Look.Geo(icon), Width = 18, Height = 18, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 1, 10, 0) });
            var tb = new SelectableTextBlock { Text = text, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap, FontSize = 13, MaxWidth = 420 };
            Grid.SetColumn(tb, 1); g.Children.Add(tb);
            Grid.SetColumn(close, 2); g.Children.Add(close);
            var b = new Border
            {
                Background = Look.B(bg), CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 10), Margin = new Thickness(0, 6, 0, 0), Child = g,
                BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 3, Blur = 14, Color = Color.FromArgb(70, 0, 0, 0) }), Opacity = 0.97,
            };
            Host.Children.Add(b);
            Anim.SlideIn(b);
            while (Host.Children.Count > 5) Host.Children.RemoveAt(0);
            var duration = ms > 0 ? ms : kind is "error" or "warn" ? 9000 : 3500;
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(duration) };
            void Remove() { t.Stop(); Anim.SlideOut(b, () => Host?.Children.Remove(b)); }
            t.Tick += (_, _) => Remove();
            close.Click += (_, _) => Remove();
            // Beim Überfahren mit der Maus nicht automatisch schließen
            b.PointerEntered += (_, _) => t.Stop();
            b.PointerExited += (_, _) => t.Start();
            t.Start();
        });
    }
}

/// <summary>Modale Dialoge als Überlagerung im Hauptfenster (einheitliches Design, keine separaten Fenster).</summary>
public static class Dialogs
{
    public static Panel? Host { get; set; }
    private static readonly List<Action<string?>> Open = new();
    /// <summary>Oberstes offenes Dialogfenster schließen (Esc-Verhalten; auch für automatisierte Oberflächentests).</summary>
    public static void CloseTop(string? key = "cancel") { if (Open.Count > 0) Open[^1](key); }

    public static Task<string?> Show(string title, Control content, IEnumerable<(string key, string label, string kind)> buttons, double width = 520, string? icon = null, string? cancelKey = "cancel")
    {
        var tcs = new TaskCompletionSource<string?>();
        if (Host is null) { tcs.SetResult(null); return tcs.Task; }
        var overlay = new Grid { Background = new SolidColorBrush(Color.FromArgb(110, 10, 25, 50)) };
        var focusBefore = TopLevel.GetTopLevel(Host)?.FocusManager?.GetFocusedElement() as Control;
        bool closing = false;
        void Close(string? r)
        {
            if (closing) return;
            closing = true;
            Open.Remove(Close);
            tcs.TrySetResult(r);
            overlay.IsHitTestVisible = false;
            Anim.FadeOut(overlay, 110, () => Host?.Children.Remove(overlay));
            focusBefore?.Focus();
        }
        Open.Add(Close);
        var btnPanel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        Button? defaultBtn = null;
        foreach (var (k, l, kind) in buttons)
        {
            var key = k;
            var b = Look.Btn(l, null, kind, () => Close(key));
            b.MinWidth = 96;
            btnPanel.Children.Add(b);
            if (kind is "primary" or "danger") defaultBtn ??= b;
        }
        var header = new DockPanel();
        var hdrClose = Look.IconBtn(Icons.Close, "Schließen (Esc)", () => Close(cancelKey), "ghost", 14);
        DockPanel.SetDock(hdrClose, Dock.Right);
        header.Children.Add(hdrClose);
        var titleRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        if (icon != null) titleRow.Children.Add(new PathIcon { Data = Look.Geo(icon), Width = 20, Height = 20, Foreground = Look.BlueBrush });
        titleRow.Children.Add(new TextBlock { Text = title, FontSize = 17, FontWeight = FontWeight.Bold, Foreground = Look.BlueBrush, VerticalAlignment = VerticalAlignment.Center });
        header.Children.Add(titleRow);
        var body = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(btnPanel, Dock.Bottom);
        btnPanel.Margin = new Thickness(0, 16, 0, 0);
        header.Margin = new Thickness(0, 0, 0, 12);
        body.Children.Add(header);
        body.Children.Add(btnPanel);
        body.Children.Add(new ScrollViewer { Content = content, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, MaxHeight = 760 });
        var card = new Border
        {
            Background = Brushes.White, CornerRadius = new CornerRadius(12), Padding = new Thickness(22, 16, 22, 18), Width = width,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Child = body,
            BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 8, Blur = 40, Color = Color.FromArgb(90, 0, 20, 60) }),
            BorderBrush = Look.LineStrongBrush, BorderThickness = new Thickness(1),
        };
        overlay.Children.Add(card);
        overlay.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { Close(cancelKey); e.Handled = true; }
            else if (e.Key == Key.Enter && defaultBtn != null && e.Source is not TextBox { AcceptsReturn: true } && (e.KeyModifiers & KeyModifiers.Shift) == 0)
            {
                if (e.Source is Control c && (c is ListBox || c.FindAncestorOfType<ListBox>() != null)) return;
                Close(buttons.First(b => b.kind is "primary" or "danger").key);
                e.Handled = true;
            }
        };
        Host.Children.Add(overlay);
        Anim.PopIn(card, overlay);
        Dispatcher.UIThread.Post(() =>
        {
            var first = content.GetSelfAndVisualDescendants().OfType<InputElement>().FirstOrDefault(x => x is TextBox or ComboBox or ListBox && x.IsEffectivelyEnabled);
            (first ?? (InputElement?)defaultBtn ?? overlay).Focus();
        }, DispatcherPriority.Loaded);
        return tcs.Task;
    }

    public static async Task<bool> Confirm(string title, string message, string okText = "OK", bool danger = false)
    {
        var tb = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, FontSize = 13.5, TextTrimming = TextTrimming.None };
        var r = await Show(title, tb, new[] { ("cancel", "Abbrechen", "secondary"), ("ok", okText, danger ? "danger" : "primary") }, 480, danger ? Icons.Alert : Icons.HelpCircleOutline);
        return r == "ok";
    }

    public static Task Message(string title, string message, string? icon = null)
    {
        var tb = new SelectableTextBlock { Text = message, TextWrapping = TextWrapping.Wrap, FontSize = 13.5 };
        return Show(title, tb, new[] { ("ok", "OK", "primary") }, 520, icon ?? Icons.InformationOutline);
    }

    public static async Task<string?> Prompt(string title, string label, string? initial = null, string okText = "OK", bool multiline = false)
    {
        var tb = new TextBox { Text = initial ?? "", AcceptsReturn = multiline, TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap, Height = multiline ? 120 : double.NaN };
        var sp = Look.V(6, new TextBlock { Text = label, FontSize = 12.5, Foreground = Look.MutedBrush, TextWrapping = TextWrapping.Wrap }, tb);
        var r = await Show(title, sp, new[] { ("cancel", "Abbrechen", "secondary"), ("ok", okText, "primary") }, 480, Icons.Pencil);
        return r == "ok" ? tb.Text : null;
    }

    /// <summary>Auswahl aus einer Liste (Mehrfachauswahl optional).</summary>
    public static async Task<List<T>?> Pick<T>(string title, IEnumerable<T> items, Func<T, string> label, IEnumerable<T>? selected = null, bool multi = true, string okText = "Übernehmen")
    {
        var list = items.ToList();
        var sel = new HashSet<T>(selected ?? Enumerable.Empty<T>());
        var panel = new StackPanel { Spacing = 2 };
        var boxes = new List<(T item, ToggleButton cb)>();
        var group = Guid.NewGuid().ToString();
        foreach (var it in list)
        {
            ToggleButton cb = multi ? new CheckBox { Content = label(it), IsChecked = sel.Contains(it) } : new RadioButton { Content = label(it), IsChecked = sel.Contains(it), GroupName = group };
            boxes.Add((it, cb));
            panel.Children.Add(cb);
        }
        var r = await Show(title, panel, new[] { ("cancel", "Abbrechen", "secondary"), ("ok", okText, "primary") }, 440, Icons.FormatListBulleted);
        return r == "ok" ? boxes.Where(b => b.cb.IsChecked == true).Select(b => b.item).ToList() : null;
    }

    /// <summary>Datumsauswahl mit Kalender.</summary>
    public static async Task<DateOnly?> PickDate(string title, DateOnly initial, string? hint = null)
    {
        var cal = new Calendar { SelectedDate = initial.ToDateTime(TimeOnly.MinValue), DisplayDate = initial.ToDateTime(TimeOnly.MinValue), FirstDayOfWeek = DayOfWeek.Monday, HorizontalAlignment = HorizontalAlignment.Center };
        var tb = new TextBox { Text = initial.ToString("dd.MM.yyyy"), Watermark = "TT.MM.JJJJ" };
        cal.SelectedDatesChanged += (_, _) => { if (cal.SelectedDate is { } d) tb.Text = d.ToString("dd.MM.yyyy"); };
        var sp = Look.V(8);
        if (hint != null) sp.Children.Add(new TextBlock { Text = hint, TextWrapping = TextWrapping.Wrap, Foreground = Look.MutedBrush, FontSize = 12.5 });
        sp.Children.Add(cal); sp.Children.Add(tb);
        var r = await Show(title, sp, new[] { ("cancel", "Abbrechen", "secondary"), ("ok", "Übernehmen", "primary") }, 380, Icons.CalendarMonth);
        if (r != "ok") return null;
        return Core.Util.DateUtil.ParseDate(tb.Text) is { } p ? p : null;
    }
}

public static class VisualExt
{
    public static IEnumerable<Visual> GetSelfAndVisualDescendants(this Visual v)
    {
        yield return v;
        foreach (var c in Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(v)) yield return c;
    }

    public static T? FindAncestorOfType<T>(this Visual v) where T : class
    {
        var p = Avalonia.VisualTree.VisualExtensions.GetVisualParent(v);
        while (p != null) { if (p is T t) return t; p = Avalonia.VisualTree.VisualExtensions.GetVisualParent(p); }
        return null;
    }
}
