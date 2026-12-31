namespace Lemnis;

// Address-bar commands for the "normal browser" features added from 0.14.6 on.
// Called at the top of the switch in TryHandleAddressCommandAsync (MainWindow.SearchFeatures.cs); add new commands here.
public partial class MainWindow
{
    private async Task<bool> TryHandleBasicsCommandAsync(string cmd)
    {
        // ">infinite refresh" / ">infinite <folder name>"
        if (cmd.StartsWith("infinite ") || cmd.StartsWith("infinitefolder "))
        {
            CloseOverlays();
            OpenInfiniteFolders(cmd.Substring(cmd.IndexOf(' ') + 1));
            return true;
        }

        switch (cmd)
        {
            case "palette":
            case "commands":
            case "cmd":
                OpenCommandPalette();
                return true;
            case "closed":
            case "recentlyclosed":
                CloseOverlays();
                OpenRecentlyClosedPanel();
                return true;
            case "closedwindows":
                CloseOverlays();
                OpenClosedWindowsPanel();
                return true;
            case "dnd":
            case "donotdisturb":
                CloseOverlays();
                ToggleDoNotDisturb();
                return true;
            case "notifications":
                CloseOverlays();
                OpenNotificationSettings();
                return true;
            case "mute":
            case "unmute":
                CloseOverlays();
                ToggleMediaMute(_active);
                return true;
            case "backup":
                CloseOverlays();
                OpenBackupRestoreDialog();
                return true;
            case "restore":
                CloseOverlays();
                _ = RestoreFullBackupAsync();
                return true;
            case "rollback":
            case "rollbackupdate":
                CloseOverlays();
                RollbackToPreviousBuild();
                return true;
            case "exportbookmarks":
                CloseOverlays();
                ExportBookmarks();
                return true;
            case "importbookmarks":
                CloseOverlays();
                ImportBookmarksFile();
                return true;
            case "autofill":
            case "addresses":
            case "cards":
                CloseOverlays();
                OpenAutofillDialog();
                return true;
            case "caret":
            case "caretbrowsing":
                CloseOverlays();
                ToggleCaretBrowsing();
                return true;
            case "contrast":
            case "highcontrast":
                CloseOverlays();
                ToggleHighContrast();
                return true;
            case "safebrowsing":
            case "smartscreen":
            case "phishing":
                CloseOverlays();
                _settings.PhishingProtection = !_settings.PhishingProtection;
                QueueSave();
                ApplyPhishingProtectionToAllTabs();
                ShowToast(_settings.PhishingProtection ? "Phishing and malware protection on" : "Phishing and malware protection off");
                return true;
            case "reopenwindow":
            case "restorewindow":
                CloseOverlays();
                ReopenClosedWindow();
                return true;
            case "share":
                CloseOverlays();
                ShareActive();
                return true;
            case "engines":
            case "searchengines":
                CloseOverlays();
                OpenSearchEnginesDialog();
                return true;
            case "importfirefox":
            case "firefox":
                CloseOverlays();
                ImportFirefoxBookmarks();
                return true;
            case "tasks":
                CloseOverlays();
                OpenTaskManager();
                return true;
            case "speed":
                CloseOverlays();
                await ShowSpeedReportAsync();
                return true;
            case "cookies":
                CloseOverlays();
                await ShowCookiesPanelAsync();
                return true;
            case "bar":
                CloseOverlays();
                ToggleBookmarkBar();
                return true;
            case "site":
            case "siteinfo":
            case "info":
                CloseOverlays();
                ShowSiteInfo();
                return true;
            case "print":
                CloseOverlays();
                PrintActive();
                return true;
            case "mobile":
            case "desktop":
            case "useragent":
            case "ua":
                CloseOverlays();
                ToggleMobileSite();
                return true;
            case "findtabs":
            case "findall":
            case "findintabs":
                CloseOverlays();
                _ = FindInAllTabsAsync();
                return true;
            case "block":
            case "blocksite":
                CloseOverlays();
                BlockCurrentSite();
                return true;
            case "focus":
            case "focusmode":
                CloseOverlays();
                ToggleFocusMode();
                return true;
            case "sync":
            case "syncnow":
                CloseOverlays();
                _ = RunSyncNowAsync();
                return true;
            case "bookmarkmanager":
            case "managebookmarks":
                CloseOverlays();
                OpenBookmarkManager();
                return true;
            case "savesession":
                CloseOverlays();
                SaveSession();
                return true;
            case "sessions":
            case "session":
                CloseOverlays();
                OpenSessionsPanel();
                return true;
            case "sidepanel":
            case "panel":
            case "side":
                CloseOverlays();
                ToggleSidePanel();
                return true;
            case "voice":
            case "listen":
            case "voicesearch":
                CloseOverlays();
                ToggleVoiceSearch();
                return true;
            case "sitesettings":
                CloseOverlays();
                OpenSiteSettings();
                return true;
            case "textonly":
            case "noimages":
                CloseOverlays();
                ToggleTextOnly();
                return true;
            case "savepage":
            case "saveas":
            case "mhtml":
                CloseOverlays();
                _ = SavePageAsAsync();
                return true;
            case "backlist":
            case "pages":
                CloseOverlays();
                _ = ShowHistoryListAsync();
                return true;
            case "lookup":
            case "define":
                CloseOverlays();
                _ = LookUpSelectionAsync();
                return true;
            case "importchrome":
            case "importedge":
            case "importbrave":
                CloseOverlays();
                ImportChromiumBookmarks();
                return true;
            case "archive":
            case "archived":
                CloseOverlays();
                OpenArchivePanel();
                return true;
            case "cache":
            case "storage":
                CloseOverlays();
                OpenCacheTools();
                return true;
            case "clips":
            case "links":
            case "copiedlinks":
                CloseOverlays();
                OpenCopiedLinks();
                return true;
            case "kiosk":
                EnterKiosk();
                return true;
            case "home":
            case "homepage":
                GoHome();
                return true;
            case "readlater":
            case "later":
                CloseOverlays();
                AddToReadingList();
                return true;
            case "readinglist":
            case "reading":
                CloseOverlays();
                OpenReadingListPanel();
                return true;
            case "infinite":
            case "infinitefolder":
            case "infinitefolders":
                CloseOverlays();
                OpenInfiniteFolders();
                return true;
            case "shot":
                CloseOverlays();
                await ShotVisibleAsync();
                return true;
            case "regionshot":
            case "areashot":
            case "snip":
                CloseOverlays();
                await ShotRegionAsync();
                return true;
            case "read":
            case "speak":
            case "readaloud":
                CloseOverlays();
                await ReadAloudAsync();
                return true;
            case "stopread":
            case "shh":
                StopReadAloud();
                return true;
            case "lock":
                CloseOverlays();
                if (HasPin) LockBrowser(); else ShowToast("Set a PIN first: Settings > Privacy > Browser lock");
                return true;
            case "newwindow":
            case "window":
                CloseOverlays();
                OpenNewWindow();
                return true;
            case "qr":
                CloseOverlays();
                ShowQrDialog();
                return true;
            case "guest":
                CloseOverlays();
                StartGuestWindow();
                return true;
            case "profile":
            case "profiles":
            case "switchprofile":
                CloseOverlays();
                OpenProfilesPanel();
                return true;
            case "installapp":
            case "app":
                CloseOverlays();
                InstallSiteAsApp();
                return true;
            case "cast":
                CloseOverlays();
                OpenCastPanel();
                return true;
            case "translate":
                CloseOverlays();
                await TranslateActiveAsync();
                return true;
            case "pdf":
            case "savepdf":
            case "topdf":
                CloseOverlays();
                await SavePageAsPdfAsync();
                return true;
            case "save":
                CloseOverlays();
                await SavePageAsAsync();
                return true;
            case "menu":
                CloseOverlays();
                OpenPageMenu(_pageMenuButton);
                return true;
            case "devtools":
            case "dev":
                CloseOverlays();
                OpenDevTools();
                return true;
            case "source":
            case "viewsource":
                CloseOverlays();
                await ViewSourceAsync();
                return true;
            case "permissions":
            case "perms":
                CloseOverlays();
                await ShowPermissionsPanelAsync();
                return true;
        }
        return false;
    }
}
