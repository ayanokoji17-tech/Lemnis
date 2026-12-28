namespace Lemnis;

// 0.14.48: "Speed first" switch (Settings > Tabs). On by default: the engine starts without the RAM-saving
// switches (process-per-site, renderer limit, no back/forward cache) and with GPU rasterization requested.
// Takes effect after a restart. For an A/B test use bench.bat (plain engine) and the >speed report.
public partial class MainWindow
{
    partial void AddMoreSettingsRowsLater2()
    {
        AddRow("Tabs", "speed", "Speed", "\uE945", "\uE945",
            "Speed first", "Page speed over memory: no RAM-saving engine switches, GPU drawing requested. Uses more RAM. Restart to apply",
            SettingCheck(_settings.SpeedFirst, v => _settings.SpeedFirst = v),
            extraWords: "speed fast performance speedometer benchmark gpu memory ram low memory");
        AddMoreSettingsRowsLater3();
    }

    partial void AddMoreSettingsRowsLater3();
}
