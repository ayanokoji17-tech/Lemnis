using System.Windows;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;

namespace Lemnis;

// Crash recovery (0.14.5).
//  - A page's renderer process dies (crash, out of memory, killed in Task Manager): the active tab gets a toast with Reload;
//    a background tab is marked and reloads itself the next time it is opened.
//  - A page stops responding: toast with Reload.
//  - The WebView2 BROWSER process dies: every page in that environment is dead. The cached environments are dropped, every
//    tab gets a fresh WebView2 (same as an unloaded tab, see DiscardTab) and the active tab is re-opened. More than 3 browser
//    crashes within 2 minutes stops the automatic restart (crash loop) and tells the user instead.
//  - Subframe renderers (ads, embeds) and the GPU process restart on their own: ignored.
public partial class MainWindow
{
    private bool _browserRecoveryQueued;
    private readonly List<DateTime> _browserCrashTimes = new();

    private void WireCrashRecovery(BrowserTab tab, CoreWebView2 core)
    {
        core.ProcessFailed += (s, e) =>
        {
            try
            {
                switch (e.ProcessFailedKind)
                {
                    case CoreWebView2ProcessFailedKind.BrowserProcessExited:
                        QueueBrowserRecovery();
                        break;
                    case CoreWebView2ProcessFailedKind.RenderProcessExited:
                        OnTabRendererCrashed(tab);
                        break;
                    case CoreWebView2ProcessFailedKind.RenderProcessUnresponsive:
                        if (tab == _active)
                            ShowToast("This page isn't responding", () => ReloadCrashedTab(tab), "Reload", seconds: 12);
                        break;
                    default:
                        break;   // frame renderer, GPU, utility processes: Chromium restarts them itself
                }
            }
            catch
            {
                // recovery must never throw from an engine callback
            }
        };
    }

    private void OnTabRendererCrashed(BrowserTab tab)
    {
        tab.IsLoading = false;
        if (tab == _active)
        {
            UpdateLoadingIndicator();
            ShowToast("This page crashed", () => ReloadCrashedTab(tab), "Reload", seconds: 15);
        }
        else
        {
            tab.CrashedPending = true;   // ActivateTabAsync reloads it when it is opened again
        }
    }

    private void ReloadCrashedTab(BrowserTab tab)
    {
        tab.CrashedPending = false;
        var core = tab.View.CoreWebView2;
        if (core is null) return;
        try
        {
            if (!string.IsNullOrEmpty(tab.Url)) core.Navigate(tab.Url); else core.Reload();
        }
        catch
        {
            // the engine itself is gone: BrowserProcessExited will rebuild it
        }
    }

    /// <summary>Called by ActivateTabAsync after the tab's engine is ready.</summary>
    private void ReloadIfCrashed(BrowserTab tab)
    {
        if (tab.CrashedPending) ReloadCrashedTab(tab);
    }

    private void QueueBrowserRecovery()
    {
        // ProcessFailed fires once per WebView2 of the dead environment: rebuild once.
        if (_browserRecoveryQueued) return;
        _browserRecoveryQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(async () =>
        {
            try { await RecoverFromBrowserCrashAsync(); }
            catch { ShowToast("The page engine stopped. Restart Lemnis", seconds: 10); }
            finally { _browserRecoveryQueued = false; }
        }));
    }

    private async Task RecoverFromBrowserCrashAsync()
    {
        var now = DateTime.UtcNow;
        _browserCrashTimes.RemoveAll(t => now - t > TimeSpan.FromMinutes(2));
        _browserCrashTimes.Add(now);
        if (_browserCrashTimes.Count > 3)
        {
            ShowToast("The page engine keeps crashing. Restart Lemnis or run >diag", seconds: 15);
            return;
        }

        if (_pageFullscreen) SetPageFullscreen(false);
        _envCache.Clear();   // the old environments belong to the dead browser process

        var active = _active;
        foreach (var tab in AllTabsForEngine().ToList())
        {
            if (tab.View.CoreWebView2 == null && !tab.Initializing) continue;   // already unloaded, nothing to rebuild
            var old = tab.View;
            PrimaryHost.Children.Remove(old);
            tab.ReplaceView();
            try { old.Dispose(); } catch { }
            tab.CrashedPending = false;
            tab.Discarded = true;
            tab.Suspended = tab != active;   // dimmed in the list until opened
        }

        // split panes 2-4 lived in the same engine
        for (int i = 2; i < _paneViews.Length; i++)
        {
            var pv = _paneViews[i];
            if (pv is null) continue;
            string? paneUrl = null;
            try { paneUrl = pv.Source?.ToString(); } catch { }
            try { (pv.Parent as System.Windows.Controls.Panel)?.Children.Remove(pv); } catch { }
            try { pv.Dispose(); } catch { }
            _paneViews[i] = null;
            _panePendingUrl[i] = string.IsNullOrEmpty(paneUrl) ? null : paneUrl;
            if (PaneVisible(i)) _ = EnsurePaneAsync(i);   // reopen the pane's page in the new engine
        }

        _trimPending = true;
        if (active != null)
        {
            _active = null;
            await ActivateTabAsync(active);   // Discarded: a new engine starts and the page reloads from its URL
        }
        ShowToast("The page engine crashed and was restarted", seconds: 6);
    }
}
