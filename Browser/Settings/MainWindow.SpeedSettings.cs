namespace Lemnis;

// 0.14.48: "Speed first" switch (Settings > Tabs). Off by default: skips RAM-saving switches and overrides the GPU blocklist.
// Takes effect after a restart. For an A/B test use bench.bat (plain engine) and the >speed report.
public partial class MainWindow
{
    private void AddSpeedSettingsRows()
    {
        AddRow("Tabs", "speed", "Speed", "\uE945", "\uE945",
            "Speed first", "Skip RAM-saving engine limits and override the GPU blocklist. Uses more RAM. Restart to apply",
            SettingCheck(() => _settings.SpeedFirst, v => _settings.SpeedFirst = v),
            extraWords: "speed fast performance speedometer benchmark gpu memory ram low memory");
    }

}
