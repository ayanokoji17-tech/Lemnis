using System.IO;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Windows.Threading;
using System.Xml;
using System.Xml.Linq;

namespace Lemnis;

// Infinite Folder (0.14.118; the unfinished "Live Folder" of the earlier versions, finished and renamed).
// A pin folder with a feed address (RSS 2.0, RSS 1.0/RDF or Atom) that keeps filling itself: new articles are merged in
// by link, nothing is dropped when the feed's own list scrolls on (up to MaxEntries; read ones are trimmed first).
//   - Add:     Settings > Spaces & Pins > "Add folder or feed". A normal web page address also works: the page's
//              <link rel="alternate"> feed is found and used.
//   - Read:    >infinite (or >infinite <name>) opens a searchable panel. Enter opens + marks read, Ctrl+Enter new tab,
//              Ctrl+Delete hides an article for good. Unread articles are marked with a dot.
//   - Refresh: every 30 minutes while the browser runs, 8 s after start, and from the Refresh button / >infinite refresh.
//   - Remove:  Settings list > select > Remove (undo toast).
// Data lives in BrowserSettings.PinFolders (PinFolder.Entries). The class/field names still say "PinFolder"/"IsLiveFolder"
// so old settings.json files keep loading.
public partial class MainWindow
{
    private const int InfiniteMaxEntries = 500;
    private const int InfiniteMaxFeedBytes = 4_000_000;
    private static readonly TimeSpan InfiniteRefreshEvery = TimeSpan.FromMinutes(30);

    private DispatcherTimer? _infiniteTimer;
    private bool _infiniteBusy;

    private static bool IsInfinite(PinFolder f) => f.IsLiveFolder && !string.IsNullOrWhiteSpace(f.FeedUrl);

    /// <summary>Called once from InitExtendedFeatures: starts the background refresh.</summary>
    private void InitInfiniteFolders()
    {
        // Folders saved by the old Live Folder version have titles only: show them as an empty folder until the first refresh.
        foreach (var f in _settings.PinFolders)
            if (f.Entries.Count == 0 && f.FeedItems.Count > 0) f.FeedItems.Clear();

        _infiniteTimer = new DispatcherTimer { Interval = InfiniteRefreshEvery };
        _infiniteTimer.Tick += async (_, _) => await RefreshInfiniteFoldersAsync(manual: false);
        _infiniteTimer.Start();

        if (_settings.PinFolders.Any(IsInfinite))
        {
            var first = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
            first.Tick += async (_, _) =>
            {
                first.Stop();
                await RefreshInfiniteFoldersAsync(manual: false);
            };
            first.Start();
        }
    }

    // ---------------------------------------------------------------- add / remove / refresh

    private async Task AddPinFolderAsync()
    {
        string name = FolderNameBox.Text.Trim();
        string feed = FolderFeedUrlBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            ShowToast("Give the folder a name first");
            return;
        }

        var folder = new PinFolder { Name = name, Expanded = true };

        if (feed.Length > 0)
        {
            if (!feed.Contains("://")) feed = "https://" + feed;
            if (!Uri.TryCreate(feed, UriKind.Absolute, out var u)
                || (u.Scheme != Uri.UriSchemeHttp && u.Scheme != Uri.UriSchemeHttps))
            {
                ShowToast("That is not a web address for a feed");
                return;
            }
            folder.FeedUrl = feed;
            folder.IsLiveFolder = true;
        }

        _settings.PinFolders.Add(folder);
        FolderNameBox.Text = "";
        FolderFeedUrlBox.Text = "";
        RefreshPinFoldersUi();
        QueueSave();

