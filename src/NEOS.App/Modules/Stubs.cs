using NEOS.App.Shell;
namespace NEOS.App.Modules;
public sealed class AnalysisModule : ModuleView { public override string Key => "analysis"; public override string Title => "Auswertungen"; protected override void Build() { } public override Task Reload() => Task.CompletedTask;
}
