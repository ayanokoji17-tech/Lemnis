using System.Windows;
using Microsoft.Web.WebView2.Core;

namespace Lemnis;

// Aggressive tab sleeping to protect RAM:
//  1. a page that is hidden is told to use the lowest memory level straight away,
//  2. after a short idle time it is suspended (no CPU),
//  3. after a longer idle time, or when too many background tabs are alive,
//     its WebView2 is disposed completely and it reloads from its URL when opened.
public partial class MainWindow
{
    private bool IsKeepAwake(BrowserTab tab) =>
        _settings.KeepAwakeSites.Contains(UrlUtil.HostOf(tab.Url));

    private static void SetMemoryLevel(BrowserTab tab, bool low)
    {
        try
        {
            var core = tab.View.CoreWebView2;
            if (core != null)
                core.MemoryUsageTargetLevel = low
                    ? CoreWebView2MemoryUsageTargetLevel.Low
                    : CoreWebView2MemoryUsageTargetLevel.Normal;
        }
        catch
        {
            // older WebView2 runtimes do not support this; ignore
        }
    }

    private bool _trimPending;

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern bool SetProcessWorkingSetSize(IntPtr process, IntPtr minimumWorkingSetSize, IntPtr maximumWorkingSetSize);

    /// <summary>Gives memory back to Windows: full managed GC, then trims this process's working set.</summary>
    private static void TrimMemory()
    {
        try
        {
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, true, true);
            GC.WaitForPendingFinalizers();
            using var me = System.Diagnostics.Process.GetCurrentProcess();
            SetProcessWorkingSetSize(me.Handle, (IntPtr)(-1), (IntPtr)(-1));
        }
        catch
        {
            // best effort
        }
    }

    private async Task OnSuspendTickAsync()
    {
        try
        {
            int sleepMin = Math.Clamp(_settings.AutoSuspendMinutes <= 0 ? 2 : _settings.AutoSuspendMinutes, 1, 60);
            if (EnergySaverActive()) sleepMin = 1;   // MainWindow.EnergySaver.cs
            var sleepAfter = TimeSpan.FromMinutes(sleepMin);

            var all = new List<BrowserTab>();
            foreach (var sp in _spaces.ToList()) all.AddRange(sp.Tabs);
            foreach (var pin in AllPinnedSites())
                if (pin.LiveTab != null && !all.Contains(pin.LiveTab)) all.Add(pin.LiveTab);

            foreach (var tab in all)
            {
                if (tab == _active) continue;
                await tab.SuspendIfIdleAsync(sleepAfter, IsKeepAwake(tab));
            }

            DiscardIdleTabs(all);
            await ArchiveOldTabsAsync();   // MainWindow.TabArchive.cs
            if (_trimPending)
            {
                _trimPending = false;
                TrimMemory();
            }
        }
        catch
        {
            // sleeping is best-effort
        }
    }

    private void DiscardIdleTabs(List<BrowserTab> all)
    {
        var now = DateTime.UtcNow;
        int discardMin = Math.Clamp(_settings.AutoDiscardMinutes, 0, 120);
        int maxLive = Math.Max(1, _settings.MaxLiveBackgroundTabs);

        var live = all
            .Where(t => t != _active && t != _mediaTab && !t.Initializing
                        && t.View.CoreWebView2 != null && !t.IsPlayingAudio
                        && !string.IsNullOrEmpty(t.Url) && !IsKeepAwake(t)
                        && t.InactiveSince != null)
            .OrderBy(t => t.InactiveSince!.Value)
            .ToList();

        // (a) idle for a long time -> unload
        if (discardMin > 0)
        {
            foreach (var t in live.ToList())
            {
                if (now - t.InactiveSince!.Value >= TimeSpan.FromMinutes(discardMin))
                {
                    DiscardTab(t);
                    live.Remove(t);
                }
            }
        }

        // (b) too many live background tabs -> unload the longest idle ones
        while (live.Count > maxLive)
        {
            var t = live[0];
            live.RemoveAt(0);
            if (now - t.InactiveSince!.Value >= TimeSpan.FromMinutes(1))
                DiscardTab(t);
        }
    }

    private void DiscardTab(BrowserTab tab)
    {
        if (tab == _active || tab.IsPlayingAudio || tab.Initializing) return;
        if (tab.View.CoreWebView2 == null || string.IsNullOrEmpty(tab.Url)) return;

        var old = tab.View;
        PrimaryHost.Children.Remove(old);
        tab.ReplaceView();
        try { old.Dispose(); } catch { }
        tab.Discarded = true;
        tab.Suspended = true;   // shown dimmed in the tab list
        _trimPending = true;    // trimmed once per suspend tick, not per tab
    }
}
