using System.Text;
using Microsoft.Web.WebView2.Core;

namespace Lemnis;

// "Search for selected text" (0.14.79, queue 5 item 54: right-click a selection, opens the default search engine in a new tab; private tabs too, in the Space's normal mode).
// Copy link to selected text (0.14.75, queue 4 item 49). Right-click a text selection > "Copy link to selected text" copies
// the page address plus a text fragment (#:~:text=...) that Chromium-based browsers scroll to and highlight when opened.
// Long selections use the start,end form (first and last few words). Not offered for selections under 3 characters or on
// pages that are not http(s). UNVERIFIED on Windows (the menu item uses the same API as MainWindow.LinkMenu.cs).
public partial class MainWindow
{
    private static string TextFragmentEncode(string s)
    {
        var sb = new StringBuilder();
        foreach (char c in Uri.EscapeDataString(s)) sb.Append(c);
        return sb.ToString().Replace("-", "%2D");   // '-' is the prefix/suffix marker in text directives
    }

    private static string? BuildTextFragmentLink(string pageUrl, string selection)
    {
        if (!pageUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return null;
        string text = string.Join(" ", selection.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (text.Length < 3) return null;
        string directive;
        if (text.Length <= 160) directive = TextFragmentEncode(text);
        else
        {
            var words = text.Split(' ');
            string start = string.Join(" ", words.Take(4));
            string end = string.Join(" ", words.Skip(Math.Max(4, words.Length - 4)));
            directive = TextFragmentEncode(start) + "," + TextFragmentEncode(end);
        }
        int hash = pageUrl.IndexOf('#');
        string baseUrl = hash >= 0 ? pageUrl.Substring(0, hash) : pageUrl;
        return baseUrl + "#:~:text=" + directive;
    }

    private void WireTextLinkMenu(CoreWebView2 core)
    {
        if (RunFlags.Bench) return;
        core.ContextMenuRequested += (_, e) =>
        {
            try
            {
                if (!e.ContextMenuTarget.HasSelection) return;
                string selected = string.Join(" ", (e.ContextMenuTarget.SelectionText ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
                if (selected.Length >= 2 && selected.Length <= 300)
                {
                    string shown = selected.Length > 32 ? selected.Substring(0, 32) + "…" : selected;
                    var search = core.Environment.CreateContextMenuItem("Search for \"" + shown + "\"", null, CoreWebView2ContextMenuItemKind.Command);
                    search.CustomItemSelected += (_, _) => Dispatcher.BeginInvoke(() =>
                    {
                        string tmpl = string.IsNullOrWhiteSpace(_settings.DefaultSearchTemplate) ? "https://www.ecosia.org/search?q={0}" : _settings.DefaultSearchTemplate;
                        string target = tmpl.Contains("{0}") ? tmpl.Replace("{0}", Uri.EscapeDataString(selected)) : tmpl + Uri.EscapeDataString(selected);
                        _ = AddTabAsync(target, _current?.Name, true);   // selection search always opens a new tab
                    });
                    e.MenuItems.Insert(Math.Min(1, e.MenuItems.Count), search);   // right after "Copy"
                }
                string? link = BuildTextFragmentLink(core.Source ?? "", e.ContextMenuTarget.SelectionText ?? "");
                if (link is null) return;
                var item = core.Environment.CreateContextMenuItem("Copy link to selected text", null, CoreWebView2ContextMenuItemKind.Command);
                item.CustomItemSelected += (_, _) => Dispatcher.BeginInvoke(() =>
                {
                    try { System.Windows.Clipboard.SetText(link); ShowToast("Link to the selected text copied"); }
                    catch { ShowToast("Could not copy the link"); }
                });
                int at = Math.Min(1, e.MenuItems.Count);   // right after "Copy"
                e.MenuItems.Insert(at, item);
            }
            catch { /* menu already closed */ }
        };
    }
}
