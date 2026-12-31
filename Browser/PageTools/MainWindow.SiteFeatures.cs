using System.Windows.Media;
using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Lemnis;

public partial class MainWindow
{
        // ---------------------------------------------------------------- ad blocking & site styles

    // weak keys: a strong set kept every closed or unloaded page (and its tab) alive for the whole session
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<CoreWebView2, object> _adFilterCores = new();

    private void EnsureAdFilter(CoreWebView2 core)
    {
        if (RunFlags.Bench || !_settings.AdsEnabled || _uboActive || _adFilterCores.TryGetValue(core, out _)) return;
        try
        {
            core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
            _adFilterCores.AddOrUpdate(core, true);
        }
        catch { }
    }

    private void ApplyAdFilterToAllTabs()
    {
        foreach (var w in AllWindows.ToList())
            foreach (var tab in w.AllTabsForEngine().ToList())
                if (tab.View?.CoreWebView2 is { } core) EnsureAdFilter(core);
    }

    /// <summary>Re-applies ad-blocking cosmetic CSS to every tab in every window (current page view).</summary>
    private void ApplyAdStylesToAllTabs()
    {
        foreach (var w in AllWindows.ToList())
            foreach (var tab in w.AllTabsForEngine().ToList())
                _ = ApplySiteStylesAsync(tab);
    }

    private bool BlockIfAd(CoreWebView2 core, string pageHost, CoreWebView2WebResourceRequestedEventArgs e)
    {
        if (!_settings.AdsEnabled || _uboActive) return false;
        if (pageHost.Length > 0 && _settings.PausedAdSites.Contains(pageHost)) return false;
        if (e.ResourceContext == CoreWebView2WebResourceContext.Document) return false;
        if (!Uri.TryCreate(e.Request.Uri, UriKind.Absolute, out var u)) return false;

        string h = u.Host;
        if (!AdBlocker.IsBlocked(h)) return false;
        if (pageHost.Length > 0 &&
            (string.Equals(h, pageHost, StringComparison.OrdinalIgnoreCase) ||
             h.EndsWith("." + pageHost, StringComparison.OrdinalIgnoreCase)))
            return false;

        e.Response = core.Environment.CreateWebResourceResponse(null, 403, "Blocked", "");
        return true;
    }

    private async Task ApplySiteStylesAsync(BrowserTab tab)
    {
        var core = tab.View.CoreWebView2;
        if (core is null || RunFlags.Bench) return;
        string host = UrlUtil.HostOf(tab.Url);
        if (host.Length == 0) return;

        bool ads = _settings.AdsEnabled && !_settings.PausedAdSites.Contains(host);
        var css = new StringBuilder();
        if (ads && !_uboActive) css.Append(AdBlocker.CosmeticCss);
        if (_settings.HiddenSelectorsByHost.TryGetValue(host, out var selectors))
        {
            foreach (string sel in selectors) css.Append(sel).Append("{display:none!important}\n");
        }
        bool wantDark = _settings.DarkSites.Contains(host);
        if (wantDark) css.Append(DarkCss);
        if (_settings.CustomCssByHost.TryGetValue(host, out var customCss) && !string.IsNullOrWhiteSpace(customCss))
            css.Append('\n').Append(customCss).Append('\n');

        string js =
            "(function(){var s=document.getElementById('qb-style');" +
            "if(!s){s=document.createElement('style');s.id='qb-style';(document.head||document.documentElement).appendChild(s);}" +
            "s.textContent=" + JsonSerializer.Serialize(css.ToString()) + ";})();\n" +
            SmartDarkScript + "(" + (wantDark ? "true" : "false") + ");";
        try { await core.ExecuteScriptAsync(js); } catch { }
    }

    private async Task OnNavigationCompletedAsync(BrowserTab tab)
    {
        await ApplySiteStylesAsync(tab);
        if (tab.View.CoreWebView2 is null) return;

        if (tab.Icon is null) _ = FallbackFaviconLaterAsync(tab);   // the page gave no icon: fetch the site's own favicon so the tab shows a logo, not a letter
        QueueSave();
    }

