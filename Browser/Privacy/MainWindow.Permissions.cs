using Microsoft.Web.WebView2.Core;

namespace Lemnis;

// Site permissions (0.14.7).
//  - Every camera / microphone / location / notification / ... answer given in WebView2's own prompt is saved in the profile
//    (SavesInProfile = true), so a site asks once. InPrivate tabs never save.
//  - ">permissions" or Settings > Privacy > "Site permissions" lists every remembered answer (site · permission · Allowed/Blocked);
//    Enter opens the site, Ctrl+Delete resets that answer to "Ask". Per-site changes are also in the site-info popup (>site).
public partial class MainWindow
{
    private void WirePermissions(BrowserTab tab, CoreWebView2 core)
    {
        core.PermissionRequested += (s, e) =>
        {
            try
            {
                if (e.PermissionKind == CoreWebView2PermissionKind.Notifications)
                {
                    var deferral = e.GetDeferral();
                    try
                    {
                        string origin = e.Uri ?? "";
                        string host = Uri.TryCreate(origin, UriKind.Absolute, out var u) ? u.Host : origin;
                        bool allow = AskNotificationPermission(origin, host, tab.IsPrivate, out _);
                        e.State = allow ? CoreWebView2PermissionState.Allow : CoreWebView2PermissionState.Deny;
                        e.SavesInProfile = !tab.IsPrivate;
                        e.Handled = true;
                    }
                    catch
                    {
                        try { e.State = CoreWebView2PermissionState.Deny; e.SavesInProfile = !tab.IsPrivate; } catch { }
                    }
                    finally { try { deferral.Complete(); } catch { } }
                    return;
                }

                // keep WebView2's default prompt for other kinds; only decide whether the answer is remembered
                e.SavesInProfile = !tab.IsPrivate;
            }
            catch
            {
                // older runtime: default behaviour
            }
        };
    }

    private CoreWebView2? ProfileCore() =>
        (_active is { IsPrivate: false } a ? a.View.CoreWebView2 : null)
        ?? AllTabsForEngine().Where(t => !t.IsPrivate).Select(t => t.View.CoreWebView2).FirstOrDefault(c => c != null);

    private async Task ShowPermissionsPanelAsync()
    {
        var core = ProfileCore();
        if (core is null)
        {
            ShowToast("Open a page first, then try again");
            return;
        }

        var items = new List<PanelItem>();
        try
        {
            var all = await core.Profile.GetNonDefaultPermissionSettingsAsync();
            foreach (var p in all.OrderBy(p => p.PermissionOrigin).ThenBy(p => p.PermissionKind.ToString()))
            {
                string state = p.PermissionState switch
                {
                    CoreWebView2PermissionState.Allow => "Allowed",
                    CoreWebView2PermissionState.Deny => "Blocked",
                    _ => "Ask",
                };
                string site = p.PermissionOrigin;
                if (Uri.TryCreate(site, UriKind.Absolute, out var u)) site = u.Host;
                items.Add(new PanelItem
                {
                    Title = $"{site} · {PermissionName(p.PermissionKind)}",
                    Subtitle = $"{state} · {p.PermissionOrigin}",
                    Tag = p,
                });
            }
        }
        catch
        {
            ShowToast("This WebView2 runtime cannot list permissions. Update the WebView2 Runtime");
            return;
        }

        string hint = items.Count == 0
            ? "No site has been allowed or blocked anything yet"
            : "Search sites · Enter opens the site · Ctrl+Delete resets to Ask";
        if (_isolationActive) hint += " · this Space's profile only";

        ShowListPanel("Site permissions", hint,
            q => items.Where(i => q.Length == 0 || i.Title.Contains(q, StringComparison.OrdinalIgnoreCase) || i.Subtitle.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList(),
            (it, newTab) =>
            {
                if (it.Tag is CoreWebView2PermissionSetting p) _ = AddTabAsync(p.PermissionOrigin, _current?.Name, true);
            },
            it =>
            {
                if (it.Tag is not CoreWebView2PermissionSetting p) return;
                items.Remove(it);
                _ = ResetPermissionAsync(core, p);
            });
    }

    private async Task ResetPermissionAsync(CoreWebView2 core, CoreWebView2PermissionSetting p)
    {
        try
        {
            await core.Profile.SetPermissionStateAsync(p.PermissionKind, p.PermissionOrigin, CoreWebView2PermissionState.Default);
            ShowToast($"{PermissionName(p.PermissionKind)} reset to Ask");
        }
        catch
        {
            ShowToast("Could not reset this permission");
        }
    }
}
