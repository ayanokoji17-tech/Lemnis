using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Lemnis;

// The Home button opens the built-in start page; Alt+Home and >home do the same.
public partial class MainWindow
{
    private Button? _homeButton;

    private void GoHome()
    {
        CloseOverlays();
        ShowStartPage();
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
            "Show Home button", "Adds a Home button next to Reload",
            SettingCheck(() => _settings.ShowHomeButton, v => { _settings.ShowHomeButton = v; UpdateHomeButton(); }),
            extraWords: "home button toolbar homepage");
    }

}