    private static readonly System.Net.Http.HttpClient TabIconHttp = MakeTabIconClient();
    private static readonly Dictionary<string, System.Windows.Media.ImageSource?> TabIconCache = new(StringComparer.OrdinalIgnoreCase);

    private static System.Net.Http.HttpClient MakeTabIconClient()
    {
        var c = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/125.0.0.0 Safari/537.36");
        return c;
    }

    private async Task FallbackFaviconLaterAsync(BrowserTab tab)
    {
        try
        {
            var core = tab.View.CoreWebView2;
            if (core is null) return;
            long generation = tab.FaviconGeneration;
            await Task.Delay(1500);   // give the engine's own favicon a moment first
            if (IsCurrentFaviconRequest(tab, core, generation) && tab.Icon is null)
                await LoadFallbackFaviconAsync(tab, core, generation);
        }
        catch { }
    }

    /// <summary>Asks the site itself for /favicon.ico (nothing is sent to a third party). Remembered per site for the session.</summary>
    private async Task LoadFallbackFaviconAsync(BrowserTab tab, CoreWebView2 core, long generation)
    {
        try
        {
            if (tab.IsPrivate || tab.Icon != null || !IsCurrentFaviconRequest(tab, core, generation)) return;
            string host = UrlUtil.HostOf(core.Source);
            if (host.Length == 0) return;
            if (TabIconCache.TryGetValue(host, out var cached))
            {
                if (cached != null && tab.Icon is null && IsCurrentFaviconRequest(tab, core, generation))
                    SetTabFavicon(tab, core, generation, cached);
                return;
            }
            System.Windows.Media.ImageSource? found = null;
            var candidates = new List<string> { $"https://{host}/favicon.ico" };
            if (!host.StartsWith("www.", StringComparison.OrdinalIgnoreCase)) candidates.Add($"https://www.{host}/favicon.ico");
            foreach (string uri in candidates)
            {
                if (!IsCurrentFaviconRequest(tab, core, generation) || tab.Icon != null) return;
                try
                {
                    using var resp = await TabIconHttp.GetAsync(uri);
                    if (!IsCurrentFaviconRequest(tab, core, generation) || tab.Icon != null) return;
                    if (!resp.IsSuccessStatusCode) continue;
                    byte[] bytes = await resp.Content.ReadAsByteArrayAsync();
                    if (!IsCurrentFaviconRequest(tab, core, generation) || tab.Icon != null) return;
                    if (bytes.Length < 64) continue;
                    using var ms = new MemoryStream(bytes);
                    var bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.StreamSource = ms;
                    bmp.EndInit();
                    if (bmp.PixelWidth <= 0 || bmp.PixelHeight <= 0) continue;
                    bmp.Freeze();
                    found = bmp;
                    break;
                }
                catch { /* try the next address */ }
            }
            TabIconCache[host] = found;
            if (found != null && tab.Icon is null && IsCurrentFaviconRequest(tab, core, generation))
                SetTabFavicon(tab, core, generation, found);
        }
        catch { /* the letter stays; icons are cosmetic */ }
    }

    private async Task UpdateFaviconAsync(BrowserTab tab, long generation)
    {
        var core = tab.View.CoreWebView2;
        if (core is null) return;
        try
        {
            using Stream? stream = await core.GetFaviconAsync(CoreWebView2FaviconImageFormat.Png);
            if (!IsCurrentFaviconRequest(tab, core, generation)) return;
            if (stream is null) { await LoadFallbackFaviconAsync(tab, core, generation); return; }

            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = stream;
            bmp.EndInit();
            bmp.Freeze();

            if (IsCurrentFaviconRequest(tab, core, generation))
                SetTabFavicon(tab, core, generation, bmp);
        }
        catch
        {
            // favicon is cosmetic
        }
    }

    private static bool IsCurrentFaviconRequest(BrowserTab tab, CoreWebView2 core, long generation) =>
        !tab.Closed && tab.FaviconGeneration == generation && ReferenceEquals(tab.View.CoreWebView2, core);

