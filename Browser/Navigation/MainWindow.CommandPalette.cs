using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Lemnis;

// Command palette (Ctrl+Shift+M, remappable). > commands only, @ open tabs only, otherwise a mix of commands, tabs,
// bookmarks, history and a web-search fallback. Runs 100% locally.
public partial class MainWindow
{
    private sealed record PaletteCommand(string Name, string Detail, Action Run, string Keywords);

    private List<PaletteCommand> PaletteCommands()
    {
        void Settings(string page)
        {
            CloseOverlays();
            ShowOverlay(SettingsOverlay);
            SelectSettingsPage(page);
        }

        return new List<PaletteCommand>
        {
            new("New tab", "Open a new tab", () => _ = AddTabAsync(null), "open tab plus"),
            new("New window", "Open another Lemnis window (Ctrl+N)", () => OpenNewWindow(), "window open"),
            new("New Private tab", "Browse without saving history, cookies or tab records", () => _ = OpenPrivateTabAsync(), "incognito private tab"),
            new("Close current tab", "Close the active tab (Ctrl+W)", () => { if (_active != null) _ = CloseTabAsync(_active); }, "close remove tab"),
            new("Reopen last closed tab", "Restore the tab you most recently closed (Ctrl+Shift+T)", () => _ = ReopenLastClosedTabAsync(), "undo closed restore reopen tab"),
            new("Recently closed tabs…", "Search and reopen recently closed tabs", () => OpenRecentlyClosedPanel(), "history closed tabs restore undo"),
            new("Reopen closed window", "Restore all tabs from the last closed window", () => ReopenClosedWindow(), "restore window closed"),
            new("Closed windows list…", "Browse closed windows saved across restarts", () => OpenClosedWindowsPanel(), "windows closed history"),
            new("Command palette", "Show this palette", () => OpenCommandPalette(), "actions launcher"),
            new("Toggle ad blocker", "Turn ad blocking on or off (Ctrl+Shift+L) — independent of tracking prevention", () => ToggleAds(), "ads adblock block ads shield"),
            new("Toggle cross-site tracking prevention", "Switch tracking prevention between Balanced and Off", () =>
            {
                _settings.TrackingPreventionLevel = _settings.TrackingPreventionLevel == "Off" ? "Balanced" : "Off";
                _settings.PreventCrossSiteTracking = _settings.TrackingPreventionLevel != "Off";
                ApplyTrackingPreventionToAllCores();
                QueueSave();
                ShowToast("Tracking prevention: " + _settings.TrackingPreventionLevel);
            }, "privacy tracking protection"),
            new("Toggle dark mode on this site", "Force dark styling on the current website", () => ToggleDarkSite(), "dark theme night"),
            new("Reading mode", "Reader view with font, theme and width controls (Ctrl+Shift+R)", () => _ = ToggleReaderAsync(), "reader read article text"),
            new("Find in this page", "Search text on the current page (Ctrl+F)", () => OpenFindBar(), "search find text page"),
            new("Find in all open tabs", "Search text across every tab", () => _ = FindInAllTabsAsync(), "find search tabs all"),
            new("Mute / unmute current tab", "Toggle sound in the active tab", () => ToggleMediaMute(_active), "mute sound audio volume silence"),
            new("Do Not Disturb (notifications)", "Pause or resume website notification banners", () => ToggleDoNotDisturb(), "dnd notifications silence quiet"),
            new("Picture in Picture (float video)", "Float a video from this page in a mini player", () => _ = FloatVideoInTabAsync(_active ?? _mediaTab), "pip video float picture"),
            new("Bookmarks manager…", "View, search, organize and edit bookmarks", () => OpenBookmarkManager(), "favorites bookmarks manager folder"),
            new("Bookmark this page", "Add or remove the current page from bookmarks", () => ToggleBookmark(), "favorite star bookmark add"),
            new("History…", "Open browsing history", () => OpenHistoryTab(), "history past visited"),
            new("Downloads…", "Open the downloads panel", () => OpenDownloadsPanel(), "downloads files"),
            new("Task manager", "See memory and CPU use of tabs and close heavy ones", () => OpenTaskManager(), "memory cpu ram processes performance"),
            new("Save all tabs as a session", "Save current tabs so you can reopen them later", () => SaveSessionCommand(), "session save tabs group"),
            new("Sessions…", "Open saved tab sessions", () => OpenSessionsPanel(), "sessions restore group tabs"),
            new("Sync folder (local)…", "Sync bookmarks/sessions with a local folder you choose (no server)", () => Settings("Privacy"), "sync folder local bookmarks"),
            new("Backup, restore & rollback…", "Encrypted .lmbak backup of settings/data, or roll back to the previous build", () => OpenBackupRestoreDialog(), "backup restore rollback downgrade export import"),
            new("Lock browser", "Lock Lemnis behind your PIN / Windows Hello", () => LockBrowser(), "lock pin security hello"),
            new("Clear browsing data…", "Choose what local data to clear", () => OpenClearDataDialog(), "clear delete cache cookies history data"),
            new("Settings: General", "Open General settings", () => Settings("General"), "preferences options general settings"),
            new("Settings: Appearance & themes", "Theme presets, colors, fonts", () => Settings("Themes"), "theme color appearance dark light preset"),
            new("Settings: Tabs", "Tab layout, previews, middle-click close, new tab page", () => Settings("Tabs"), "tabs layout vertical horizontal home"),
            new("Settings: Passwords", "Local password vault and password extension options", () => Settings("Passwords"), "passwords keeper vault"),
            new("Settings: Privacy & tracking", "Tracking prevention, ad blocking, notifications, permissions", () => Settings("Privacy"), "privacy tracking ads notifications permissions security"),
            new("Settings: Extensions", "Install or manage browser extensions", () => Settings("Extensions"), "extensions addons plugins"),
            new("Settings: Keyboard shortcuts", "View or remap keyboard shortcuts", () => Settings("Keyboard & Mouse"), "shortcuts hotkeys keys mouse"),
            new("Site permissions…", "View and reset remembered site permissions", () => _ = ShowPermissionsPanelAsync(), "permissions camera microphone location notifications"),
            new("Site information & security", "Certificate, permissions and session certificate bypass for this site", () => ShowSiteInfo(), "certificate https ssl security site info"),
            new("Full backup now", "Save an encrypted or plain .lmbak backup", () => _ = ExportFullBackupAsync(), "backup save export"),
            new("Restore backup…", "Restore a .lmbak backup file", () => _ = RestoreFullBackupAsync(), "restore import backup"),
            new("Roll back to previous build", "Restore Lemnis.previous.exe if an update caused trouble", () => RollbackToPreviousBuild(), "rollback downgrade revert previous version"),
        };
    }

