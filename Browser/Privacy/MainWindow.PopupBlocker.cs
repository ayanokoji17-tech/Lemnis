using Microsoft.Web.WebView2.Core;

namespace Lemnis;

// Pop-up blocker (0.14.50). A new window/tab that a page opens WITHOUT a click or key press (CoreWebView2
// NewWindowRequested.IsUserInitiated == false, e.g. window.open from a timer or on page load) is dropped and a toast
// offers "Always allow" for that site (BrowserSettings.PopupAllowedSites). Clicks on links and sign-in buttons are
// user-initiated and are never touched. Switch: Settings > Browsing > "Block pop-ups".
public partial class MainWindow
{
    private readonly Dictionary<string, DateTime> _popupToastAt = new();

    /// <summary>True when the request was blocked (caller must stop). Marks the request handled.</summary>
    private bool BlockPopupIfNeeded(BrowserTab tab, CoreWebView2NewWindowRequestedEventArgs e) => BlockPopupFor(tab.Url, e);

    /// <summary>Same as BlockPopupIfNeeded for any page address (used by extra windows, 0.14.74).</summary>
    private bool BlockPopupFor(string? pageUrl, CoreWebView2NewWindowRequestedEventArgs e)
    {
        if (!_settings.BlockPopups || e.IsUserInitiated || IsAuthPopupUri(e.Uri)) return false;
        string host = UrlUtil.HostOf(pageUrl);
        if (host.Length > 0 && _settings.PopupAllowedSites.Contains(host)) return false;
        e.Handled = true;   // handled without a new WebView2 = the popup is simply not created
        if (host.Length == 0) host = "this page";
        // One toast per site per 10 seconds, so a page that keeps trying cannot flood the screen.
        if (_popupToastAt.TryGetValue(host, out var last) && (DateTime.Now - last).TotalSeconds < 10) return true;
        _popupToastAt[host] = DateTime.Now;
        string allowHost = UrlUtil.HostOf(pageUrl);
        ShowToast("Pop-up blocked on " + host,
            allowHost.Length == 0 ? null : () => { _settings.PopupAllowedSites.Add(allowHost); QueueSave(); ShowToast("Pop-ups allowed on " + allowHost); },
            "Always allow", seconds: 7);
        return true;
    }

    partial void AddMoreSettingsRowsLater3()
    {
        AddRow("Browsing", "popups", "Pop-ups", "\uE71B", "\uE71B",
            "Block pop-ups", "Stops pages from opening windows or tabs on their own (without a click). Allow a site from the toast",
            SettingCheck(_settings.BlockPopups, v => _settings.BlockPopups = v),
            extraWords: "popup pop-up blocker window open ads redirect");
        AddRow("Privacy", "cookies3", "Cookies", "\uE72E", "\uE72E",
            "Block third-party cookies", "Stops ads and trackers on other sites from setting cookies while you browse a site. Some sign-in and embedded pages may break. Restart to apply",
            SettingCheck(_settings.BlockThirdPartyCookies, v => _settings.BlockThirdPartyCookies = v),
            extraWords: "third party cookies tracking block cross-site privacy cookie");
        AddMoreSettingsRowsLater4();
    }

    partial void AddMoreSettingsRowsLater4();
}