    private void SetTabFavicon(BrowserTab tab, CoreWebView2 core, long generation, System.Windows.Media.ImageSource icon)
    {
        if (!IsCurrentFaviconRequest(tab, core, generation)) return;
        tab.Icon = icon;
        string host = UrlUtil.HostOf(core.Source);
        foreach (var pin in _pins)
            if (pin.LiveTab == tab || (host.Length > 0 && UrlUtil.HostOf(pin.Url) == host))
                pin.Icon = icon;
        if (tab.IsPlayingAudio || tab == _mediaTab) UpdateMediaControllerUi();
    }

    private void ToggleAds()
    {
        _settings.AdsEnabled = !_settings.AdsEnabled;
        ApplyAdFilterToAllTabs();
        // Ad blocking is independent of cross-site tracking prevention and of site-permission prompts.
        ApplyAdStylesToAllTabs();
        RefreshSettingsControlValues();
        UpdateToolbarState();
        QueueSave();
        ShowToast(_settings.AdsEnabled ? "Ad blocking on" : "Ad blocking off");
    }

    private void TogglePauseSite()
    {
        string host = UrlUtil.HostOf(_active?.Url);
        if (host.Length == 0) return;
        if (!_settings.PausedAdSites.Remove(host)) _settings.PausedAdSites.Add(host);
        if (_active != null) _ = ApplySiteStylesAsync(_active);
        UpdateToolbarState();
        QueueSave();
    }

    private void ToggleDarkSite()
    {
        string host = UrlUtil.HostOf(_active?.Url);
        if (host.Length == 0) return;
        if (!_settings.DarkSites.Remove(host)) _settings.DarkSites.Add(host);
        foreach (var sp in _spaces)
            foreach (var t in sp.Tabs)
                if (UrlUtil.HostOf(t.Url) == host) _ = ApplySiteStylesAsync(t);
        foreach (var pin in AllPinnedSites())
            if (pin.LiveTab != null && UrlUtil.HostOf(pin.LiveTab.Url) == host) _ = ApplySiteStylesAsync(pin.LiveTab);
        UpdateToolbarState();
        QueueSave();
    }

    private void ToggleKeepAwake()
    {
        string host = UrlUtil.HostOf(_active?.Url);
        if (host.Length == 0) return;
        if (!_settings.KeepAwakeSites.Remove(host)) _settings.KeepAwakeSites.Add(host);
        UpdateToolbarState();
        QueueSave();
    }

    private async Task ToggleReaderAsync()
    {
        var core = _active?.View.CoreWebView2;
        if (core is null) return;
        try { await core.ExecuteScriptAsync(BuildReaderScript()); } catch { }
    }

    private async Task StartPickerAsync()
    {
        var core = _active?.View.CoreWebView2;
        if (core is null) return;
        CloseOverlays();
        ShowToast("Click any element to hide · Esc cancels");
        try { await core.ExecuteScriptAsync(PickerScript); } catch { }
    }

    private void AddHiddenSelector(string host, string selector)
    {
        if (host.Length == 0 || selector.Length == 0) return;
        if (!_settings.HiddenSelectorsByHost.TryGetValue(host, out var list))
        {
            list = new List<string>();
            _settings.HiddenSelectorsByHost[host] = list;
        }
        if (!list.Contains(selector)) list.Add(selector);
        QueueSave();
        if (_active != null) _ = ApplySiteStylesAsync(_active);
        ShowToast("Hidden on this site", () => UndoHiddenSelector(host, selector));
    }

    private void UndoHiddenSelector(string host, string selector)
    {
        if (_settings.HiddenSelectorsByHost.TryGetValue(host, out var list) && list.Remove(selector))
        {
            if (list.Count == 0) _settings.HiddenSelectorsByHost.Remove(host);
            QueueSave();
            if (_active != null) _ = ApplySiteStylesAsync(_active);
        }
    }

    private void RestoreHidden_Click(object sender, RoutedEventArgs e)
    {
        string host = UrlUtil.HostOf(_active?.Url);
        if (host.Length == 0) return;
        if (_settings.HiddenSelectorsByHost.Remove(host))
        {
            QueueSave();
            if (_active != null) _ = ApplySiteStylesAsync(_active);
            ShowToast("Restored hidden elements");
        }
    }
}
