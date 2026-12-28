using Microsoft.Web.WebView2.Core;

namespace Lemnis;

// Website blocker / focus mode (0.14.92, queue 6 item 68). Settings > General > Focus: "Blocked sites" (host names separated by
// commas or spaces; a name also blocks its sub-domains: youtube.com blocks m.youtube.com), "Blocked hours" (e.g. 09:00-17:00,
// may cross midnight; empty = always) and "Focus mode" (master switch, default OFF). Page menu "Block this site", >block adds the
// current site, >focus switches focus mode on or off. A blocked address is cancelled before it loads (pages, links, redirects,
// new tabs and extra windows) and a toast offers "Allow 10 min" for that site. It only filters this browser: another browser or
// removing the entry from Settings gets around it, so it is a self-control tool, not parental control. Top-level navigations
// only (embedded frames and sub-resources are not blocked).
public partial class MainWindow
{
    private readonly Dictionary<string, DateTime> _blockerAllowUntil = new(StringComparer.OrdinalIgnoreCase);

    private IEnumerable<string> BlockedHosts()
    {
        foreach (var raw in (_settings.BlockedSites ?? "").Split(new[] { ',', ' ', ';', '\n', '\r', '\t' }, StringSplitOptions.RemoveEmptyEntries))
        {
            string h = raw.Trim().ToLowerInvariant();
            int i = h.IndexOf("://", StringComparison.Ordinal);
            if (i >= 0) h = h.Substring(i + 3);
            int slash = h.IndexOf('/');
            if (slash >= 0) h = h.Substring(0, slash);
            if (h.StartsWith("www.")) h = h.Substring(4);
            if (h.Length > 0) yield return h;
        }
    }

    private bool InBlockedHours()
    {
        string spec = (_settings.BlockedHours ?? "").Trim();
        if (spec.Length == 0) return true;
        var parts = spec.Split('-', StringSplitOptions.TrimEntries);
        if (parts.Length != 2 || !TimeSpan.TryParse(parts[0], out var from) || !TimeSpan.TryParse(parts[1], out var to)) return true;   // unreadable: always
        var now = DateTime.Now.TimeOfDay;
        return from <= to ? (now >= from && now < to) : (now >= from || now < to);
    }

    private bool IsSiteBlocked(string url, out string host)
    {
        host = "";
        if (!_settings.FocusMode) return false;
        if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return false;
        host = UrlUtil.HostOf(url).ToLowerInvariant();
        if (host.StartsWith("www.")) host = host.Substring(4);
        if (host.Length == 0) return false;
        if (_blockerAllowUntil.TryGetValue(host, out var until) && until > DateTime.Now) return false;
        if (!InBlockedHours()) return false;
        foreach (var b in BlockedHosts())
            if (host == b || host.EndsWith("." + b)) return true;
        return false;
    }

    private void WireSiteBlocker(CoreWebView2 core)
    {
        core.NavigationStarting += (s, e) =>
        {
            if (!IsSiteBlocked(e.Uri ?? "", out string host)) return;
            e.Cancel = true;
            string url = e.Uri ?? "";
            Dispatcher.BeginInvoke(new Action(() =>
                ShowToast("Blocked by focus mode: " + host, () =>
                {
                    _blockerAllowUntil[host] = DateTime.Now.AddMinutes(10);
                    try { core.Navigate(url); } catch { }
                }, "Allow 10 min", 8)));
        };
    }

    private void BlockCurrentSite()
    {
        string host = UrlUtil.HostOf(_active?.Url).ToLowerInvariant();
        if (host.StartsWith("www.")) host = host.Substring(4);
        if (host.Length == 0) { ShowToast("Open a web site first"); return; }
        if (BlockedHosts().Contains(host)) { ShowToast(host + " is already in the blocked list"); return; }
        string cur = (_settings.BlockedSites ?? "").Trim();
        _settings.BlockedSites = cur.Length == 0 ? host : cur + ", " + host;
        _settings.FocusMode = true;
        QueueSave();
        ShowToast("Blocked " + host + "  ·  focus mode is on  ·  Settings > General > Focus to change");
    }

    private void ToggleFocusMode()
    {
        _settings.FocusMode = !_settings.FocusMode;
        QueueSave();
        ShowToast(_settings.FocusMode
            ? (BlockedHosts().Any() ? "Focus mode on" : "Focus mode on, but no sites are blocked yet (>block or Settings)")
            : "Focus mode off");
    }

    partial void AddMoreSettingsRowsLater24()
    {
        AddRow("General", "focus", "Focus", "\uE7C9", "\uE7C9",
            "Focus mode", "Blocks the sites listed below (and their sub-domains) in this browser. Also >focus",
            SettingCheck(_settings.FocusMode, v => _settings.FocusMode = v),
            extraWords: "focus mode block websites distraction self control");
        AddRow("General", "focus", "Focus", "\uE7C9", "\uE7C9",
            "Blocked sites", "Host names separated by commas, e.g. youtube.com, reddit.com",
            SettingText(_settings.BlockedSites, v => _settings.BlockedSites = v, 300),
            extraWords: "blocked sites list block websites");
        AddRow("General", "focus", "Focus", "\uE7C9", "\uE7C9",
            "Blocked hours", "Only block between these times, e.g. 09:00-17:00 (can cross midnight). Empty = all day",
            SettingText(_settings.BlockedHours, v => _settings.BlockedHours = v, 160),
            extraWords: "blocked hours schedule time work");
        AddMoreSettingsRowsLater25();
    }

    partial void AddMoreSettingsRowsLater25();
}