        if (IsInfinite(folder))
        {
            ShowToast("Infinite Folder \"" + folder.Name + "\" added, reading the feed...");
            int added = await RefreshOneInfiniteFolderAsync(folder);
            RefreshPinFoldersUi();
            QueueSave();
            if (!string.IsNullOrEmpty(folder.LastError))
                ShowToast("Added, but the feed could not be read: " + folder.LastError + "  ·  check the address");
            else
                ShowToast("\"" + folder.Name + "\": " + added + " article" + (added == 1 ? "" : "s") + "  ·  >infinite opens it");
        }
    }

    private void RemoveSelectedPinFolder()
    {
        int i = FoldersList.SelectedIndex;
        if (i < 0 || i >= _settings.PinFolders.Count)
        {
            ShowToast("Select a folder in the list first");
            return;
        }
        var folder = _settings.PinFolders[i];
        _settings.PinFolders.RemoveAt(i);
        RefreshPinFoldersUi();
        QueueSave();
        ShowToast("Folder \"" + folder.Name + "\" removed", () =>
        {
            _settings.PinFolders.Insert(Math.Min(i, _settings.PinFolders.Count), folder);
            RefreshPinFoldersUi();
            QueueSave();
        });
    }

    private void OpenSelectedPinFolder()
    {
        int i = FoldersList.SelectedIndex;
        if (i < 0 || i >= _settings.PinFolders.Count)
        {
            ShowToast("Select a folder in the list first");
            return;
        }
        var folder = _settings.PinFolders[i];
        if (!IsInfinite(folder))
        {
            ShowToast("\"" + folder.Name + "\" is a plain folder. Give a folder a feed address to make it an Infinite Folder");
            return;
        }
        CloseOverlays();
        OpenInfiniteFolderPanel(folder);
    }

    /// <summary>Refresh button / >infinite refresh.</summary>
    private Task RefreshLiveFeedsAsync() => RefreshInfiniteFoldersAsync(manual: true);

    private async Task RefreshInfiniteFoldersAsync(bool manual)
    {
        if (_infiniteBusy) return;
        var folders = _settings.PinFolders.Where(IsInfinite).ToList();
        if (folders.Count == 0)
        {
            if (manual) ShowToast("No Infinite Folders yet  ·  Settings > Spaces & Pins");
            return;
        }

        _infiniteBusy = true;
        try
        {
            int total = 0, failed = 0;
            foreach (var f in folders)
            {
                int n = await RefreshOneInfiniteFolderAsync(f);
                total += n;
                if (!string.IsNullOrEmpty(f.LastError)) failed++;
            }
            RefreshPinFoldersUi();
            QueueSave();

            if (manual)
            {
                string msg = total > 0 ? total + " new article" + (total == 1 ? "" : "s") : "Infinite Folders are up to date";
                if (failed > 0) msg += "  ·  " + failed + " feed" + (failed == 1 ? "" : "s") + " could not be read";
                ShowToast(msg);
            }
            else if (total > 0)
            {
                ShowToast("Infinite Folder: " + total + " new article" + (total == 1 ? "" : "s") + "  ·  >infinite opens it");
            }
        }
        catch { }
        finally { _infiniteBusy = false; }
    }

    /// <summary>Fetches one folder and merges the result. Returns the number of NEW articles. Errors go to folder.LastError.</summary>
    private static async Task<int> RefreshOneInfiniteFolderAsync(PinFolder folder)
    {
        try
        {
            var (items, resolvedFeed, error) = await FetchFeedAsync(folder.FeedUrl);
            if (error != null)
            {
                folder.LastError = error;
                return 0;
            }
            if (!string.IsNullOrEmpty(resolvedFeed)) folder.FeedUrl = resolvedFeed;

            int added = MergeFeedItems(folder, items);
            folder.LastRefreshed = DateTime.Now;
            folder.LastError = "";
            return added;
        }
        catch (Exception ex)
        {
            folder.LastError = ex.Message;
            return 0;
        }
    }

    // ---------------------------------------------------------------- merge

    private static int MergeFeedItems(PinFolder folder, List<FeedEntry> items)
    {
        var known = new HashSet<string>(folder.Entries.Select(e => e.Url), StringComparer.OrdinalIgnoreCase);
        var fresh = new List<FeedEntry>();
        foreach (var it in items)
        {
            if (known.Add(it.Url)) fresh.Add(it);
        }

        // Newest first overall. New articles without a date were stamped "now" when parsed, so they land on top.
        folder.Entries.AddRange(fresh);
        folder.Entries = folder.Entries.OrderByDescending(e => e.Published).ToList();

        // Cap: drop the oldest read/hidden ones first, unread ones last. (Hidden ones are only worth keeping while the
        // feed still lists them, otherwise they would come back; trimming the oldest first is good enough.)
        for (int i = folder.Entries.Count - 1; i >= 0 && folder.Entries.Count > InfiniteMaxEntries; i--)
        {
            var e = folder.Entries[i];
            if (e.Seen || e.Hidden) folder.Entries.RemoveAt(i);
        }
        if (folder.Entries.Count > InfiniteMaxEntries)
            folder.Entries.RemoveRange(InfiniteMaxEntries, folder.Entries.Count - InfiniteMaxEntries);

        return fresh.Count;
    }

    // ---------------------------------------------------------------- download + parse

    private static async Task<(List<FeedEntry> Items, string? ResolvedFeed, string? Error)> FetchFeedAsync(string feedUrl, bool allowDiscover = true)
    {
        var none = new List<FeedEntry>();
        try
        {
            if (!Uri.TryCreate(feedUrl, UriKind.Absolute, out var feedUri)
                || (feedUri.Scheme != Uri.UriSchemeHttp && feedUri.Scheme != Uri.UriSchemeHttps))
                return (none, null, "not a web address");

            using var req = new HttpRequestMessage(HttpMethod.Get, feedUri);
            req.Headers.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) Lemnis/1.0 InfiniteFolder");
            req.Headers.Accept.ParseAdd("application/rss+xml, application/atom+xml, application/xml;q=0.9, text/xml;q=0.8, text/html;q=0.5, */*;q=0.3");
            using var resp = await FeedHttp.SendAsync(req, HttpCompletionOption.ResponseHeadersRead);
            if (!resp.IsSuccessStatusCode) return (none, null, "server answered " + (int)resp.StatusCode);

            using var ms = new MemoryStream();
            await using (var stream = await resp.Content.ReadAsStreamAsync())
            {
                var buf = new byte[16384];
                int n;
                while ((n = await stream.ReadAsync(buf)) > 0)
                {
                    ms.Write(buf, 0, n);
                    if (ms.Length > InfiniteMaxFeedBytes) return (none, null, "feed is too large");
                }
            }
            byte[] bytes = ms.ToArray();

            XDocument? doc = null;
            try
            {
                using var xr = XmlReader.Create(new MemoryStream(bytes),
                    new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 20_000_000 });
                doc = XDocument.Load(xr);
            }
            catch { doc = null; }

            if (doc?.Root == null)
            {
                // Not XML: maybe a normal web page that advertises its feed.
                if (allowDiscover)
                {
                    string html = System.Text.Encoding.UTF8.GetString(bytes);
                    string? found = DiscoverFeedLink(html, feedUri);
                    if (found != null && !string.Equals(found, feedUrl, StringComparison.OrdinalIgnoreCase))
                    {
                        var (items2, _, err2) = await FetchFeedAsync(found, allowDiscover: false);
                        if (err2 != null) return (none, null, err2);
                        return (items2, found, null);
                    }
                }
                return (none, null, "no feed found at that address");
            }

            var items = ParseFeedDocument(doc, feedUri);
            if (items.Count == 0) return (none, null, "the feed has no articles");
            return (items, null, null);
        }
        catch (TaskCanceledException) { return (none, null, "timed out"); }
        catch (HttpRequestException ex) { return (none, null, ex.Message); }
        catch (Exception ex) { return (none, null, ex.Message); }
    }

    private static readonly Regex LinkTagRx = new(@"<link\b[^>]*>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex AttrRx = new(@"(\w[\w:-]*)\s*=\s*(?:""([^""]*)""|'([^']*)')", RegexOptions.Compiled);
    private static readonly Regex TagRx = new(@"<[^>]+>", RegexOptions.Compiled);
    private static readonly Regex SpaceRx = new(@"\s+", RegexOptions.Compiled);

    private static string? DiscoverFeedLink(string html, Uri pageUri)
    {
        foreach (Match m in LinkTagRx.Matches(html))
        {
            var attrs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (Match a in AttrRx.Matches(m.Value))
                attrs[a.Groups[1].Value] = a.Groups[2].Success ? a.Groups[2].Value : a.Groups[3].Value;

            if (!attrs.TryGetValue("rel", out var rel) || !rel.Contains("alternate", StringComparison.OrdinalIgnoreCase)) continue;
            if (!attrs.TryGetValue("type", out var type)) continue;
            if (!type.Contains("rss", StringComparison.OrdinalIgnoreCase) && !type.Contains("atom", StringComparison.OrdinalIgnoreCase)) continue;
            if (!attrs.TryGetValue("href", out var href) || string.IsNullOrWhiteSpace(href)) continue;
            if (Uri.TryCreate(pageUri, System.Net.WebUtility.HtmlDecode(href), out var abs)
                && (abs.Scheme == Uri.UriSchemeHttp || abs.Scheme == Uri.UriSchemeHttps))
                return abs.ToString();
        }
        return null;
    }

    private static List<FeedEntry> ParseFeedDocument(XDocument doc, Uri feedUri)
    {
        var list = new List<FeedEntry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var e in doc.Descendants().Where(x => x.Name.LocalName == "item" || x.Name.LocalName == "entry"))
        {
            string? url = FeedItemLink(e, feedUri);
            if (url == null || !seen.Add(url)) continue;

            string title = CleanFeedText(ChildValue(e, "title"));
            if (title.Length == 0) title = url;
            if (title.Length > 300) title = title.Substring(0, 300) + "…";

            string dateText = ChildValue(e, "pubDate");
            if (dateText.Length == 0) dateText = ChildValue(e, "published");
            if (dateText.Length == 0) dateText = ChildValue(e, "updated");
            if (dateText.Length == 0) dateText = ChildValue(e, "date");

            DateTime when = DateTime.Now;
            if (dateText.Length > 0 && DateTimeOffset.TryParse(dateText, System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.AssumeUniversal, out var dto))
                when = dto.LocalDateTime;

            list.Add(new FeedEntry { Title = title, Url = url, Published = when });
            if (list.Count >= 200) break;
        }
        return list;
    }

    private static string ChildValue(XElement parent, string localName)
        => parent.Elements().FirstOrDefault(c => c.Name.LocalName == localName)?.Value?.Trim() ?? "";

    private static string CleanFeedText(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        s = TagRx.Replace(s, " ");
        s = System.Net.WebUtility.HtmlDecode(s);
        return SpaceRx.Replace(s, " ").Trim();
    }

    private static string? FeedItemLink(XElement item, Uri feedUri)
    {
        string? href = null;
        foreach (var l in item.Elements().Where(c => c.Name.LocalName == "link"))
        {
            string? h = (string?)l.Attribute("href");          // Atom
            if (!string.IsNullOrWhiteSpace(h))
            {
                string rel = ((string?)l.Attribute("rel")) ?? "alternate";
                if (rel == "alternate") { href = h; break; }
                href ??= h;
            }
            else if (!string.IsNullOrWhiteSpace(l.Value))      // RSS
            {
                href = l.Value.Trim();
                break;
            }
        }
        if (string.IsNullOrWhiteSpace(href))
        {
            string guid = ChildValue(item, "guid");
            if (guid.StartsWith("http", StringComparison.OrdinalIgnoreCase)) href = guid;
        }
        if (string.IsNullOrWhiteSpace(href)) return null;

        if (!Uri.TryCreate(feedUri, href!.Trim(), out var abs)) return null;
        if (abs.Scheme != Uri.UriSchemeHttp && abs.Scheme != Uri.UriSchemeHttps) return null;
        return abs.ToString();
    }

    // ---------------------------------------------------------------- panels

    /// <summary>>infinite: picks a folder (opens it directly when there is only one). >infinite refresh refreshes. >infinite name opens that folder.</summary>
    private void OpenInfiniteFolders(string arg = "")
    {
        arg = arg.Trim();
        if (arg.Equals("refresh", StringComparison.OrdinalIgnoreCase) || arg.Equals("update", StringComparison.OrdinalIgnoreCase))
        {
            _ = RefreshInfiniteFoldersAsync(manual: true);
            return;
        }

        var folders = _settings.PinFolders.Where(IsInfinite).ToList();
        if (folders.Count == 0)
        {
            ShowToast("No Infinite Folders yet  ·  Settings > Spaces & Pins > Add folder or feed");
            return;
        }

        if (arg.Length > 0)
        {
            var byName = folders.FirstOrDefault(f => f.Name.Equals(arg, StringComparison.OrdinalIgnoreCase))
                         ?? folders.FirstOrDefault(f => f.Name.Contains(arg, StringComparison.OrdinalIgnoreCase));
            if (byName != null) { OpenInfiniteFolderPanel(byName); return; }
        }
        if (folders.Count == 1) { OpenInfiniteFolderPanel(folders[0]); return; }

        ShowListPanel("Infinite Folders", "Enter opens the folder",
            q => folders
                .Where(f => WordsMatch(q, f.Name, f.FeedUrl))
                .Select(f => new PanelItem
                {
                    Title = (f.UnreadCount > 0 ? "● " : "") + f.Name + "  (" + f.UnreadCount + " unread)",
                    Subtitle = InfiniteStatus(f),
                    Tag = f,
                })
                .ToList(),
            (it, _) => { if (it.Tag is PinFolder f) OpenInfiniteFolderPanel(f); });
    }

    private void OpenInfiniteFolderPanel(PinFolder folder)
    {
        string state = folder.VisibleCount == 0
            ? " · empty, press the Refresh button in Settings or type >infinite refresh"
            : "";
        ShowListPanel(folder.Name + " · Infinite Folder",
            "Enter opens (marks read) · Ctrl+Enter new tab · Ctrl+Delete hides" + state,
            q => folder.Entries
                .Where(e => !e.Hidden && WordsMatch(q, e.Title, e.Url))
                .Select(e => new PanelItem
                {
                    Title = (e.Seen ? "✓ " : "● ") + e.Title,
                    Subtitle = e.Published.ToString("g") + " · " + UrlUtil.HostOf(e.Url),
                    Tag = e,
                })
                .ToList(),
            (it, newTab) =>
            {
                if (it.Tag is not FeedEntry e) return;
                e.Seen = true;
                QueueSave();
                RefreshPinFoldersUi();
                OpenUrlFromPanel(e.Url, newTab);
            },
            it =>
            {
                if (it.Tag is not FeedEntry e) return;
                e.Hidden = true;
                QueueSave();
                RefreshPinFoldersUi();
            });
    }

    private static string InfiniteStatus(PinFolder f)
    {
        if (!string.IsNullOrEmpty(f.LastError)) return "⚠ " + f.LastError + " · " + f.FeedUrl;
        string when = f.LastRefreshed.HasValue ? "updated " + f.LastRefreshed.Value.ToString("g") : "not read yet";
        return f.VisibleCount + " articles · " + when;
    }
}
