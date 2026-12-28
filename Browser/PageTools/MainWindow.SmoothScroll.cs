namespace Lemnis;

// Smooth scrolling switch (0.14.94, queue 6 item 72). Settings > Keyboard & Mouse > "Smooth scrolling" (default ON, as the engine).
// Off adds the Chromium switch --disable-smooth-scrolling in BuildBrowserArguments (MainWindow.Extensions.cs): wheel and keyboard
// scrolling jump instead of gliding, which feels snappier and uses a little less CPU. Restart to apply. UNVERIFIED that this
// WebView2 runtime honours the switch.
public partial class MainWindow
{
    partial void AddMoreSettingsRowsLater25()
    {
        AddRow("Keyboard & Mouse", "mouse", "Scrolling", "\uE962", "\uE962",
            "Smooth scrolling", "Pages glide while scrolling. Turn off for instant jumps. Restart to apply",
            SettingCheck(_settings.SmoothScrolling, v => _settings.SmoothScrolling = v),
            extraWords: "smooth scrolling scroll glide animation wheel instant");
        AddMoreSettingsRowsLater26();
    }

    partial void AddMoreSettingsRowsLater26();
}
