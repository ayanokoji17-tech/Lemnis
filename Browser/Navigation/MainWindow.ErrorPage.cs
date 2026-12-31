using System.Net.NetworkInformation;
using System.Text.Json;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;

namespace Lemnis;

// Custom offline / error page (0.14.96, queue 6 item 74). When a top-level navigation fails because the site cannot be reached
// (no network, name not found, refused, timeout, reset, bad response), the engine's own error document is restyled with the
// browser theme: big title, short plain explanation, the address, a "Try again" button, and it retries by itself when Windows
// reports the network is back. The page is NOT replaced by loading new HTML (that would change the address to about:blank,
// which the start-page logic treats as a new tab); the script rewrites the error document in place, so the failed address
// stays in the address bar and Reload / Try again retry it. Certificate errors, cancelled navigations (HTTPS-only warning,
// site blocker, downloads) and HTTP error codes such as 404 are left alone. Settings > Browsing > "Themed error page"
// (default on). UNVERIFIED on Windows: that ExecuteScriptAsync runs inside the engine's error document, and that the failed
// address is core.Source there; the default error page may flash for a moment before the script runs.
public partial class MainWindow
{
    private void WireErrorPage(CoreWebView2 core)
    {
        ulong latestNavigationId = 0;
        var cancelledNavigationIds = new HashSet<ulong>();
        core.NavigationStarting += (_, e) =>
        {
            latestNavigationId = e.NavigationId;
            if (e.Cancel) cancelledNavigationIds.Add(e.NavigationId);
        };
        core.NavigationCompleted += async (s, e) =>
        {
            if (cancelledNavigationIds.Remove(e.NavigationId) || e.IsSuccess || !_settings.CustomErrorPage
                || e.NavigationId != latestNavigationId) return;
            if (!IsReachabilityError(e.WebErrorStatus)) return;
            try
            {
                string url = core.Source ?? "";
                if (!url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return;   // chrome-error:// or about:blank: nothing to show
                if (e.NavigationId != latestNavigationId) return;
                await core.ExecuteScriptAsync(BuildErrorPageScript(url, e.WebErrorStatus));
            }
            catch { }
        };
    }

    private static bool IsReachabilityError(CoreWebView2WebErrorStatus st) => st is
        CoreWebView2WebErrorStatus.HostNameNotResolved or CoreWebView2WebErrorStatus.CannotConnect or
        CoreWebView2WebErrorStatus.ServerUnreachable or CoreWebView2WebErrorStatus.Timeout or
        CoreWebView2WebErrorStatus.ConnectionReset or CoreWebView2WebErrorStatus.ConnectionAborted or
        CoreWebView2WebErrorStatus.Disconnected or CoreWebView2WebErrorStatus.ErrorHttpInvalidServerResponse;

    private static string CssColor(Brush b, string fallback)
    {
        if (b is SolidColorBrush sb) return $"#{sb.Color.R:X2}{sb.Color.G:X2}{sb.Color.B:X2}";
        return fallback;
    }

    private string BuildErrorPageScript(string url, CoreWebView2WebErrorStatus st)
    {
        bool offline;
        try { offline = !NetworkInterface.GetIsNetworkAvailable(); } catch { offline = false; }

        string title, text;
        if (offline || st == CoreWebView2WebErrorStatus.Disconnected)
        {
            title = "You're offline";
            text = "Your computer is not connected to the internet. Check the cable, Wi-Fi or airplane mode. The page loads again by itself when you are back online.";
        }
        else if (st == CoreWebView2WebErrorStatus.HostNameNotResolved)
        {
            title = "Can't find this site";
            text = "The address could not be found. Check it for typing mistakes, or try again in a moment (a DNS or proxy setting can also cause this).";
        }
        else if (st == CoreWebView2WebErrorStatus.Timeout)
        {
            title = "This site is taking too long";
            text = "The site did not answer in time. It may be busy or your connection may be slow.";
        }
        else if (st is CoreWebView2WebErrorStatus.ConnectionReset or CoreWebView2WebErrorStatus.ConnectionAborted)
        {
            title = "The connection was interrupted";
            text = "The connection to the site was cut while loading. Trying again usually fixes it.";
        }
        else if (st == CoreWebView2WebErrorStatus.ErrorHttpInvalidServerResponse)
        {
            title = "The site sent an unexpected answer";
            text = "The server replied in a way the browser cannot read. Try again later.";
        }
        else
        {
            title = "Can't reach this site";
            text = "The site refused the connection or is down. Check your connection, a firewall or proxy, then try again.";
        }

        var (bg, fg, card, subtle) = DialogColors();
        string cBg = CssColor(bg, "#1c1c1e"), cFg = CssColor(fg, "#f2f2f7"), cCard = CssColor(card, "#2c2c2e"), cSub = CssColor(subtle, "#a1a1a6");
        string host = UrlUtil.HostOf(url);

        return "(function(){try{" +
            "var J=" + JsonSerializer.Serialize(new { title, text, url, host, cBg, cFg, cCard, cSub }) + ";" +
            "function el(t,css,tx,p){var e=document.createElement(t);e.style.cssText=css;if(tx)e.textContent=tx;if(p)p.appendChild(e);return e;}" +
            "document.title=J.title;" +
            "var d=document.documentElement;d.style.cssText='background:'+J.cBg+';color:'+J.cFg+';';" +
            "var b=document.body;while(b.firstChild)b.removeChild(b.firstChild);" +
            "b.style.cssText='margin:0;min-height:100vh;display:flex;align-items:center;justify-content:center;background:'+J.cBg+';color:'+J.cFg+';font-family:Segoe UI,system-ui,sans-serif;';" +
            "var c=el('div','max-width:480px;padding:32px;text-align:left;',null,b);" +
            "el('div','font-size:44px;line-height:1;margin-bottom:14px;opacity:.85;','\\u221E',c);" +
            "el('div','font-size:22px;font-weight:600;margin-bottom:8px;',J.title,c);" +
            "el('div','font-size:14px;line-height:1.5;color:'+J.cSub+';margin-bottom:14px;',J.text,c);" +
            "el('div','font-size:12px;color:'+J.cSub+';background:'+J.cCard+';border-radius:8px;padding:6px 10px;margin-bottom:18px;word-break:break-all;',J.url,c);" +
            "var btn=el('button','font:inherit;font-size:14px;padding:7px 18px;border:0;border-radius:8px;cursor:pointer;background:'+J.cFg+';color:'+J.cBg+';','Try again',c);" +
            "btn.onclick=function(){location.reload();};" +
            "window.addEventListener('online',function(){location.reload();});" +
            "}catch(e){}})();";
    }

    private void AddErrorPageSettingsRows()
    {
        AddRow("Browsing", "links", "Links", "\uE71B", "\uE72E",
            "Themed error page", "Show a simple page in the browser theme when a site cannot be reached, and retry when the network is back",
            SettingCheck(() => _settings.CustomErrorPage, v => _settings.CustomErrorPage = v),
            extraWords: "error page offline no internet cannot reach site not found dns connection failed retry");
    }

}
