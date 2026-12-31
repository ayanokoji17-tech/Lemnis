using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Microsoft.Web.WebView2.Core;

namespace Lemnis;

// Page menu (0.14.8): a "⋯" button after the site-info icon in the top nav arrows (and ">menu").
// Holds the everyday browser actions that had no menu entry: Print, Save page as, Find, zoom, site info, permissions,
// history, downloads, settings. Later versions add their items in BuildPageMenu().
public partial class MainWindow
{
    private Button? _pageMenuButton;

    private void BuildPageMenuButton()
    {
        _pageMenuButton = new Button
        {
            Content = "\uE712",   // more
            FontFamily = SiteIconFont,
            FontSize = 12,
            Padding = new Thickness(6, 2, 6, 2),
            ToolTip = "Page menu",
            Cursor = Cursors.Hand,
            Focusable = false,
        };
        if (TryFindResource("GhostButton") is Style st) _pageMenuButton.Style = st;
        System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(_pageMenuButton, true);
        _pageMenuButton.Click += (_, _) => OpenPageMenu(_pageMenuButton);
        AddressControlHost.Children.Add(_pageMenuButton);
    }

    private void OpenPageMenu(FrameworkElement? anchor)
    {
        var menu = BuildPageMenu();
        if (anchor != null && anchor.IsVisible)
        {
            menu.PlacementTarget = anchor;
            menu.Placement = PlacementMode.Bottom;
        }
        else
        {
            menu.Placement = PlacementMode.MousePoint;
        }
        menu.IsOpen = true;
    }

