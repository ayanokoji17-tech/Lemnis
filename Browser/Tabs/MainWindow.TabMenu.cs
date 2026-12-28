using System.Windows.Controls;

namespace Lemnis;

// Tab right-click extras (0.14.61): Close other tabs, Close tabs below/after this one, Bookmark all tabs.
// (Duplicate tab already existed.) They act on the tabs of the current Space only; pinned sites are never closed here.
// "Bookmark all tabs" puts every http(s) tab of the Space into a new bookmarks folder named "Tabs <date>" (private tabs skipped).
public partial class MainWindow
{
    private void AddTabCloseItems(ContextMenu menu, BrowserTab tab)
    {
        menu.Items.Add(MakeItem("Close other tabs", tab, (s, e) => _ = CloseTabsAsync(tab, false)));
        menu.Items.Add(MakeItem("Close tabs below / to the right", tab, (s, e) => _ = CloseTabsAsync(tab, true)));
        menu.Items.Add(MakeItem("Bookmark all tabs in this Space", tab, (s, e) => BookmarkAllTabs()));
    }

    private async Task CloseTabsAsync(BrowserTab keep, bool onlyAfter)
    {
        var tabs = _current?.Tabs.ToList();
        if (tabs is null || !tabs.Contains(keep)) return;
        int at = tabs.IndexOf(keep);
        var victims = onlyAfter ? tabs.Skip(at + 1).ToList() : tabs.Where(t => t != keep).ToList();
        if (victims.Count == 0) { ShowToast("No other tabs to close"); return; }
        if (victims.Count >= 5 &&
            System.Windows.MessageBox.Show(this, $"Close {victims.Count} tabs?", "Lemnis",
                System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Question) != System.Windows.MessageBoxResult.Yes) return;
        if (_active != keep && tabs.Contains(keep)) { try { await ActivateTabAsync(keep); } catch { } }
        foreach (var t in victims)
            try { await CloseTabAsync(t); } catch { }
        ShowToast($"Closed {victims.Count} tab{(victims.Count == 1 ? "" : "s")}");
    }

    private void BookmarkAllTabs()
    {
        var tabs = _current?.Tabs.Where(t => !t.IsPrivate && (t.Url ?? "").StartsWith("http", StringComparison.OrdinalIgnoreCase)).ToList();
        if (tabs is null || tabs.Count == 0) { ShowToast("No web pages to bookmark"); return; }
        string folder = "Tabs " + DateTime.Now.ToString("yyyy-MM-dd HH:mm");
        int added = 0;
        foreach (var t in tabs)
        {
            if (_settings.Bookmarks.Any(b => b.Folder == folder && b.Url == t.Url)) continue;
            _settings.Bookmarks.Add(new BookmarkEntry { Folder = folder, Title = string.IsNullOrWhiteSpace(t.Title) ? t.Url! : t.Title, Url = t.Url! });
            added++;
        }
        QueueSave();
        try { RefreshBookmarkBar(); } catch { }
        ShowToast($"Bookmarked {added} tab{(added == 1 ? "" : "s")} in \"{folder}\"");
    }
}
