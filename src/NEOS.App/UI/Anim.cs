using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Avalonia.Threading;

namespace NEOS.App.UI;

/// <summary>
/// Dezente, kurze Übergänge (Modulwechsel, Dialoge, Hinweise). Abschaltbar über die Benutzereinstellung
/// „Animationen“ (z. B. für Remote-Desktop-Sitzungen mit Softwaredarstellung).
/// </summary>
public static class Anim
{
    public static bool Enabled { get; set; } = true;

    static readonly Easing Out = new CubicEaseOut();
    static readonly Easing In = new CubicEaseIn();

    static Transitions Make(int ms, Easing easing, bool transform = true)
    {
        var t = new Transitions { new DoubleTransition { Property = Visual.OpacityProperty, Duration = TimeSpan.FromMilliseconds(ms), Easing = easing } };
        if (transform) t.Add(new TransformOperationsTransition { Property = Visual.RenderTransformProperty, Duration = TimeSpan.FromMilliseconds(ms), Easing = easing });
        return t;
    }

    /// <summary>Führt die Aktion nach dem nächsten Layout-/Renderdurchlauf aus, damit Startwerte wirksam sind.</summary>
    static void NextFrame(Control c, Action a)
    {
        var top = TopLevel.GetTopLevel(c);
        if (top != null) top.RequestAnimationFrame(_ => a());
        else Dispatcher.UIThread.Post(a, DispatcherPriority.Background);
    }

    /// <summary>Einblenden mit leichter Aufwärtsbewegung (Modulwechsel).</summary>
    public static void FadeIn(Control c, double dy = 10, int ms = 230, double scale = 1.0)
    {
        if (!Enabled) { c.Transitions = null; c.Opacity = 1; c.RenderTransform = null; return; }
        c.Transitions = null;
        c.Opacity = 0;
        c.RenderTransform = TransformOperations.Parse(scale != 1.0 ? $"translateY({dy}px) scale({scale})" : $"translateY({dy}px)");
        NextFrame(c, () =>
        {
            c.Transitions = Make(ms, Out);
            c.Opacity = 1;
            c.RenderTransform = TransformOperations.Parse(scale != 1.0 ? "translateY(0px) scale(1)" : "translateY(0px)");
        });
    }

    /// <summary>Ausblenden; danach Rückruf (z. B. unsichtbar schalten/entfernen).</summary>
    public static void FadeOut(Control c, int ms = 120, Action? done = null, double dy = 0)
    {
        if (!Enabled) { done?.Invoke(); return; }
        c.Transitions = Make(ms, In, dy != 0);
        c.Opacity = 0;
        if (dy != 0) c.RenderTransform = TransformOperations.Parse($"translateY({dy}px)");
        DispatcherTimer.RunOnce(() => done?.Invoke(), TimeSpan.FromMilliseconds(ms + 20));
    }

    /// <summary>Dialogkarte: Einblenden mit leichtem Vergrößern; Hintergrundabdunklung blendet separat ein.</summary>
    public static void PopIn(Control card, Control? backdrop = null)
    {
        if (!Enabled) return;
        if (backdrop != null)
        {
            backdrop.Opacity = 0;
            NextFrame(backdrop, () => { backdrop.Transitions = Make(160, Out, false); backdrop.Opacity = 1; });
        }
        card.Opacity = 0;
        card.RenderTransform = TransformOperations.Parse("translateY(8px) scale(0.97)");
        NextFrame(card, () =>
        {
            card.Transitions = Make(200, Out);
            card.Opacity = 1;
            card.RenderTransform = TransformOperations.Parse("translateY(0px) scale(1)");
        });
    }

    /// <summary>Hinweis (Toast) von rechts einschieben.</summary>
    public static void SlideIn(Control c, double dx = 40)
    {
        if (!Enabled) return;
        c.Opacity = 0;
        c.RenderTransform = TransformOperations.Parse($"translateX({dx}px)");
        NextFrame(c, () =>
        {
            c.Transitions = Make(240, Out);
            c.Opacity = 1;
            c.RenderTransform = TransformOperations.Parse("translateX(0px)");
        });
    }

    public static void SlideOut(Control c, Action done, double dx = 40)
    {
        if (!Enabled) { done(); return; }
        c.Transitions = Make(160, In);
        c.Opacity = 0;
        c.RenderTransform = TransformOperations.Parse($"translateX({dx}px)");
        DispatcherTimer.RunOnce(done, TimeSpan.FromMilliseconds(180));
    }

    /// <summary>Weiches Verschieben eines Elements (z. B. Auswahlbalken der Navigation).</summary>
    public static void MoveY(Control c, double y, bool animate = true)
    {
        c.Transitions = animate && Enabled
            ? new Transitions { new TransformOperationsTransition { Property = Visual.RenderTransformProperty, Duration = TimeSpan.FromMilliseconds(260), Easing = new CubicEaseInOut() },
                                new DoubleTransition { Property = Visual.OpacityProperty, Duration = TimeSpan.FromMilliseconds(160) } }
            : null;
        c.RenderTransform = TransformOperations.Parse($"translateY({y.ToString(System.Globalization.CultureInfo.InvariantCulture)}px)");
    }
}
