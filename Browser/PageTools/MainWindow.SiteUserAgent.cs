using System.Text.RegularExpressions;
using Microsoft.Web.WebView2.Core;

namespace Lemnis;

// Desktop / mobile site per host (0.14.40). WebView2 already sends a desktop user agent, so the page menu toggle is
// "Request mobile site": the host is saved in BrowserSettings.MobileSiteHosts and every visit to it uses a phone
// (Android Chrome) user agent built from the engine's own one, so the version number stays correct. Toggling again
// goes back to the desktop site. The agent is switched in NavigationStarting (CoreWebView2Settings.UserAgent) and the
// page reloads on toggle. UNVERIFIED: whether a change made in NavigationStarting already applies to that first
// request on a cross-site navigation; if a site needs a reload to switch, move the switch to WebResourceRequested.
public partial class MainWindow
{
    private string? _defaultUserAgent;

    private void WireSiteUserAgent(CoreWebView2 core)
    {
        try { _defaultUserAgent ??= core.Settings.UserAgent; } catch { }
        core.NavigationStarting += (s, e) => ApplySiteUserAgent(core, e.Uri);
    }

    private static string MobileUserAgentFrom(string ua)
    {
        string m = Regex.Replace(ua, @"\([^)]*Windows[^)]*\)", "(Linux; Android 10; K)");
        m = Regex.Replace(m, @"\s*Edg/[\d.]+", "");
        if (!m.Contains(" Mobile ")) m = m.Replace(" Safari/", " Mobile Safari/");
        return m;
    }

    private void ApplySiteUserAgent(CoreWebView2 core, string? url)
    {
        if (string.IsNullOrEmpty(_defaultUserAgent)) return;
        string host = UrlUtil.HostOf(url);
        if (host.Length == 0) return;
        string want = _settings.MobileSiteHosts.Contains(host) ? MobileUserAgentFrom(_defaultUserAgent) : _defaultUserAgent;
        try { if (core.Settings.UserAgent != want) core.Settings.UserAgent = want; } catch { }
    }

    private bool ActiveSiteIsMobile => _settings.MobileSiteHosts.Contains(UrlUtil.HostOf(_active?.Url));

    private void ToggleMobileSite()
    {
        string host = UrlUtil.HostOf(_active?.Url);
        var core = _active?.View.CoreWebView2;
        if (host.Length == 0 || core is null) { ShowToast("Open a web page first"); return; }
        bool mobile = !_settings.MobileSiteHosts.Contains(host);
        if (mobile) _settings.MobileSiteHosts.Add(host); else _settings.MobileSiteHosts.Remove(host);
        QueueSave();
        ApplySiteUserAgent(core, _active!.Url);
        try { core.Reload(); } catch { }
        ShowToast(mobile ? "Mobile site for " + host : "Desktop site for " + host);
    }
}
