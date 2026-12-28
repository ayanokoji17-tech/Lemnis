using System.ComponentModel;
using Microsoft.Web.WebView2.Core;

namespace Lemnis;

// Clear browsing data when the browser closes (0.14.62). Settings > Privacy > "Clear on exit": history, download list,
// cookies and site data (signs you out everywhere), cached files. All OFF by default. On closing, the window waits (max 8 s)
// while the engine clears the data, then closes for real; bookmarks are never touched. A crash or a
// killed process skips it. Registered before the normal Closing handler so it can postpone the close.
public partial class MainWindow
{
    private bool _exitClearRunning, _exitClearDone;

    private bool AnyExitClear() => _settings.ExitClearHistory || _settings.ExitClearDownloads || _settings.ExitClearCookies || _settings.ExitClearCache;

    private void OnClosingClearData(object? sender, CancelEventArgs e)
    {
        if (_exitClearDone || !AnyExitClear() || AllWindows.Any(w => !ReferenceEquals(w, this))) return;   // only when the last window closes
        e.Cancel = true;
        if (_exitClearRunning) return;
        _exitClearRunning = true;
        _ = ClearOnExitAsync();
    }

    private async Task ClearOnExitAsync()
    {
        try
        {
            if (_settings.ExitClearHistory) _settings.History.Clear();
            if (_settings.ExitClearDownloads) _settings.Downloads.RemoveAll(d => !_liveDownloads.ContainsKey(d));
            CoreWebView2BrowsingDataKinds kinds = 0;
            if (_settings.ExitClearHistory) kinds |= CoreWebView2BrowsingDataKinds.BrowsingHistory;
            if (_settings.ExitClearDownloads) kinds |= CoreWebView2BrowsingDataKinds.DownloadHistory;
            if (_settings.ExitClearCookies) kinds |= CoreWebView2BrowsingDataKinds.Cookies | CoreWebView2BrowsingDataKinds.AllDomStorage;
            if (_settings.ExitClearCache) kinds |= CoreWebView2BrowsingDataKinds.DiskCache | CoreWebView2BrowsingDataKinds.CacheStorage;
            if (kinds != 0)
            {
                var profiles = AllTabsForEngine().Select(t => t.View.CoreWebView2?.Profile)
                    .OfType<CoreWebView2Profile>().GroupBy(p => p.ProfilePath).Select(g => g.First()).ToList();
                var work = Task.WhenAll(profiles.Select(p => p.ClearBrowsingDataAsync(kinds)));
                await Task.WhenAny(work, Task.Delay(8000));
            }
        }
        catch { /* closing must go on */ }
        _exitClearDone = true;
        Close();
    }

    partial void AddMoreSettingsRowsLater11()
    {
        AddRow("Privacy", "exitclear", "Clear on exit", "\uE74D", "\uE74D",
            "Clear browsing history on exit", "Deletes the history list when Lemnis closes",
            SettingCheck(_settings.ExitClearHistory, v => _settings.ExitClearHistory = v), extraWords: "clear delete history close exit quit automatically");
        AddRow("Privacy", "exitclear", "Clear on exit", "\uE74D", "\uE74D",
            "Clear cookies and site data on exit", "Signs you out of sites when Lemnis closes",
            SettingCheck(_settings.ExitClearCookies, v => _settings.ExitClearCookies = v), extraWords: "clear delete cookies site data close exit quit sign out");
        AddRow("Privacy", "exitclear", "Clear on exit", "\uE74D", "\uE74D",
            "Clear cached files on exit", "Deletes cached images and files when Lemnis closes",
            SettingCheck(_settings.ExitClearCache, v => _settings.ExitClearCache = v), extraWords: "clear delete cache cached files close exit quit");
        AddRow("Privacy", "exitclear", "Clear on exit", "\uE74D", "\uE74D",
            "Clear download list on exit", "Removes the list of downloads (files stay on disk)",
            SettingCheck(_settings.ExitClearDownloads, v => _settings.ExitClearDownloads = v), extraWords: "clear delete downloads list close exit quit");
        AddMoreSettingsRowsLater12();
    }

    partial void AddMoreSettingsRowsLater12();
}
