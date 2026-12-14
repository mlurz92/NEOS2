using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using NEOS.App.Shell;

namespace NEOS.App;

public partial class App : Application
{
    public override void Initialize()
    {
        // Deutsche Zahlen-/Datumsformate unabhängig von der Systemsprache des Arbeitsplatzes
        var de = System.Globalization.CultureInfo.GetCultureInfo("de-DE");
        System.Globalization.CultureInfo.DefaultThreadCurrentCulture = de;
        System.Globalization.CultureInfo.DefaultThreadCurrentUICulture = de;
        System.Globalization.CultureInfo.CurrentCulture = de;
        System.Globalization.CultureInfo.CurrentUICulture = de;
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.ShutdownMode = Avalonia.Controls.ShutdownMode.OnMainWindowClose;
            var w = new MainWindow();
            desktop.MainWindow = w;
        }
        base.OnFrameworkInitializationCompleted();
    }
}
