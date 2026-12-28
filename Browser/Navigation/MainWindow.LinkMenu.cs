using Microsoft.Web.WebView2.Core;

namespace Lemnis;

// Link items in the page's right-click menu (0.14.16).
public partial class MainWindow
{
    private void WireLinkMenu(BrowserTab tab, CoreWebView2 core)
    {
        core.ContextMenuRequested += (_, e) =>
        {
            if (!e.ContextMenuTarget.HasLinkUri) return;
            string url = e.ContextMenuTarget.LinkUri;
            if (!url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return;
            var env = core.Environment;
            CoreWebView2ContextMenuItem Item(string label, Action action)
            {
                var item = env.CreateContextMenuItem(label, null, CoreWebView2ContextMenuItemKind.Command);
                item.CustomItemSelected += (_, _) => Dispatcher.BeginInvoke(action);
                return item;
            }
            int at = 0;
            e.MenuItems.Insert(at++, Item("Open link in new tab", () => _ = AddTabAsync(url, _current?.Name, false, tab.IsPrivate)));
            if (!tab.IsPrivate)
            {
                e.MenuItems.Insert(at++, Item("Open link in split view", () =>
                {
                    OpenLinkInSplit(url);
                }));
                var spaces = env.CreateContextMenuItem("Open link in Space", null, CoreWebView2ContextMenuItemKind.Submenu);
                foreach (var sp in _spaces)
                {
                    string name = sp.Name;
                    spaces.Children.Add(Item(name.Replace("&", "&&"), () => _ = AddTabAsync(url, name, false)));
                }
                e.MenuItems.Insert(at++, spaces);
            }
            e.MenuItems.Insert(at, env.CreateContextMenuItem("", null, CoreWebView2ContextMenuItemKind.Separator));
        };
    }
}
