using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;

namespace NEOS.App.UI;

/// <summary>NEOS-Designsystem: Farben, Typografie und Bausteine entsprechend den grafischen Vorlagen.</summary>
public static class Look
{
    // ---- Farbpalette (aus den Vorlagen abgeleitet)
    public static readonly Color Navy = Color.Parse("#0B2A5B");
    public static readonly Color NavyDark = Color.Parse("#071E44");
    public static readonly Color Blue = Color.Parse("#1F5FA8");
    public static readonly Color BlueMid = Color.Parse("#2C74C4");
    public static readonly Color BlueLight = Color.Parse("#E7F0FA");
    public static readonly Color Accent = Color.Parse("#2F6FC0");
    public static readonly Color Page = Color.Parse("#EEF3F9");
    public static readonly Color Line = Color.Parse("#E3E9F1");
    public static readonly Color LineStrong = Color.Parse("#CFDAE7");
    public static readonly Color Text = Color.Parse("#1B2B44");
    public static readonly Color TextMuted = Color.Parse("#5B6B82");
    public static readonly Color HeaderRow = Color.Parse("#EEF3F9");
    public static readonly Color Danger = Color.Parse("#C62828");
    public static readonly Color Warn = Color.Parse("#E08A00");
    public static readonly Color Ok = Color.Parse("#2E8B3A");
    public static readonly Color Selection = Color.Parse("#D6E7FB");
    public static readonly Color Today = Color.Parse("#DCEBFB");
    public static readonly Color Weekend = Color.Parse("#F3F5F8");
    public static readonly Color Holiday = Color.Parse("#FBE3E3");

    public static IBrush B(Color c) => new SolidColorBrush(c);
    public static IBrush B(string hex) => new SolidColorBrush(Color.Parse(hex));
    public static Color C(string? hex, Color fallback) => !string.IsNullOrWhiteSpace(hex) && Color.TryParse(hex, out var c) ? c : fallback;

    public static readonly IBrush NavyBrush = B(Navy);
    public static readonly IBrush BlueBrush = B(Blue);
    public static readonly IBrush TextBrush = B(Text);
    public static readonly IBrush MutedBrush = B(TextMuted);
    public static readonly IBrush LineBrush = B(Line);
    public static readonly IBrush LineStrongBrush = B(LineStrong);
    public static readonly IBrush PageBrush = B(Page);
    public static readonly IBrush White = Brushes.White;

