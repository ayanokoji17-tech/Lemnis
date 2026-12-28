using System.IO;
using System.Text.Json;
using System.Windows.Input;
using Microsoft.Web.WebView2.Core;

namespace Lemnis;

// Page tools (queue 7): 0.14.100 Save page as…, 0.14.101 back/forward list, 0.14.102 look up the selected text.
//  - Save page as… (page menu, >savepage, Ctrl+Alt+S is not used): DevTools Page.captureSnapshot (format mhtml) writes ONE .mhtml file
//    with the page and its images/styles inside; it opens again in this browser. Needs a loaded http(s)/file page.
//  - Back/forward list (right-click the Back button, or page menu, or >backlist): Page.getNavigationHistory lists the entries of the
//    active tab (current one marked); Enter jumps to it with Page.navigateToHistoryEntry.
//  - Look up selection (page menu, >lookup): takes the selected text and opens Define / Translate / Convert choices in a
//    small panel: dictionary and translate pages in new tabs, and a built-in quick converter for "12 km to mi", "5 lb in kg",
//    "20 c to f" style text (no internet used for that). UNVERIFIED on Windows.
public partial class MainWindow
{
    private static string Slug(string s)
    {
        foreach (char c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
        s = s.Trim();
        return s.Length == 0 ? "page" : (s.Length > 80 ? s.Substring(0, 80) : s);
    }

    private async Task ShowHistoryListAsync()
    {
        var core = _active?.View.CoreWebView2;
        if (core is null) { ShowToast("Open a page first"); return; }
        try
        {
            using var doc = JsonDocument.Parse(await core.CallDevToolsProtocolMethodAsync("Page.getNavigationHistory", "{}"));
            int cur = doc.RootElement.GetProperty("currentIndex").GetInt32();
            var items = new List<PanelItem>();
            int i = 0;
            foreach (var e in doc.RootElement.GetProperty("entries").EnumerateArray())
            {
                string url = e.GetProperty("url").GetString() ?? "";
                string title = e.TryGetProperty("title", out var t) ? (t.GetString() ?? "") : "";
                items.Add(new PanelItem
                {
                    Title = (i == cur ? "● " : "") + (title.Length > 0 ? title : url),
                    Subtitle = url,
                    Tag = (e.GetProperty("id").GetInt32(), i),
                });
                i++;
            }
            if (items.Count < 2) { ShowToast("No other pages in this tab's history"); return; }
            items.Reverse();   // newest first
            ShowListPanel("Pages in this tab", "Enter jumps to the page", q => items.Where(x => WordsMatch(q, x.Title, x.Subtitle)).ToList(),
                async (it, _) =>
                {
                    if (it.Tag is ValueTuple<int, int> tag)
                        try { await core.CallDevToolsProtocolMethodAsync("Page.navigateToHistoryEntry", "{\"entryId\":" + tag.Item1 + "}"); } catch { }
                });
        }
        catch { ShowToast("Could not read this tab's history"); }
    }

    private void WireBackButtonMenu()
    {
        BackButton.PreviewMouseRightButtonUp += (_, e) => { e.Handled = true; _ = ShowHistoryListAsync(); };
        ForwardButton.PreviewMouseRightButtonUp += (_, e) => { e.Handled = true; _ = ShowHistoryListAsync(); };
    }

    // ---- look up selection
    private async Task LookUpSelectionAsync()
    {
        var core = _active?.View.CoreWebView2;
        if (core is null) { ShowToast("Open a page first"); return; }
        string sel = "";
        try { sel = JsonSerializer.Deserialize<string>(await core.ExecuteScriptAsync("String(window.getSelection())")) ?? ""; } catch { }
        sel = sel.Trim();
        if (sel.Length == 0) { ShowToast("Select some text on the page first"); return; }
        if (sel.Length > 200) sel = sel.Substring(0, 200);
        string enc = Uri.EscapeDataString(sel);
        var items = new List<PanelItem>();
        string? conv = TryConvert(sel);
        if (conv != null) items.Add(new PanelItem { Title = conv, Subtitle = "Quick conversion (offline)", Tag = null });
        items.Add(new PanelItem { Title = "Define “" + Trunc(sel, 40) + "”", Subtitle = "Dictionary (Wiktionary)", Tag = "https://en.wiktionary.org/wiki/" + Uri.EscapeDataString(sel.Replace(' ', '_')) });
        items.Add(new PanelItem { Title = "Translate “" + Trunc(sel, 40) + "”", Subtitle = "Opens translate.google.com in a new tab", Tag = "https://translate.google.com/?sl=auto&op=translate&text=" + enc });
        items.Add(new PanelItem { Title = "Search the web for “" + Trunc(sel, 40) + "”", Subtitle = "Default search engine", Tag = string.Format(_settings.DefaultSearchTemplate, enc) });
        items.Add(new PanelItem { Title = "Wikipedia", Subtitle = "Search Wikipedia", Tag = "https://en.wikipedia.org/w/index.php?search=" + enc });
        ShowListPanel("Look up", "Enter opens it in a new tab", q => items, (it, _) =>
        {
            if (it.Tag is string url) OpenUrlFromPanel(url, true);
            else if (it.Title.Length > 0) { try { System.Windows.Clipboard.SetText(it.Title); ShowToast("Copied: " + it.Title); } catch { } }
        });
    }

    // "12 km to mi", "5 lb in kg", "20 c to f", "3.5 gb to mb"
    private static readonly Dictionary<string, (string Kind, double F)> Units = new(StringComparer.OrdinalIgnoreCase)
    {
        ["mm"] = ("len", .001), ["cm"] = ("len", .01), ["m"] = ("len", 1), ["km"] = ("len", 1000), ["in"] = ("len", .0254), ["inch"] = ("len", .0254),
        ["ft"] = ("len", .3048), ["feet"] = ("len", .3048), ["yd"] = ("len", .9144), ["mi"] = ("len", 1609.344), ["mile"] = ("len", 1609.344), ["miles"] = ("len", 1609.344),
        ["g"] = ("mass", .001), ["kg"] = ("mass", 1), ["mg"] = ("mass", 1e-6), ["lb"] = ("mass", .45359237), ["lbs"] = ("mass", .45359237), ["oz"] = ("mass", .028349523),
        ["ml"] = ("vol", .001), ["l"] = ("vol", 1), ["gal"] = ("vol", 3.785411784), ["cup"] = ("vol", .2365882365), ["floz"] = ("vol", .0295735296),
        ["b"] = ("data", 1), ["kb"] = ("data", 1024), ["mb"] = ("data", 1048576), ["gb"] = ("data", 1073741824), ["tb"] = ("data", 1099511627776),
        ["c"] = ("temp", 0), ["f"] = ("temp", 0), ["k"] = ("temp", 0),
    };

    private static string? TryConvert(string text)
    {
        var m = System.Text.RegularExpressions.Regex.Match(text.Trim(), @"^(-?[\d.,]+)\s*°?\s*([a-zA-Z]+)\s+(?:to|in|into|=|->)\s+°?\s*([a-zA-Z]+)$");
        if (!m.Success) return null;
        if (!double.TryParse(m.Groups[1].Value.Replace(",", "."), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v)) return null;
        if (!Units.TryGetValue(m.Groups[2].Value, out var a) || !Units.TryGetValue(m.Groups[3].Value, out var b) || a.Kind != b.Kind) return null;
        double r;
        if (a.Kind == "temp")
        {
            string fu = m.Groups[2].Value.ToLowerInvariant(), tu = m.Groups[3].Value.ToLowerInvariant();
            double c = fu == "c" ? v : fu == "f" ? (v - 32) * 5 / 9 : v - 273.15;
            r = tu == "c" ? c : tu == "f" ? c * 9 / 5 + 32 : c + 273.15;
        }
        else r = v * a.F / b.F;
        return $"{v.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture)} {m.Groups[2].Value} = {r.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture)} {m.Groups[3].Value}";
    }
}