    private ContextMenu BuildPageMenu()
    {
        var menu = new ContextMenu();
        bool page = _active?.View.CoreWebView2 != null && !string.IsNullOrEmpty(_active.Url);

        MenuItem Item(string header, string gesture, Action action, bool enabled = true)
        {
            var mi = new MenuItem { Header = header, InputGestureText = gesture, IsEnabled = enabled };
            mi.Click += (_, _) => action();
            return mi;
        }

        menu.Items.Add(Item("New tab", "Ctrl+T", () => HandleShortcut("t", false)));
        menu.Items.Add(Item("New private tab", "Ctrl+Shift+N", () => HandleShortcut("n", true)));
        menu.Items.Add(Item("New window", "Ctrl+N", () => OpenNewWindow()));
        menu.Items.Add(Item("Profiles…", "", OpenProfilesPanel));
        menu.Items.Add(Item("New guest window", "", StartGuestWindow));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Print…", "Ctrl+P", PrintActive, page));
        menu.Items.Add(Item("Save page as…", "", () => _ = SavePageAsAsync(), page));
        menu.Items.Add(Item("Save page as PDF…", "", () => _ = SavePageAsPdfAsync(), page));
        menu.Items.Add(Item("Share page…", "", ShareActive, page));
        menu.Items.Add(Item("QR code for this page…", "", ShowQrDialog, page));
        menu.Items.Add(Item("Screenshot (copy)", "", () => _ = ShotVisibleAsync(), page));
        menu.Items.Add(Item("Screenshot of the whole page", "", () => _ = ShotFullPageAsync(), page));
        menu.Items.Add(Item("Screenshot of an area…", "", () => _ = ShotRegionAsync(), page));
        menu.Items.Add(Item("Install this site as an app…", "", InstallSiteAsApp, page));
        menu.Items.Add(Item("Cast to TV or speaker…", "", OpenCastPanel));
        menu.Items.Add(Item("Picture-in-picture (float video)", "Ctrl+Shift+P", () => _ = FloatVideoInTabAsync(_active), page));
        menu.Items.Add(Item("Autofill (addresses)…", "", OpenAutofillDialog));
        menu.Items.Add(Item("Translate this page", "", () => _ = TranslateActiveAsync(), page));
        menu.Items.Add(Item("Find in all tabs…", "Ctrl+Shift+F", () => _ = FindInAllTabsAsync()));
        menu.Items.Add(Item("Block this site (focus mode)", "", BlockCurrentSite, page));
        menu.Items.Add(Item("Sync now (sync folder)", "", () => _ = RunSyncNowAsync()));
        menu.Items.Add(Item("Bookmarks manager…", "", OpenBookmarkManager));
        menu.Items.Add(Item("Save session…", "", SaveSession));
        menu.Items.Add(Item("Sessions…", "", OpenSessionsPanel));
        menu.Items.Add(Item("Command palette…", "Ctrl+Shift+M", () => OpenCommandPalette()));
        menu.Items.Add(Item("Recently closed tabs…", "", OpenRecentlyClosedPanel));
        menu.Items.Add(Item("Reopen closed window", "", ReopenClosedWindow));
        menu.Items.Add(Item("Closed windows list…", "", OpenClosedWindowsPanel));
        menu.Items.Add(Item("Mute / unmute this tab", "", () => ToggleMediaMute(_active), page));
        menu.Items.Add(Item(_settings.NotificationsDoNotDisturb ? "Turn off Do Not Disturb (notifications)" : "Do Not Disturb (pause notifications)", "", ToggleDoNotDisturb));
        menu.Items.Add(Item("Full backup / restore…", "", OpenBackupRestoreDialog));
        menu.Items.Add(Item("Back/forward list…", "", () => _ = ShowHistoryListAsync(), page));
        menu.Items.Add(Item("Look up selected text…", "", () => _ = LookUpSelectionAsync(), page));
        menu.Items.Add(Item("Copied links…", "", OpenCopiedLinks));
        menu.Items.Add(Item("Archived tabs…", "", OpenArchivePanel));
        menu.Items.Add(Item("Storage and cache…", "", OpenCacheTools));
        menu.Items.Add(Item("Site settings…", "", OpenSiteSettings, page));
        menu.Items.Add(Item(_settings.BlockImages ? "Text-only mode: on" : "Text-only mode", "", ToggleTextOnly));
        menu.Items.Add(Item("Kiosk mode (Esc twice to leave)", "", EnterKiosk));
        menu.Items.Add(Item(_sideOpen ? "Close side panel" : "Side panel", "Alt+S", ToggleSidePanel));
        menu.Items.Add(Item(_voice != null ? "Stop voice search" : "Voice search", "Alt+V", () => ToggleVoiceSearch(), true));
        menu.Items.Add(Item(_speech != null ? "Stop reading aloud" : "Read aloud", "", () => { if (_speech != null) StopReadAloud(); else _ = ReadAloudAsync(); }, page || _speech != null));
        menu.Items.Add(Item(ActiveSiteIsMobile ? "Request desktop site" : "Request mobile site", "", ToggleMobileSite, page));
        menu.Items.Add(Item("Find on page…", "Ctrl+F", OpenFindBar, page));
        menu.Items.Add(Item("Zoom in", "Ctrl++", () => HandleShortcut("+", false), page));
        menu.Items.Add(Item("Zoom out", "Ctrl+-", () => HandleShortcut("-", false), page));
        menu.Items.Add(Item("Reset zoom", "Ctrl+0", () => HandleShortcut("0", false), page));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Site info", "", ShowSiteInfo, page));
        menu.Items.Add(Item("Cookies and site data", "", () => _ = ShowCookiesPanelAsync(), page));
        menu.Items.Add(Item("Site permissions", "", () => _ = ShowPermissionsPanelAsync()));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("History", "Ctrl+H", OpenHistoryTab));
        menu.Items.Add(Item("Downloads", "Ctrl+Shift+J", () => HandleShortcut("j", true)));
        menu.Items.Add(Item("Bookmarks", "Ctrl+Shift+O", OpenBookmarksPanel));
        menu.Items.Add(Item("Add to reading list", "", AddToReadingList, page));
        menu.Items.Add(Item("Reading list", "", OpenReadingListPanel));
        menu.Items.Add(Item("Clear browsing data…", "Ctrl+Shift+Del", OpenClearDataDialog));
        menu.Items.Add(Item("Show/hide bookmarks bar", "", ToggleBookmarkBar));
        menu.Items.Add(Item("Task manager", "", OpenTaskManager));
        menu.Items.Add(Item("Import bookmarks file…", "", ImportBookmarksFile));
        menu.Items.Add(Item("Import bookmarks from Firefox", "", ImportFirefoxBookmarks));
        menu.Items.Add(Item("Import bookmarks from Chrome/Edge…", "", ImportChromiumBookmarks));
        menu.Items.Add(Item("Export bookmarks…", "", ExportBookmarks));
        menu.Items.Add(Item("Extensions", "Ctrl+Shift+E", OpenExtensionsWindow));
        AddMoreToolsItems(menu, page);
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Settings", "Ctrl+,", () => _ = TryHandleAddressCommandAsync(">settings")));
        menu.Items.Add(Item("About, privacy and licences", "", OpenAboutWindow));
        return menu;
    }

    /// <summary>Extension point for later versions (developer tools, task manager...).</summary>
    partial void AddMoreTools(ContextMenu menu, bool page);
    private void AddMoreToolsItems(ContextMenu menu, bool page) => AddMoreTools(menu, page);

    private void PrintActive()
    {
        var core = _active?.View.CoreWebView2;
        if (core is null || string.IsNullOrEmpty(_active?.Url)) { ShowToast("Nothing to print in this tab"); return; }
        try
        {
            core.ShowPrintUI(CoreWebView2PrintDialogKind.Browser);   // Chromium print preview (Save as PDF included)
        }
        catch
        {
            try { core.ShowPrintUI(CoreWebView2PrintDialogKind.System); }
            catch { ShowToast("Printing is not available in this WebView2 runtime"); }
        }
    }

    /// <summary>One click: pick a file name, the page is written straight to a PDF (no print preview).</summary>
    private async Task SavePageAsPdfAsync()
    {
        var core = _active?.View.CoreWebView2;
        if (core is null || string.IsNullOrEmpty(_active?.Url)) { ShowToast("Nothing to save in this tab"); return; }

        string title = string.IsNullOrWhiteSpace(_active.Title) ? "page" : _active.Title;
        foreach (char c in System.IO.Path.GetInvalidFileNameChars()) title = title.Replace(c, '_');
        if (title.Length > 80) title = title[..80];

        string? startDir = null;
        try { startDir = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments); } catch { }
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Save page as PDF",
            Filter = "PDF document (*.pdf)|*.pdf",
            DefaultExt = ".pdf",
            FileName = title + ".pdf",
            InitialDirectory = startDir ?? "",
            OverwritePrompt = true,
        };
        if (dlg.ShowDialog(this) != true) return;

        string path = dlg.FileName;
        try
        {
            await core.PrintToPdfAsync(path);   // uses the page's print layout
            ShowToast("Saved as PDF", () =>
            {
                try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true }); }
                catch { }
            }, "Open");
        }
        catch
        {
            ShowToast("Could not save this page as a PDF. Try Print… and choose Save as PDF");
        }
    }

    private async Task SavePageAsAsync()
    {
        var core = _active?.View.CoreWebView2;
        if (core is null || string.IsNullOrEmpty(_active?.Url)) { ShowToast("Nothing to save in this tab"); return; }
        try
        {
            var result = await core.ShowSaveAsUIAsync();   // Chromium's own Save As dialog (complete page / HTML only / MHTML)
            if (result == CoreWebView2SaveAsUIResult.Success) ShowToast("Page saved");
        }
        catch
        {
            ShowToast("Save page is not available in this WebView2 runtime. Update it, or use Print > Save as PDF");
        }
    }
}
