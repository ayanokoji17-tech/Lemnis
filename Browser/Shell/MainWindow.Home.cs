using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Lemnis;

// Homepage + Home button (0.14.85, queue 5 item 60).
// Settings > General > "Homepage" (address, empty = the Lemnis start page) and "Show Home button" (default off).
// The Home button sits right after Reload in the top bar; Alt+Home and >home do the same. New tabs, new windows and
// startup are NOT changed: they keep opening the start page (user preference), the homepage is only where Home goes.
public partial class MainWindow
{
    private Button? _homeButton;

    private void GoHome()
    {
        CloseOverlays();
        string text = (_settings.HomePageUrl ?? "").Trim();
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
            int at = TopNavArrows.Children.IndexOf(ReloadButton);
            TopNavArrows.Children.Insert(at >= 0 ? at + 1 : TopNavArrows.Children.Count, _homeButton);
        }
        _homeButton.Visibility = Visibility.Visible;
    }

    partial void AddMoreSettingsRowsLater21()
    {
        AddRow("General", "home", "Home", "\uE80F", "\uE80F",
            "Homepage", "Address that the Home button, Alt+Home and >home open. Empty = the Lemnis start page. New tabs still open the start page",
            SettingText(_settings.HomePageUrl, v => _settings.HomePageUrl = v, 300),
            extraWords: "homepage home page start address url");
        AddRow("General", "home", "Home", "\uE80F", "\uE80F",
            "Show Home button", "Adds a Home button next to Reload",
            SettingCheck(_settings.ShowHomeButton, v => { _settings.ShowHomeButton = v; UpdateHomeButton(); }),
            extraWords: "home button toolbar homepage");
        AddMoreSettingsRowsLater22();
    }

    partial void AddMoreSettingsRowsLater22();
}
