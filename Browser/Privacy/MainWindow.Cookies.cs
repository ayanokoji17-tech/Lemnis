using System.Text.Json;
using Microsoft.Web.WebView2.Core;

namespace Lemnis;

// Cookies and site data per site (0.14.15): ">cookies" or page menu.
public partial class MainWindow
{
    private async Task ShowCookiesPanelAsync()
    {
        var core = _active?.View.CoreWebView2;
        if (core == null) { ShowToast("Open a web page first"); return; }
        var all = await core.CookieManager.GetCookiesAsync(null);
        var items = all.GroupBy(c => c.Domain.TrimStart('.')).OrderBy(g => g.Key)
            .Select(g => new PanelItem { Title = g.Key, Subtitle = g.Count() + " cookies: " + string.Join(", ", g.Select(c => c.Name).Take(6)), Tag = g.ToList() })
            .ToList();
        ShowListPanel("Cookies and site data", "Enter opens the site · Ctrl+Delete removes its cookies and storage",
            q => items.Where(i => i.Title.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList(),
            (it, newTab) => OpenUrlFromPanel("https://" + it.Title, true),
            async it =>
            {
                if (it.Tag is not List<CoreWebView2Cookie> cookies) return;
                try
                {
                    foreach (var c in cookies) core.CookieManager.DeleteCookie(c);
                    items.Remove(it);
                    await core.CallDevToolsProtocolMethodAsync("Storage.clearDataForOrigin",
                        JsonSerializer.Serialize(new { origin = "https://" + it.Title, storageTypes = "all" }));
                }
                catch { ShowToast("Could not remove all data for " + it.Title); }
            });
    }
}
