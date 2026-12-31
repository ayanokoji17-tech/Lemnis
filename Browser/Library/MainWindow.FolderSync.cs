using System.IO;
using System.Text.Json;
using System.Windows;

namespace Lemnis;

// Folder sync (0.14.91, queue 6 item 66). No server: Settings > General > "Sync folder" = a folder that you also sync with
// OneDrive / Dropbox / Google Drive / a USB stick. "Sync now" (page menu, >sync, Settings) MERGES the file
// "Lemnis-sync.json" in that folder into this browser and writes the merged result back, so a second PC doing the same
// ends up with the union. Optional "Sync automatically" does it at start and when the browser closes.
// What is synced: bookmarks, reading list, saved sessions, history (newest 5000; skipped while "clear history on exit" is on).
// NOT synced: saved addresses, settings, open tabs, cookies.
// Merge rules: bookmarks by address+folder, reading list by address (read wins), history by address+minute, sessions by name
// (the newer one wins). Deletions are tracked with tombstones (deleted item key + UTC time, kept 90 days) so removing a bookmark,
// reading-list item or session on one PC deletes it on the other PCs too instead of coming back. Not for guest windows.
public partial class MainWindow
{
    private const string SyncFileName = "Lemnis-sync.json";

    private sealed class SyncPayload
    {
        public int Version { get; set; } = 1;
        public DateTime SavedAt { get; set; } = DateTime.Now;
        public List<BookmarkEntry> Bookmarks { get; set; } = new();
        public List<ReadingListEntry> ReadingList { get; set; } = new();
        public List<SessionEntry> Sessions { get; set; } = new();
        public List<HistoryEntry> History { get; set; } = new();
        public Dictionary<string, long> BookmarkTombstones { get; set; } = new();
        public Dictionary<string, long> ReadingListTombstones { get; set; } = new();
        public Dictionary<string, long> SessionTombstones { get; set; } = new();
    }

    private bool _syncBusy;

    private static string SyncKeyUrl(string u) => (u ?? "").Trim().TrimEnd('/').ToLowerInvariant();

    private static string BmKey(BookmarkEntry b) => SyncKeyUrl(b.Url) + "|" + (b.Folder ?? "").ToLowerInvariant();
    private static string RlKey(ReadingListEntry r) => SyncKeyUrl(r.Url);
    private static string SeKey(SessionEntry s) => (s.Name ?? "").Trim().ToLowerInvariant();

    private static long UtcTicks(DateTime dt) =>
        (dt.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(dt, DateTimeKind.Local) : dt).ToUniversalTime().Ticks;

    private static void PruneTombstones(Dictionary<string, long> map)
    {
        long cutoff = DateTime.UtcNow.AddDays(-90).Ticks;
        foreach (var k in map.Where(kv => kv.Value < cutoff).Select(kv => kv.Key).ToList()) map.Remove(k);
    }

    private static void MergeTombstoneDict(Dictionary<string, long> local, Dictionary<string, long>? remote)
    {
        if (remote == null) return;
        foreach (var kv in remote)
            if (!local.TryGetValue(kv.Key, out long t) || kv.Value > t) local[kv.Key] = kv.Value;
    }

    /// <summary>Turns keys that were present after our last sync but are gone now into tombstones (catches deletions from every UI path).</summary>
    private void CaptureLocalDeletions()
    {
        long now = DateTime.UtcNow.Ticks;
        var curBm = new HashSet<string>(_settings.Bookmarks.Select(BmKey));
        foreach (string k in _settings.LastSyncBookmarkKeys)
            if (!curBm.Contains(k) && !_settings.BookmarkTombstones.ContainsKey(k)) _settings.BookmarkTombstones[k] = now;

        var curRl = new HashSet<string>(_settings.ReadingList.Select(RlKey));
        foreach (string k in _settings.LastSyncReadingKeys)
            if (!curRl.Contains(k) && !_settings.ReadingListTombstones.ContainsKey(k)) _settings.ReadingListTombstones[k] = now;

        var curSe = new HashSet<string>(_settings.Sessions.Select(SeKey));
        foreach (string k in _settings.LastSyncSessionKeys)
            if (!curSe.Contains(k) && !_settings.SessionTombstones.ContainsKey(k)) _settings.SessionTombstones[k] = now;
    }

    private static bool IsDeleted(Dictionary<string, long> tombs, string key, long itemUtcTicks)
        => tombs.TryGetValue(key, out long t) && t >= itemUtcTicks;

