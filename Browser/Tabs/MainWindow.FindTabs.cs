using System.Text.Json;
using System.Windows;

namespace Lemnis;

// Find in all open tabs (0.14.93, queue 6 item 69). Ctrl+Shift+F, page menu "Find in all tabs…", >findtabs / >findall.
// Asks for the text, then reads each open tab's visible text (document.body.innerText, case-insensitive) in every Space and in
// the pinned sites, and lists the tabs that contain it with the number of matches and a snippet. Enter switches to that tab.
// Only tabs whose page is loaded in memory are searched: sleeping (suspended) tabs, tabs that are still empty and private tabs
// are skipped and the result list says how many. Text inside iframes, PDFs and images is not searched.
public partial class MainWindow
{
    private async Task FindInAllTabsAsync()
    {
        string? q = AskText("Find in all tabs", "Text to look for in every open tab:", "");
        if (q == null) return;
        string needle = JsonSerializer.Serialize(q);
        string script = "(() => { const q = " + needle + ".toLowerCase(); const t = (document.body && document.body.innerText) || ''; " +
            "const lo = t.toLowerCase(); let n = 0, i = -1, first = -1; " +
            "while ((i = lo.indexOf(q, i + 1)) >= 0) { n++; if (first < 0) first = i; if (n >= 999) break; } " +
            "if (n === 0) return ''; const s = Math.max(0, first - 40); " +
            "return n + '|' + t.substr(s, 150).replace(/\\s+/g, ' '); })()";

        var targets = new List<(SpaceInfo? Space, BrowserTab Tab)>();
        var seen = new HashSet<BrowserTab>();
        foreach (var sp in _spaces.ToList())
            foreach (var t in sp.Tabs.ToList())
                if (seen.Add(t)) targets.Add((sp, t));
        foreach (var pin in _pins.ToList())
            if (pin.LiveTab != null && seen.Add(pin.LiveTab)) targets.Add((null, pin.LiveTab));

        var items = new List<PanelItem>();
        int skipped = 0;
        ShowToast("Searching " + targets.Count + " tabs…");
        foreach (var (sp, tab) in targets)
        {
            var core = tab.View?.CoreWebView2;
            if (tab.IsPrivate || core == null || string.IsNullOrEmpty(tab.Url)) { skipped++; continue; }
            try
            {
                string raw = await core.ExecuteScriptAsync(script);
                string res = JsonSerializer.Deserialize<string>(raw) ?? "";
                if (res.Length == 0) continue;
                int bar = res.IndexOf('|');
                string count = bar > 0 ? res.Substring(0, bar) : "1";
                string snip = bar > 0 ? res.Substring(bar + 1) : res;
                string title = string.IsNullOrWhiteSpace(tab.Title) ? tab.Url! : tab.Title;
                items.Add(new PanelItem
                {
                    Title = title + "  ·  " + (count == "999" ? "999+" : count) + (count == "1" ? " match" : " matches"),
                    Subtitle = "…" + snip.Trim() + "…",
                    Tag = new TabRef(sp, tab),
                });
            }
            catch { skipped++; }
        }

        if (items.Count == 0)
        {
            ShowToast("Not found in " + (targets.Count - skipped) + " tabs" + (skipped > 0 ? $" ({skipped} not searched: sleeping, empty or private)" : ""));
            return;
        }
        string hint = "Enter switches to the tab" + (skipped > 0 ? $" · {skipped} tab{(skipped == 1 ? "" : "s")} not searched (sleeping, empty or private)" : "");
        ShowListPanel("\"" + q + "\" in " + items.Count + " tab" + (items.Count == 1 ? "" : "s"), hint,
            filter => items.Where(i => WordsMatch(filter, i.Title, i.Subtitle)).ToList(),
            (it, __) => { if (it.Tag is TabRef r) _ = ActivateAnywhereAsync(r.Space, r.Tab); },
            closeOnDeactivate: true);
    }
}
