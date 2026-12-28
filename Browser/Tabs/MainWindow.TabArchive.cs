using System.Windows.Controls;

namespace Lemnis;

// Tab auto-archive (0.14.107, queue 7 item 85). Settings > Tabs > "Archive tabs not used for" Off / 1 hour / 4 hours / 12 hours / 1 day / 3 days.
// The sleep timer (OnSuspendTickAsync) closes http(s) tabs of the Spaces that were not the active tab for that long (never the
// active tab, pinned sites, tabs playing sound, keep-awake sites or private tabs) and files them in `BrowserSettings.ArchivedTabs`
// (title, address, time; newest first, max 200). Page menu "Archived tabs…" / >archive lists them: Enter reopens in a new tab,
// Delete forgets one. The browser always starts with a fresh tab, so this matters for sessions left open for hours or days.
public class ArchivedTab
{
    public string Title { get; set; } = "";
    public string Url { get; set; } = "";
    public DateTime ArchivedAt { get; set; } = DateTime.Now;
}

public partial class MainWindow
{
    private async Task ArchiveOldTabsAsync()
    {
        int hours = _settings.ArchiveHours;
        if (hours <= 0 || RunFlags.IsGuest) return;
        var limit = TimeSpan.FromHours(hours);
        var now = DateTime.UtcNow;
        var old = _spaces.SelectMany(s => s.Tabs).ToList()
            .Where(t => t != _active && t != _mediaTab && !t.IsPrivate && !t.IsPlayingAudio && !IsKeepAwake(t)
                        && t.InactiveSince is DateTime ia && now - ia > limit
                        && (t.Url ?? "").StartsWith("http", StringComparison.OrdinalIgnoreCase))
            .ToList();
        foreach (var t in old)
        {
            _settings.ArchivedTabs.RemoveAll(a => a.Url == t.Url);
            _settings.ArchivedTabs.Insert(0, new ArchivedTab { Title = string.IsNullOrWhiteSpace(t.Title) ? t.Url! : t.Title, Url = t.Url!, ArchivedAt = DateTime.Now });
            try { await CloseTabAsync(t); } catch { }
        }
        if (_settings.ArchivedTabs.Count > 200) _settings.ArchivedTabs.RemoveRange(200, _settings.ArchivedTabs.Count - 200);
        if (old.Count > 0) { QueueSave(); ShowToast($"Archived {old.Count} unused tab{(old.Count == 1 ? "" : "s")}  ·  Archived Tabs lists them", seconds: 5); }
    }

    private void ArchivedTabs_Click(object sender, System.Windows.RoutedEventArgs e) => OpenArchivePanel();

    private void OpenArchivePanel()
    {
        if (_settings.ArchivedTabs.Count == 0) { ShowToast("No archived tabs  ·  Settings > Tabs > Archive tabs not used for"); return; }
        ShowListPanel("Archived tabs", "Enter reopens in a new tab · Delete forgets it",
            q => _settings.ArchivedTabs.Where(a => WordsMatch(q, a.Title, a.Url))
                .Select(a => new PanelItem { Title = a.Title, Subtitle = a.ArchivedAt.ToString("g") + " · " + a.Url, Tag = a }).ToList(),
            (it, __) => { if (it.Tag is ArchivedTab a) { _settings.ArchivedTabs.Remove(a); QueueSave(); _ = AddTabAsync(a.Url); } },
            it => { if (it.Tag is ArchivedTab a) { _settings.ArchivedTabs.Remove(a); QueueSave(); } });
    }
}
