using System.Windows;

namespace Lemnis;

// Energy saver (0.14.84, queue 5 item 59). Settings > Tabs > "Energy saver": Off / When on battery / Always.
// While it is active, background tabs go to sleep after 1 minute instead of the usual idle time (OnSuspendTickAsync in
// MainWindow.Sleep.cs), which stops their CPU use and so saves battery. "When on battery" follows Windows' power state
// (SystemParameters.PowerLineStatus), checked on every sleep tick, so plugging in or unplugging needs no restart.
// Sites in the keep-awake list (playing media, calls) are still never put to sleep. No other engine switches change.
public partial class MainWindow
{
    private static readonly string[] EnergyChoices = { "Off", "When on battery", "Always" };

    private bool EnergySaverActive()
    {
        switch (_settings.EnergySaver)
        {
            case "Always": return true;
            case "When on battery":
                try { return SystemParameters.PowerLineStatus == PowerLineStatus.Offline; }
                catch { return false; }
            default: return false;
        }
    }

    partial void AddMoreSettingsRowsLater20()
    {
        AddRow("Tabs", "energy", "Energy saver", "\uE945", "\uE83F",
            "Energy saver", "Puts background tabs to sleep after 1 minute (instead of the normal idle time) to save battery. Playing and keep-awake tabs stay awake",
            SettingCombo(EnergyChoices, _settings.EnergySaver, v => _settings.EnergySaver = v),
            extraWords: "energy saver battery power saving sleep tabs laptop efficiency");
        AddMoreSettingsRowsLater21();
    }

    partial void AddMoreSettingsRowsLater21();
}