    private void OpenCommandPalette(string initial = "")
    {
        CloseOverlays();
        var cmds = PaletteCommands();

        var win = ShowListPanel(
            "Command palette",
            "Type a command · > commands only · @ switch tabs · plain text also searches bookmarks, history and the web · Ctrl+Enter opens in new tab",
            q =>
            {
                string raw = q.Trim();
                bool onlyCmd = raw.StartsWith('>');
                bool onlyTabs = raw.StartsWith('@');
                string term = onlyCmd || onlyTabs ? raw.Substring(1).Trim() : raw;
                var result = new List<PanelItem>();

                bool MatchCmd(PaletteCommand c) => term.Length == 0 || WordsMatch(term, c.Name + " " + c.Keywords);
                bool MatchText(string text) => term.Length == 0 || WordsMatch(term, text);

                if (!onlyTabs)
                {
                    foreach (var c in cmds.Where(MatchCmd).Take(onlyCmd ? 60 : 12))
                        result.Add(new PanelItem { Title = (term.Length == 0 || onlyCmd ? "" : "") + c.Name, Subtitle = "Command · " + c.Detail, Tag = c });
                }

                if (!onlyCmd)
                {
                    foreach (var sp in _spaces.ToList())
                    {
                        foreach (var t in sp.Tabs.ToList())
                        {
                            if (t.Closed) continue;
                            string title = string.IsNullOrWhiteSpace(t.Title) ? (string.IsNullOrEmpty(t.Url) ? "New tab" : t.Url) : t.Title;
                            if (!MatchText(title + " " + t.Url)) continue;
                            result.Add(new PanelItem
                            {
                                Title = (onlyTabs ? "" : "Tab: ") + title,
                                Subtitle = $"{sp.Name} · {t.Url}",
                                Tag = new TabRef(sp, t),
                            });
                        }
                    }
                    if (term.Length > 0)
                    {
                        foreach (var b in _settings.Bookmarks.Where(b => !b.Url.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase) && WordsMatch(term, b.Title + " " + b.Url)).Take(6))
                            result.Add(new PanelItem { Title = "Bookmark: " + b.Title, Subtitle = b.Url, Tag = b });
                        foreach (var h in _settings.History.AsEnumerable().Reverse().Where(h => !string.IsNullOrWhiteSpace(h.Url) && WordsMatch(term, h.Title + " " + h.Url)).Take(6))
                            result.Add(new PanelItem { Title = "History: " + (string.IsNullOrWhiteSpace(h.Title) ? h.Url : h.Title), Subtitle = h.Url, Tag = h });
                        string? resolved = UrlUtil.ResolveInput(term, _settings.DefaultSearchTemplate, _settings.SiteShortcuts, _settings.TryHttpsFirst);
                        string searchUrl = resolved ?? string.Format(_settings.DefaultSearchTemplate, Uri.EscapeDataString(term));
                        bool looksLikeUrl = resolved != null && (resolved.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || resolved.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) && !term.Contains(' ');
                        result.Add(new PanelItem
                        {
                            Title = looksLikeUrl ? $"Open {term}" : $"Search the web for \"{term}\"",
                            Subtitle = searchUrl,
                            Tag = new UriTarget(searchUrl),
                        });
                    }
                }

                if (result.Count == 0 && term.Length > 0)
                {
                    string? resolved = UrlUtil.ResolveInput(term, _settings.DefaultSearchTemplate, _settings.SiteShortcuts, _settings.TryHttpsFirst);
                    string searchUrl = resolved ?? string.Format(_settings.DefaultSearchTemplate, Uri.EscapeDataString(term));
                    result.Add(new PanelItem { Title = $"Search the web for \"{term}\"", Subtitle = searchUrl, Tag = new UriTarget(searchUrl) });
                }
                return result;
            },
            (it, newTab) =>
            {
                switch (it.Tag)
                {
                    case PaletteCommand c:
                        try { c.Run(); } catch (Exception ex) { ShowToast("Command failed: " + Trunc(ex.Message, 90)); }
                        break;
                    case TabRef tr:
                        _ = ActivateTabFromPaletteAsync(tr);
                        break;
                    case BookmarkEntry bm:
                        if (newTab) _ = AddTabAsync(bm.Url);
                        else _ = NavigateActiveAsync(bm.Url);
                        break;
                    case HistoryEntry he:
                        if (newTab) _ = AddTabAsync(he.Url);
                        else _ = NavigateActiveAsync(he.Url);
                        break;
                    case UriTarget ut:
                        if (newTab) _ = AddTabAsync(ut.Url);
                        else _ = NavigateActiveAsync(ut.Url);
                        break;
                }
            },
            closeOnDeactivate: true);

