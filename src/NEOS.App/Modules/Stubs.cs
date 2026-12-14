using NEOS.App.Shell;
namespace NEOS.App.Modules;
public sealed class OverviewModule : ModuleView { public override string Key => "overview"; public override string Title => "Übersicht"; protected override void Build() { } public override Task Reload() => Task.CompletedTask;
}
public sealed class DayModule : ModuleView { public override string Key => "day"; public override string Title => "Tagesplanung"; protected override void Build() { } public override Task Reload() => Task.CompletedTask;
}
public sealed class MonthModule : ModuleView { public override string Key => "month"; public override string Title => "Monatsplanung"; protected override void Build() { } public override Task Reload() => Task.CompletedTask;
}
public sealed class InterventionsModule : ModuleView { public override string Key => "interventions"; public override string Title => "Interventionen"; protected override void Build() { } public override Task Reload() => Task.CompletedTask;
}
public sealed class PatientsModule : ModuleView { public override string Key => "patients"; public override string Title => "Patienten"; protected override void Build() { } public override Task Reload() => Task.CompletedTask;
    public void SelectPatient(long id) { }
}
public sealed class ConsentsModule : ModuleView { public override string Key => "consents"; public override string Title => "Aufklärungen"; protected override void Build() { } public override Task Reload() => Task.CompletedTask;
}
public sealed class WeekplanModule : ModuleView { public override string Key => "weekplan"; public override string Title => "Wochenplan"; protected override void Build() { } public override Task Reload() => Task.CompletedTask;
}
public sealed class DutiesModule : ModuleView { public override string Key => "duties"; public override string Title => "Dienstplanung"; protected override void Build() { } public override Task Reload() => Task.CompletedTask;
}
public sealed class TasksModule : ModuleView { public override string Key => "tasks"; public override string Title => "Aufgaben"; protected override void Build() { } public override Task Reload() => Task.CompletedTask;
}
public sealed class AnalysisModule : ModuleView { public override string Key => "analysis"; public override string Title => "Auswertungen"; protected override void Build() { } public override Task Reload() => Task.CompletedTask;
}
public sealed class SettingsModule : ModuleView { public override string Key => "settings"; public override string Title => "Einstellungen"; protected override void Build() { } public override Task Reload() => Task.CompletedTask;
}
