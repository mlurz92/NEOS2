using NEOS.App.Shell;
namespace NEOS.App.Modules;
public sealed class AnalysisModule : ModuleView { public override string Key => "analysis"; public override string Title => "Auswertungen"; protected override void Build() { } public override Task Reload() => Task.CompletedTask;
}
public sealed class SettingsModule : ModuleView { public void OpenSection(string key) { } public override string Key => "settings"; public override string Title => "Einstellungen"; protected override void Build() { } public override Task Reload() => Task.CompletedTask;
}