    /// <summary>Merge remote into the local settings; returns how many entries were added, changed or removed by sync.</summary>
    private int MergeSyncPayload(SyncPayload remote)
    {
        int added = 0;
        CaptureLocalDeletions();
        PruneTombstones(_settings.BookmarkTombstones);
        PruneTombstones(_settings.ReadingListTombstones);
        PruneTombstones(_settings.SessionTombstones);
        MergeTombstoneDict(_settings.BookmarkTombstones, remote.BookmarkTombstones);
        MergeTombstoneDict(_settings.ReadingListTombstones, remote.ReadingListTombstones);
        MergeTombstoneDict(_settings.SessionTombstones, remote.SessionTombstones);

        // Apply deletions (from any PC) to items we still hold locally, unless the item was re-added after the deletion.
        added += _settings.Bookmarks.RemoveAll(b => IsDeleted(_settings.BookmarkTombstones, BmKey(b), UtcTicks(b.AddedAt)));
        added += _settings.ReadingList.RemoveAll(r => IsDeleted(_settings.ReadingListTombstones, RlKey(r), UtcTicks(r.AddedAt)));
        added += _settings.Sessions.RemoveAll(s => IsDeleted(_settings.SessionTombstones, SeKey(s), UtcTicks(s.SavedAt)));

        var bmKeys = new HashSet<string>(_settings.Bookmarks.Select(BmKey));
        foreach (var b in remote.Bookmarks)
        {
            if (string.IsNullOrWhiteSpace(b.Url)) continue;
            string k = BmKey(b);
            if (IsDeleted(_settings.BookmarkTombstones, k, UtcTicks(b.AddedAt))) continue;
            if (bmKeys.Add(k))
            { _settings.Bookmarks.Add(new BookmarkEntry { Title = b.Title ?? "", Url = b.Url, Folder = b.Folder ?? "", AddedAt = b.AddedAt }); added++; }
        }

        foreach (var r in remote.ReadingList)
        {
            if (string.IsNullOrWhiteSpace(r.Url) || IsDeleted(_settings.ReadingListTombstones, RlKey(r), UtcTicks(r.AddedAt))) continue;
            var have = _settings.ReadingList.FirstOrDefault(x => RlKey(x) == RlKey(r));
            if (have == null) { _settings.ReadingList.Add(new ReadingListEntry { Title = r.Title ?? "", Url = r.Url, AddedAt = r.AddedAt, Read = r.Read }); added++; }
            else if (r.Read && !have.Read) { have.Read = true; added++; }
        }

        foreach (var s in remote.Sessions)
        {
            if (string.IsNullOrWhiteSpace(s.Name) || s.Urls == null || s.Urls.Count == 0) continue;
            if (IsDeleted(_settings.SessionTombstones, SeKey(s), UtcTicks(s.SavedAt))) continue;
            var have = _settings.Sessions.FirstOrDefault(x => string.Equals(x.Name, s.Name, StringComparison.OrdinalIgnoreCase));
            if (have == null) { _settings.Sessions.Add(new SessionEntry { Name = s.Name, SavedAt = s.SavedAt, Urls = s.Urls.ToList() }); added++; }
            else if (s.SavedAt > have.SavedAt) { have.SavedAt = s.SavedAt; have.Urls = s.Urls.ToList(); added++; }
        }

        if (!_settings.ExitClearHistory)
        {
            string HKey(HistoryEntry h) => SyncKeyUrl(h.Url) + "|" + h.VisitedAt.ToString("yyyyMMddHHmm");
            var hKeys = new HashSet<string>(_settings.History.Select(HKey));
            hKeys.UnionWith(_settings.HistoryDeleted);
            foreach (var h in remote.History)
                if (!string.IsNullOrWhiteSpace(h.Url) && !IsHistoryExcluded(h.Url)
                    && h.VisitedAt > _settings.HistoryClearedAt && hKeys.Add(HKey(h)))
                { _settings.History.Add(new HistoryEntry { Title = h.Title ?? "", Url = h.Url, VisitedAt = h.VisitedAt }); added++; }
            _settings.History.Sort((a, b) => a.VisitedAt.CompareTo(b.VisitedAt));
            if (_settings.History.Count > 5000) _settings.History.RemoveRange(0, _settings.History.Count - 5000);
        }
        return added;
    }

