using System.Windows;

namespace Lemnis;

// Start page handling: new tabs / new Spaces / app launch show the Lemnis
// search page (the Dia / Zen bar overlay) instead of loading a website.
public partial class MainWindow
{
    private static bool IsStartPageUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return true;
        return url.StartsWith("about:blank", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The address used for "Home" mode and the Home button; HomePageUrl and DefaultHomeUrl are kept in sync.</summary>
    private string HomeTargetUrl =>
        !string.IsNullOrWhiteSpace(_settings.HomePageUrl) ? _settings.HomePageUrl.Trim()
        : (_settings.DefaultHomeUrl ?? "").Trim();

    private bool UseHomeForNewTabs =>
        string.Equals(_settings.NewTabMode, "Home", StringComparison.OrdinalIgnoreCase) && HomeTargetUrl.Length > 0;

    private void ShowStartPage()
    {
        // "Home" mode opens the Home URL in blank non-private tabs; "Zen bar" and "Dia bar" use the overlay start bar.
        if (UseHomeForNewTabs && _active is not { IsPrivate: true })
        {
            if (_active != null && string.IsNullOrEmpty(_active.Url))
            {
                _active.Url = HomeTargetUrl;
                try { _active.View.CoreWebView2?.Navigate(HomeTargetUrl); } catch { }
            }
            if (_ready) CloseOverlays();
            return;
        }

        if (string.Equals(_settings.NewTabMode, "Zen bar", StringComparison.OrdinalIgnoreCase))
        {
            ZenBox.Text = "";
            ShowOverlay(ZenOverlay);
            FocusLater(ZenBox);
        }
        else
        {
            DiaBox.Text = "";
            ShowOverlay(DiaOverlay);
            FocusLater(DiaBox);
        }
    }
}