    public static readonly LinearGradientBrush HeaderGradient = new()
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
        EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
        GradientStops =
        {
            new GradientStop(Color.Parse("#FFFFFF"), 0),
            new GradientStop(Color.Parse("#F3F8FE"), 0.30),
            new GradientStop(Color.Parse("#D7E7F9"), 0.47),
            new GradientStop(Color.Parse("#5E97D8"), 0.60),
            new GradientStop(Color.Parse("#2263B1"), 0.78),
            new GradientStop(Color.Parse("#123F82"), 1),
        }
    };

    public static readonly LinearGradientBrush SidebarGradient = new()
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
        EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
        GradientStops = { new GradientStop(Color.Parse("#0D3068"), 0), new GradientStop(Color.Parse("#0A2552"), 0.6), new GradientStop(Color.Parse("#061A3D"), 1) }
    };

    public static readonly LinearGradientBrush CardHeaderGradient = new()
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
        EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
        GradientStops = { new GradientStop(Color.Parse("#174F96"), 0), new GradientStop(Color.Parse("#1F5FA8"), 0.55), new GradientStop(Color.Parse("#2F74C2"), 1) }
    };

    public static readonly LinearGradientBrush PageGradient = new()
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
        EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
        GradientStops = { new GradientStop(Color.Parse("#F3F7FC"), 0), new GradientStop(Color.Parse("#E9F0F8"), 1) }
    };

    public static readonly FontFamily Font = new("fonts:Inter#Inter, $Default");
    public static double FontScale { get; set; } = 1.0;

    // ---------------------------------------------------------------- Bausteine

    public static Geometry Geo(string path) => StreamGeometry.Parse(path);

    public static PathIcon Icon(string path, double size = 16, IBrush? fg = null) => new()
    {
        Data = Geo(path), Width = size, Height = size, Foreground = fg ?? TextBrush,
    };

    public static TextBlock T(string text, double size = 13, FontWeight w = FontWeight.Normal, IBrush? fg = null) => new()
    {
        Text = text, FontSize = size, FontWeight = w, Foreground = fg ?? TextBrush, VerticalAlignment = VerticalAlignment.Center,
    };

    public static StackPanel H(double spacing, params Control[] items)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, Spacing = spacing };
        foreach (var i in items) p.Children.Add(i);
        return p;
    }

    public static StackPanel V(double spacing, params Control[] items)
    {
        var p = new StackPanel { Orientation = Orientation.Vertical, Spacing = spacing };
        foreach (var i in items) p.Children.Add(i);
        return p;
    }

    /// <summary>Schaltfläche im NEOS-Stil. kind: primary | secondary | ghost | danger | header</summary>
    public static Button Btn(string text, string? icon = null, string kind = "secondary", Action? click = null, string? tip = null)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        var fg = kind is "primary" or "danger" ? Brushes.White : kind == "header" ? BlueBrush : TextBrush;
        if (icon != null) content.Children.Add(new PathIcon { Data = Geo(icon), Width = 15, Height = 15, Foreground = fg });
        if (!string.IsNullOrEmpty(text)) content.Children.Add(new TextBlock { Text = text, FontSize = 12.5, FontWeight = FontWeight.SemiBold, Foreground = fg, VerticalAlignment = VerticalAlignment.Center });
        var b = new Button { Content = content };
        b.Classes.Add("neos");
        b.Classes.Add(kind);
        if (click != null) b.Click += (_, _) => click();
        if (tip != null) ToolTip.SetTip(b, tip);
        return b;
    }

    /// <summary>Schaltet die Darstellungsart einer mit <see cref="Btn"/> erzeugten Schaltfläche um (Klasse und Symbol-/Textfarbe), z. B. für Auswahl-Chips.</summary>
    public static void SetBtnKind(Button b, string kind)
    {
        foreach (var k in new[] { "primary", "secondary", "header", "danger" }) b.Classes.Set(k, k == kind);
        var fg = kind is "primary" or "danger" ? Brushes.White : kind == "header" ? BlueBrush : TextBrush;
        if (b.Content is Panel p)
            foreach (var c in p.Children)
                switch (c) { case PathIcon pi: pi.Foreground = fg; break; case TextBlock tb: tb.Foreground = fg; break; }
    }

    public static Button IconBtn(string icon, string tip, Action? click = null, string kind = "secondary", double size = 16)
    {
        var fg = kind is "primary" ? Brushes.White : kind == "onblue" ? Brushes.White : TextBrush;
        var b = new Button { Content = new PathIcon { Data = Geo(icon), Width = size, Height = size, Foreground = fg } };
        b.Classes.Add("neos"); b.Classes.Add("icon"); b.Classes.Add(kind);
        ToolTip.SetTip(b, tip);
        if (click != null) b.Click += (_, _) => click();
        return b;
    }

    /// <summary>Weiße Karte mit abgerundeten Ecken und blauem Kopfband (wie in den Vorlagen).</summary>
    public static Border Card(Control body, string? title = null, string? icon = null, Control? headerRight = null, bool blueHeader = true, Control? headerMiddle = null)
    {
        var dock = new DockPanel { LastChildFill = true };
        if (title != null)
        {
            var hdr = new Border
            {
                Background = blueHeader ? CardHeaderGradient : Brushes.Transparent,
                CornerRadius = new CornerRadius(9, 9, 0, 0),
                Padding = new Thickness(14, 7, 10, 7),
                MinHeight = 44,
                BorderBrush = blueHeader ? null : LineBrush,
                BorderThickness = blueHeader ? default : new Thickness(0, 0, 0, 1),
            };
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto") };
            var fg = blueHeader ? Brushes.White : (IBrush)BlueBrush;
            if (icon != null)
            {
                var ic = new Border
                {
                    Width = 30, Height = 30, CornerRadius = new CornerRadius(15), Margin = new Thickness(0, 0, 10, 0),
                    BorderBrush = blueHeader ? new SolidColorBrush(Color.FromArgb(160, 255, 255, 255)) : BlueBrush, BorderThickness = new Thickness(1.5),
                    Child = new PathIcon { Data = Geo(icon), Width = 16, Height = 16, Foreground = fg }
                };
                g.Children.Add(ic);
            }
            var tt = new TextBlock { Text = title, FontSize = 17, FontWeight = FontWeight.Bold, Foreground = fg, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(tt, 1); g.Children.Add(tt);
            if (headerMiddle != null) { Grid.SetColumn(headerMiddle, 2); headerMiddle.Margin = new Thickness(16, 0); g.Children.Add(headerMiddle); }
            if (headerRight != null) { Grid.SetColumn(headerRight, 3); g.Children.Add(headerRight); }
            hdr.Child = g;
            DockPanel.SetDock(hdr, Dock.Top);
            dock.Children.Add(hdr);
        }
        dock.Children.Add(body);
        return new Border
        {
            Background = Brushes.White,
            CornerRadius = new CornerRadius(10),
            BorderBrush = LineStrongBrush,
            BorderThickness = new Thickness(1),
            BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 2, Blur = 10, Color = Color.FromArgb(28, 15, 50, 100) }),
            Child = dock,
            ClipToBounds = true,
        };
    }

    /// <summary>Farbiges Feld (Station/Status) als Steuerelement.</summary>
    public static Border Pill(string text, string? bg, string? fg, double fontSize = 11.5) => new()
    {
        Background = B(C(bg, Color.Parse("#E5E8EC"))),
        CornerRadius = new CornerRadius(4),
        Padding = new Thickness(8, 2),
        HorizontalAlignment = HorizontalAlignment.Left,
        VerticalAlignment = VerticalAlignment.Center,
        Child = new TextBlock { Text = text, FontSize = fontSize, FontWeight = FontWeight.SemiBold, Foreground = B(C(fg, Text)) }
    };

    /// <summary>Beschriftetes Feld (kleine Überschrift über dem Eingabeelement, wie in der Filterleiste der Vorlage).</summary>
    public static Control Labeled(string label, Control input, double width = double.NaN)
    {
        var sp = new StackPanel { Spacing = 2 };
        sp.Children.Add(new TextBlock { Text = label, FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = MutedBrush });
        sp.Children.Add(input);
        if (!double.IsNaN(width)) sp.Width = width;
        return sp;
    }

    /// <summary>Segmentierte Umschaltfläche (z. B. Heute/Tag/Woche/Monat).</summary>
    public static Border Segmented(IReadOnlyList<(string key, string label)> items, string selected, Action<string> onSelect, out Action<string> setSelected)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        var buttons = new List<(string key, Button b)>();
        void Apply(string sel)
        {
            foreach (var (k, b) in buttons) b.Classes.Set("selected", k == sel);
        }
        foreach (var (k, l) in items)
        {
            var b = new Button { Content = new TextBlock { Text = l, FontSize = 12.5, FontWeight = FontWeight.SemiBold } };
            b.Classes.Add("segment");
            var key = k;
            b.Click += (_, _) => { Apply(key); onSelect(key); };
            buttons.Add((k, b));
            panel.Children.Add(b);
        }
        Apply(selected);
        setSelected = Apply;
        return new Border { Child = panel, CornerRadius = new CornerRadius(7), BorderBrush = LineStrongBrush, BorderThickness = new Thickness(1), Background = Brushes.White, ClipToBounds = true };
    }

    public static Border Separator(bool vertical = true) => vertical
        ? new Border { Width = 1, Background = LineBrush, Margin = new Thickness(6, 4) }
        : new Border { Height = 1, Background = LineBrush, Margin = new Thickness(0, 6) };

    public static TextBox SearchBox(string watermark, Action<string> onChanged, double width = 230)
    {
        var tb = new TextBox { Watermark = watermark, Width = width, InnerLeftContent = new PathIcon { Data = Geo(Icons.Magnify), Width = 15, Height = 15, Margin = new Thickness(8, 0, 0, 0), Foreground = MutedBrush } };
        tb.Classes.Add("search");
        var timer = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        timer.Tick += (_, _) => { timer.Stop(); onChanged(tb.Text ?? ""); };
        tb.TextChanged += (_, _) => { timer.Stop(); timer.Start(); };
        tb.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Escape) { tb.Text = ""; } };
        return tb;
    }

    public static Ellipse Dot(string? color, double size = 10) => new() { Width = size, Height = size, Fill = B(C(color, Color.Parse("#9AA7B8"))), VerticalAlignment = VerticalAlignment.Center };

    /// <summary>Mischfarbe für dezente Hintergründe.</summary>
    public static Color Lighten(Color c, double amount) => Color.FromRgb(
        (byte)(c.R + (255 - c.R) * amount), (byte)(c.G + (255 - c.G) * amount), (byte)(c.B + (255 - c.B) * amount));

    public static Color Darken(Color c, double amount) => Color.FromRgb((byte)(c.R * (1 - amount)), (byte)(c.G * (1 - amount)), (byte)(c.B * (1 - amount)));
}
