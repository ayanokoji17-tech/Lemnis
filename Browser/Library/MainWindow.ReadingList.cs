namespace Lemnis;

// Reading list (0.14.41), separate from bookmarks: page menu "Add to reading list" / >readlater saves the page,
// page menu "Reading list" / >readinglist opens a searchable panel (unread first; Enter opens and marks read,
// Ctrl+Enter new tab, Ctrl+Delete removes). Stored in BrowserSettings.ReadingList.
public partial class MainWindow
{
    private void AddToReadingList()
    {
        string url = _active?.Url ?? "";
        if (UrlUtil.HostOf(url).Length == 0) { ShowToast("Open a web page first"); return; }
        var existing = _settings.ReadingList.FirstOrDefault(r => string.Equals(r.Url, url, StringComparison.OrdinalIgnoreCase));
        if (existing != null)
        {
            existing.Read = false;
            QueueSave();
            ShowToast("Already in your reading list");
            return;
        }
        var entry = new ReadingListEntry
        {
            Title = string.IsNullOrWhiteSpace(_active!.Title) ? url : _active.Title,
            Url = url,
            AddedAt = DateTime.Now,
        };
        _settings.ReadingList.Insert(0, entry);
        QueueSave();
        ShowToast("Added to reading list  ·  >readinglist opens it", () => { _settings.ReadingList.Remove(entry); QueueSave(); });
    }

    private void OpenReadingListPanel()
    {
        if (_settings.ReadingList.Count == 0) { ShowToast("Reading list is empty  ·  page menu > Add to reading list"); return; }
        ShowListPanel("Reading list",
            "Enter opens (marks read) · Ctrl+Enter new tab · Ctrl+Delete removes",
            q => _settings.ReadingList
                .Where(r => WordsMatch(q, r.Title, r.Url))
                .OrderBy(r => r.Read)
                .ThenByDescending(r => r.AddedAt)
                .Select(r => new PanelItem
                {
                    Title = (r.Read ? "✓ " : "● ") + (string.IsNullOrWhiteSpace(r.Title) ? r.Url : r.Title),
                    Subtitle = r.AddedAt.ToString("d") + " · " + r.Url,
                    Tag = r,
                })
                .ToList(),
            (it, newTab) =>
            {
                if (it.Tag is not ReadingListEntry r) return;
                r.Read = true;
                QueueSave();
                OpenUrlFromPanel(r.Url, newTab);
            },
            it => { if (it.Tag is ReadingListEntry r) { _settings.ReadingList.Remove(r); QueueSave(); } });
    }
}
