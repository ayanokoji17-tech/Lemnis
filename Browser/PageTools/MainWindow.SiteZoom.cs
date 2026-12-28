using Microsoft.Web.WebView2.Core;

namespace Lemnis;

// Remember zoom per site (0.14.63). Ctrl+Plus/Minus/0 already saved a zoom per host (PageZoomByHost, MainWindow.Features.cs)
// and ApplySavedZoom ran when a tab was activated. Missing until now: (1) Ctrl+mouse-wheel / pinch zoom inside the page was
// not saved, (2) navigating to another site in the same tab kept the old site's zoom. Now every zoom change the page or the
// engine makes is stored for the current host (100% removes the entry), and each finished navigation applies the new host's saved zoom.
public partial class MainWindow
{
    private void WireSiteZoom(BrowserTab tab, CoreWebView2 core)
    {
        bool applying = false;
        core.NavigationCompleted += (s, e) =>
        {
            if (!e.IsSuccess) return;
            applying = true;
            try { ApplySavedZoom(tab); } catch { }
            applying = false;
        };
        tab.View.ZoomFactorChanged += (s, e) =>
        {
            if (applying) return;
            string host = UrlUtil.HostOf(tab.Url);
            if (host.Length == 0) return;
            double z = Math.Round(tab.View.ZoomFactor * 100.0) / 100.0;
            if (Math.Abs(z - 1.0) < 0.005) { if (_settings.PageZoomByHost.Remove(host)) QueueSave(); }
            else if (!_settings.PageZoomByHost.TryGetValue(host, out var old) || Math.Abs(old - z) > 0.001)
            {
                _settings.PageZoomByHost[host] = z;
                QueueSave();
            }
        };
    }
}