        if (!string.IsNullOrEmpty(initial) && win.Content is DockPanel dock)
        {
            var tb = dock.Children.OfType<TextBox>().FirstOrDefault();
            if (tb != null)
            {
                tb.Text = initial;
                tb.CaretIndex = tb.Text.Length;
                tb.Focus();
            }
        }
        else if (win.Content is DockPanel d2)
        {
            var tb2 = d2.Children.OfType<TextBox>().FirstOrDefault();
            tb2?.Focus();
        }
    }

    private sealed record UriTarget(string Url);

    private async Task ActivateTabFromPaletteAsync(TabRef tr)
    {
        try
        {
            if (tr.Tab.Closed) return;
            if (tr.Space != null && _current != tr.Space)
            {
                int idx = _spaces.IndexOf(tr.Space);
                if (idx >= 0) await SwitchSpaceIndexAsync(idx);
            }
            if (_current?.Tabs.Contains(tr.Tab) == true)
                await ActivateTabAsync(tr.Tab);
            else
            {
                int idx = -1;
                for (int i = 0; i < _spaces.Count; i++)
                    if (_spaces[i].Name == tr.Tab.SpaceName) { idx = i; break; }
                if (idx >= 0 && _current != _spaces[idx]) await SwitchSpaceIndexAsync(idx);
                if (_current?.Tabs.Contains(tr.Tab) == true) await ActivateTabAsync(tr.Tab);
            }
        }
        catch { }
    }

    private void SaveSessionCommand()
    {
        try
        {
            var urls = _current?.Tabs.Where(t => !t.IsPrivate && !string.IsNullOrWhiteSpace(t.Url)).Select(t => t.Url).ToList() ?? new List<string>();
            if (urls.Count == 0) { ShowToast("No non-private tabs to save"); return; }
            SaveSession();
        }
        catch { ShowToast("Could not save session"); }
    }
}
