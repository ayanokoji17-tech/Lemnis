namespace Lemnis;

// Force dark mode for web pages (0.14.80, queue 5 item 55). Settings > Appearance > "Dark mode for all pages". Engine
// switch: adds the Chromium feature WebContentsForceDark to --enable-features (BuildBrowserArguments), so websites without a
// dark theme are drawn dark (images are mostly left alone). Restart to apply. UNVERIFIED that this WebView2 runtime honours it;
// if pages look wrong, turn it off. Sites that already have a dark theme follow Light and dark in Settings > Appearance.
public partial class MainWindow
{
    partial void AddMoreSettingsRowsLater17()
    {
        AddRow("Appearance", "forcedark", "Dark pages", "\uE790", "\uE708",
            "Dark mode for all pages", "Draws websites that have no dark theme in dark colours. Restart to apply. Some pages may look odd; turn off if so",
            SettingCheck(_settings.ForceDarkPages, v => _settings.ForceDarkPages = v),
            extraWords: "force dark mode night web contents darken pages theme");
        AddMoreSettingsRowsLater18();
    }

    partial void AddMoreSettingsRowsLater18();
}
