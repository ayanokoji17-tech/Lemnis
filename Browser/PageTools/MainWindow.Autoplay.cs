namespace Lemnis;

// Block autoplay with sound (0.14.53). Settings > Browsing > "Block autoplay with sound" (default OFF, restart to apply).
// Adds --autoplay-policy=document-user-activation-required to the engine arguments (BuildBrowserArguments): a page may
// not start audio until you have clicked or pressed a key on it; muted videos still play. Sites you gave the Autoplay
// permission in the site info popup keep their own setting. UNVERIFIED that the WebView2 runtime honours the switch.
public partial class MainWindow
{
    partial void AddMoreSettingsRowsLater5()
    {
        AddRow("Browsing", "autoplay", "Autoplay", "\uE768", "\uE768",
            "Block autoplay with sound", "Videos and audio may not start with sound until you click on the page. Muted videos still play. Restart to apply",
            SettingCheck(_settings.BlockAutoplaySound, v => _settings.BlockAutoplaySound = v),
            extraWords: "autoplay auto play sound video audio block mute media");
        AddMoreSettingsRowsLater6();
    }

    partial void AddMoreSettingsRowsLater6();
}
