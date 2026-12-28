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
// (the newer one wins). LIMIT of a union merge: something you delete on one PC comes back from the other until it is deleted there
// too (there are no tombstones). Not for guest windows or private tabs.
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
    }

    private bool _syncBusy;

    private static string SyncKeyUrl(string u) => (u ?? "").Trim().TrimEnd('/').ToLowerInvariant();

    /// <summary>Merge remote into the local settings; returns how many entries were added or changed.</summary>
    private int MergeSyncPayload(SyncPayload remote)
    {
        int added = 0;
        var bmKeys = new HashSet<string>(_settings.Bookmarks.Select(b => SyncKeyUrl(b.Url) + "|" + b.Folder.ToLowerInvariant()));
        foreach (var b in remote.Bookmarks)
            if (!string.IsNullOrWhiteSpace(b.Url) && bmKeys.Add(SyncKeyUrl(b.Url) + "|" + (b.Folder ?? "").ToLowerInvariant()))
            { _settings.Bookmarks.Add(new BookmarkEntry { Title = b.Title ?? "", Url = b.Url, Folder = b.Folder ?? "", AddedAt = b.AddedAt }); added++; }

        foreach (var r in remote.ReadingList)
        {
            if (string.IsNullOrWhiteSpace(r.Url)) continue;
            var have = _settings.ReadingList.FirstOrDefault(x => SyncKeyUrl(x.Url) == SyncKeyUrl(r.Url));
            if (have == null) { _settings.ReadingList.Add(new ReadingListEntry { Title = r.Title ?? "", Url = r.Url, AddedAt = r.AddedAt, Read = r.Read }); added++; }
            else if (r.Read && !have.Read) { have.Read = true; added++; }
        }

        foreach (var s in remote.Sessions)
        {
            if (string.IsNullOrWhiteSpace(s.Name) || s.Urls == null || s.Urls.Count == 0) continue;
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
                if (!string.IsNullOrWhiteSpace(h.Url) && h.VisitedAt > _settings.HistoryClearedAt && hKeys.Add(HKey(h)))
                { _settings.History.Add(new HistoryEntry { Title = h.Title ?? "", Url = h.Url, VisitedAt = h.VisitedAt }); added++; }
            _settings.History.Sort((a, b) => a.VisitedAt.CompareTo(b.VisitedAt));
            if (_settings.History.Count > 5000) _settings.History.RemoveRange(0, _settings.History.Count - 5000);
        }
        return added;
    }

    private SyncPayload BuildSyncPayload() => new()
    {
        SavedAt = DateTime.Now,
        Bookmarks = _settings.Bookmarks.ToList(),
        ReadingList = _settings.ReadingList.ToList(),
        Sessions = _settings.Sessions.ToList(),
        History = _settings.ExitClearHistory ? new() : _settings.History.Skip(Math.Max(0, _settings.History.Count - 5000)).ToList(),
    };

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
        }
        catch { /* closing must go on */ }
    }

    partial void AddMoreSettingsRowsLater23()
    {
        AddRow("General", "sync", "Sync between PCs", "\uE895", "\uE895",
            "Sync folder", "A folder that OneDrive, Dropbox or Google Drive also keeps in sync. Bookmarks, reading list, sessions and history are merged through a file in it.",
            SettingText(_settings.SyncFolder, v => _settings.SyncFolder = v, 300),
            extraWords: "sync folder onedrive dropbox google drive backup merge devices computers");
        AddRow("General", "sync", "Sync between PCs", "\uE895", "\uE895",
            "Sync automatically", "Merge at start and when the browser closes. You can always use >sync",
            SettingCheck(_settings.SyncAuto, v => _settings.SyncAuto = v),
            extraWords: "sync automatically start close");
        AddMoreSettingsRowsLater24();
    }

    partial void AddMoreSettingsRowsLater24();
}