    private SyncPayload BuildSyncPayload()
    {
        CaptureLocalDeletions();
        return new()
        {
            SavedAt = DateTime.Now,
            Bookmarks = _settings.Bookmarks.ToList(),
            ReadingList = _settings.ReadingList.ToList(),
            Sessions = _settings.Sessions.ToList(),
            History = _settings.ExitClearHistory ? new() : _settings.History.Skip(Math.Max(0, _settings.History.Count - 5000)).ToList(),
            BookmarkTombstones = new Dictionary<string, long>(_settings.BookmarkTombstones),
            ReadingListTombstones = new Dictionary<string, long>(_settings.ReadingListTombstones),
            SessionTombstones = new Dictionary<string, long>(_settings.SessionTombstones),
        };
    }

    private void RememberSyncedKeys()
    {
        _settings.LastSyncBookmarkKeys = _settings.Bookmarks.Select(BmKey).Distinct().ToList();
        _settings.LastSyncReadingKeys = _settings.ReadingList.Select(RlKey).Distinct().ToList();
        _settings.LastSyncSessionKeys = _settings.Sessions.Select(SeKey).Distinct().ToList();
    }

    /// <summary>Returns a short result text, or null with an error text in err.</summary>
    private async Task<string> SyncFolderNowAsync()
    {
        string dir = (_settings.SyncFolder ?? "").Trim();
        if (dir.Length == 0) return "Choose a sync folder first (Settings > General > Sync folder)";
        if (RunFlags.IsGuest) return "Sync is off in guest windows";
        if (_syncBusy) return "Sync is already running";
        _syncBusy = true;
        try
        {
            Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, SyncFileName);
            int added = 0;
            if (File.Exists(file))
            {
                string json = await File.ReadAllTextAsync(file);
                var remote = JsonSerializer.Deserialize<SyncPayload>(json);
                if (remote != null) added = MergeSyncPayload(remote);
            }
            string tmp = file + ".tmp";
            await File.WriteAllTextAsync(tmp, JsonSerializer.Serialize(BuildSyncPayload(), new JsonSerializerOptions { WriteIndented = false }));
            File.Move(tmp, file, true);
            RememberSyncedKeys();
            if (added > 0)
            {
                BookmarksChanged();
                try { RefreshHistoryAndDownloadsUi(); } catch { }
            }
            QueueSave();
            return added == 0 ? "Synced: nothing new from the folder" : $"Synced: {added} new or changed item{(added == 1 ? "" : "s")} merged";
        }
        catch (Exception ex)
        {
            return "Sync failed: " + ex.Message;
        }
        finally { _syncBusy = false; }
    }

    private async Task RunSyncNowAsync() => ShowToast(await SyncFolderNowAsync());

    private void SyncOnStart()
    {
        if (_settings.SyncAuto && (_settings.SyncFolder ?? "").Trim().Length > 0 && !RunFlags.IsGuest)
            _ = RunSyncNowAsync();
    }

    // Closing is synchronous: merge and write with plain file calls (small file), never blocks long.
    private void SyncOnClose()
    {
        try
        {
            string dir = (_settings.SyncFolder ?? "").Trim();
            if (!_settings.SyncAuto || dir.Length == 0 || RunFlags.IsGuest) return;
            Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, SyncFileName);
            if (File.Exists(file))
            {
                var remote = JsonSerializer.Deserialize<SyncPayload>(File.ReadAllText(file));
                if (remote != null) MergeSyncPayload(remote);
            }
            string tmp = file + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(BuildSyncPayload()));
            File.Move(tmp, file, true);
            RememberSyncedKeys();
        }
        catch { /* closing must go on */ }
    }

    private void AddFolderSyncSettingsRows()
    {
        AddRow("General", "sync", "Sync between PCs", "\uE895", "\uE895",
            "Sync folder", "A folder that OneDrive, Dropbox or Google Drive also keeps in sync. Bookmarks, reading list, sessions and history are merged through a file in it.",
            SettingText(() => _settings.SyncFolder, v => _settings.SyncFolder = v, 300),
            extraWords: "sync folder onedrive dropbox google drive backup merge devices computers");
        AddRow("General", "sync", "Sync between PCs", "\uE895", "\uE895",
            "Sync automatically", "Merge at start and when the browser closes. Deletions on one PC carry over (no server needed — uses your folder)",
            SettingCheck(() => _settings.SyncAuto, v => _settings.SyncAuto = v),
            extraWords: "sync automatically start close");
    }

}
