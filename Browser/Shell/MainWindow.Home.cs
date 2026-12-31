using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Lemnis;

// Homepage + Home button (0.14.85, queue 5 item 60).
// Settings > General > "Homepage" / "Default start / home URL" (kept in sync) and "Show Home button".
// The Home button sits right after Reload in the top bar; Alt+Home and >home do the same. New tabs also open this
// address when "New tab opens" is set to "Home" (the default); choose "Zen bar" or "Dia bar" for the built-in start bar.
public partial class MainWindow
{
    private Button? _homeButton;

    private void GoHome()
    {
        CloseOverlays();
        string text = HomeTargetUrl;
        if (text.Length == 0) { ShowStartPage(); return; }
        _ = NavigateActiveAsync(text);
    }

    private void UpdateHomeButton()
    {
        if (!_settings.ShowHomeButton)
        {
            if (_homeButton != null) _homeButton.Visibility = Visibility.Collapsed;
            return;
        }
        if (_homeButton == null)
        {
            _homeButton = new Button { Content = "\uE80F", FontFamily = SiteIconFont, Focusable = false, ToolTip = "Home (Alt+Home)" };
            if (TryFindResource("GhostButton") is Style st) _homeButton.Style = st;
            System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(_homeButton, true);
            _homeButton.Click += (_, _) => GoHome();
            var host = AddressControlHost;
            int at = _settings.VerticalTabs ? host.Children.IndexOf(ReloadButton) : -1;
            host.Children.Insert(at >= 0 ? at + 1 : host.Children.Count, _homeButton);
        }
        _homeButton.Visibility = Visibility.Visible;
        UpdateToolbarExtras();
    }

    private void AddHomeSettingsRows()
    {
        AddRow("General", "home", "Home", "\uE80F", "\uE80F",
            "Homepage", "Address opened by the Home button, Alt+Home, >home, and new tabs in \"Home\" mode. Same address as Default start / home URL",
            SettingText(() => _settings.HomePageUrl, v =>
            {
                _settings.HomePageUrl = v;
                _settings.DefaultHomeUrl = v;
                if (DefaultHomeUrlBox.Text != v) DefaultHomeUrlBox.Text = v;
            }, 300),
            extraWords: "homepage home page start address url");
        AddRow("General", "home", "Home", "\uE80F", "\uE80F",
            "Show Home button", "Adds a Home button next to Reload",
            SettingCheck(() => _settings.ShowHomeButton, v => { _settings.ShowHomeButton = v; UpdateHomeButton(); }),
            extraWords: "home button toolbar homepage");
    }

}
