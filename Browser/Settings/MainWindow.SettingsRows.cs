using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace Lemnis;

public partial class MainWindow
{
    private void AddRow(
        string page, string groupId, string groupTitle, string groupGlyph,
        string rowGlyph, string title, string detail,
        FrameworkElement control,
        string? more = null, bool wide = false, bool advanced = false, string extraWords = "")
    {
        DetachParent(control);

        if (control is CheckBox cb)
        {
            cb.Content = null;
            cb.Margin = new Thickness(0);
            cb.VerticalAlignment = VerticalAlignment.Center;
        }
        else if (control is TextBox tb && !wide)
        {
            tb.MinWidth = 175;
            tb.MaxWidth = 225;
            tb.Margin = new Thickness(0);
        }
        else if (control is ComboBox combo && !wide)
        {
            combo.MinWidth = 160;
            combo.MaxWidth = 220;
            combo.Margin = new Thickness(0);
        }
        else
        {
            control.Margin = new Thickness(0);
        }

        var container = new StackPanel { Margin = new Thickness(14, 10, 14, 10) };
        var topRow = new Grid();
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) });
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        if (!wide)
        {
            topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        }

        // 26x26 soft icon tile
        var iconTile = new Border
        {
            Width = 26,
            Height = 26,
            CornerRadius = new CornerRadius(7),
            VerticalAlignment = VerticalAlignment.Center
        };
        iconTile.SetResourceReference(Border.BackgroundProperty, "ControlBrush");
        var g = MakeGlyph(rowGlyph, 12);
        g.Opacity = 0.8;
        g.HorizontalAlignment = HorizontalAlignment.Center;
        g.VerticalAlignment = VerticalAlignment.Center;
        iconTile.Child = g;
        Grid.SetColumn(iconTile, 0);
        topRow.Children.Add(iconTile);

        // Title + optional (i) + detail
        var textCol = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var titleLine = new StackPanel { Orientation = Orientation.Horizontal };
        titleLine.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 13,
            TextWrapping = TextWrapping.Wrap
        });

        TextBlock? moreBlock = null;
        if (!string.IsNullOrWhiteSpace(more))
        {
            var infoBtn = new Button
            {
                Content = "\uE946",
                FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                FontSize = 11,
                Width = 18,
                Height = 18,
                Margin = new Thickness(5, 0, 0, 0),
                Padding = new Thickness(0),
                BorderThickness = new Thickness(0),
                Background = Brushes.Transparent,
                Cursor = Cursors.Hand,
                ToolTip = more,
                VerticalAlignment = VerticalAlignment.Center
            };
            infoBtn.SetResourceReference(Button.ForegroundProperty, "SubtleBrush");
            moreBlock = new TextBlock
            {
                Text = more,
                FontSize = 11.5,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 4, 0, 0),
                Visibility = Visibility.Collapsed
            }.WithSubtle();
            infoBtn.Click += (_, _) =>
            {
                moreBlock.Visibility = moreBlock.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
            };
            titleLine.Children.Add(infoBtn);
        }

        textCol.Children.Add(titleLine);
        if (!string.IsNullOrWhiteSpace(detail))
        {
            textCol.Children.Add(new TextBlock
            {
                Text = detail,
                FontSize = 11.5,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 2, 0, 0)
            }.WithSubtle());
        }
        if (moreBlock != null) textCol.Children.Add(moreBlock);

        Grid.SetColumn(textCol, 2);
        topRow.Children.Add(textCol);

        if (!wide)
        {
            control.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(control, 4);
            topRow.Children.Add(control);
        }

        container.Children.Add(topRow);
        if (wide)
        {
            control.Margin = new Thickness(38, 10, 0, 0);
            container.Children.Add(control);
        }

        string searchText = $"{page} {groupTitle} {title} {detail} {more} {extraWords}".ToLowerInvariant();
        _settingsRows.Add(new SettingsRowEntry(page, groupId, groupTitle, groupGlyph, container, searchText, advanced));
    }

    private void BuildAllSettingsRows(
        FrameworkElement? colorGrid,
        FrameworkElement? wheelCard,
        FrameworkElement? cssEditorBorder,
        FrameworkElement? cssButtonsWrap,
        FrameworkElement? folderInputGrid,
        FrameworkElement? importWrap)
    {
        // 1. GENERAL
        AddRow("General", "browser", "Your browser", "\uE774", "\uE80F",
            "Default start / home URL", "Shown when a tab opens in Home mode",
            DefaultHomeUrlBox, extraWords: "startup home url");
        AddRow("General", "browser", "Your browser", "\uE774", "\uE737",
            "New tab opens", "\"Home\" opens your Home URL in a tab; \"Zen bar\" and \"Dia bar\" open the built-in Lemnis search bar",
            NewTabModeCombo, extraWords: "new tab startup");
        if (importWrap != null)
        {
            var importBox = new StackPanel();
            importBox.Children.Add(importWrap);
            DetachParent(ImportStatusText);
            ImportStatusText.Margin = new Thickness(0, 6, 0, 0);
            importBox.Children.Add(ImportStatusText);
            AddRow("General", "browser", "Your browser", "\uE774", "\uE896",
                "Bring bookmarks over", "Bookmarks from Chrome, Edge, or Arc (top links also become Pins). Passwords, history and Spaces are not imported",
                importBox, more: "Import from Chrome, Edge, or an Arc export. Bookmarks only. Nothing leaves your PC.", wide: true, extraWords: "import chrome edge arc wizard bookmarks");
        }
        var aboutBtn = MakeDialogButton("Open");
        aboutBtn.Click += (_, _) => OpenAboutWindow();
        AddRow("General", "browser", "Your browser", "\uE774", "\uE946",
            "About Lemnis", "Disclaimer, privacy note and third-party licences",
            aboutBtn, extraWords: "about privacy licence license notices disclaimer legal");
        AddDownloadSettingsRows();   // MainWindow.Downloads.cs
        var dlActions = new WrapPanel();
        DetachParent(SettingsExportMdButton);
        DetachParent(SettingsCapturePageButton);
        SettingsExportMdButton.Margin = new Thickness(0, 0, 8, 0);
        dlActions.Children.Add(SettingsExportMdButton);
        dlActions.Children.Add(SettingsCapturePageButton);
        AddRow("General", "downloads", "Downloads", "\uE896", "\uE8A5",
            "Page capture & Markdown", "Save the current page as Markdown or a PNG screenshot",
            dlActions, extraWords: "markdown export screenshot capture");

        // 2. APPEARANCE
        AddRow("Appearance", "theme", "Light and dark", "\uE790", "\uE790",
            "Theme preset", "Search Light, Search Dark, Midnight, Daylight, Forest, Sunset, or Custom",
            ThemePresetCombo, extraWords: "appearance light dark theme");
        AddRow("Appearance", "window", "Window", "\uE737", "\uE771",
            "Tint window with active Space", "Applies the active Space colour to the window frame",
            TintWindowWithSpaceCheck, extraWords: "space colour tint");
        AddRow("Appearance", "window", "Window", "\uE737", "\uEF1F",
            "Glass (translucent Mica backdrop)", "Uses Windows 11 Mica translucency when supported",
            GlassWindowCheck, extraWords: "mica glass translucent");
        var physicsCheck = new CheckBox { IsChecked = _settings.TabPhysics };
        _settingsControlRefreshers.Add(() => physicsCheck.IsChecked = _settings.TabPhysics);
        physicsCheck.Click += (_, _) =>
        {
            _settings.TabPhysics = physicsCheck.IsChecked == true;
            if (!_settings.TabPhysics) ReleaseTabFx();
            QueueSave();
        };
        AddRow("Appearance", "tablook", "Tabs", "\uE8A1", "\uE8D2",
            "Tab bounce and shine", "Tabs lean toward the pointer with a soft springy bounce and a light shine",
            physicsCheck, extraWords: "animation physics hover tilt bounce shine spring");
        AddRow("Appearance", "tablook", "Tabs", "\uE8A1", "\uE8D2",
            "Display favicons as monogram letters", "Shows a clean letter badge instead of site icons",
            UseLetterFaviconsCheck, extraWords: "favicon monogram letter");

        // 3. THEMES
        if (colorGrid != null)
        {
            AddRow("Themes", "themes", "Home background", "\uE91B", "\uE790",
                "Theme colours (Hex)", "Primary, shell / gradient end, and accent colours",
                colorGrid, wide: true, extraWords: "color hex primary secondary accent");
        }
        AddRow("Themes", "themes", "Home background", "\uE91B", "\uE790",
            "Theme gradient", "Tap + to add one to four colours. One tints the window, more blend into a gradient",
            BuildGradientEditor(compact: false), wide: true, extraWords: "gradient colours colors plus add zen dots tint");
        AddRow("Themes", "themes", "Home background", "\uE91B", "\uE790",
            "Use smooth gradient background", "Blends primary and secondary colours across the start page",
            UseGradientCheck, extraWords: "gradient");
        AddRow("Themes", "themes", "Home background", "\uE91B", "\uE790",
            "Background texture", "Choose a texture and adjust its strength across the shell and new-tab page",
            BuildTextureSettingsControl(), wide: true, extraWords: "texture grain paper marble denim stripes material");
        if (wheelCard != null)
        {
            AddRow("Themes", "themes", "Home background", "\uE91B", "\uE790",
                "Colour wheel & gradient angle", "Pick any hue and adjust brightness or gradient angle",
                wheelCard, wide: true, extraWords: "wheel brightness angle");
        }
        var bgPanel = new StackPanel { Orientation = Orientation.Horizontal };
        DetachParent(SettingsChooseBgBtn);
        DetachParent(SettingsClearBgBtn);
        DetachParent(WallpaperInfoText);
        SettingsChooseBgBtn.Margin = new Thickness(0, 0, 8, 0);
        bgPanel.Children.Add(SettingsChooseBgBtn);
        bgPanel.Children.Add(SettingsClearBgBtn);
        var bgWrap = new StackPanel();
        bgWrap.Children.Add(bgPanel);
        WallpaperInfoText.Margin = new Thickness(0, 6, 0, 0);
        bgWrap.Children.Add(WallpaperInfoText);
        AddRow("Themes", "themes", "Home background", "\uE91B", "\uE91B",
            "Startup & new-tab background image", "Custom wallpaper shown behind the start page",
            bgWrap, wide: true, extraWords: "wallpaper image background");

        // 4. TABS
        AddRow("Tabs", "newtabs", "New tabs", "\uE710", "\uE8A7",
            "Open popups in a small window", "Sized popups open cleanly in their own window",
            PopupsInSmallWindowCheck, extraWords: "popup window");
        AddRow("Tabs", "closing", "Closing and switching", "\uE8BB", "\uE737",
            "Tab position", "Show tabs horizontally across the top like Chrome, or vertically in the sidebar",
            SettingCombo(new[] { "Horizontal", "Vertical" },
                () => _settings.VerticalTabs ? "Vertical" : "Horizontal",
                v =>
                {
                    _settings.VerticalTabs = v == "Vertical";
                    ApplyLayoutState(animate: true);
                }),
            extraWords: "tab position horizontal vertical top side chrome");
        var tabLayoutWrap = new WrapPanel();
        DetachParent(TabLayoutButton);
        DetachParent(SidebarSizeButton);
        DetachParent(SplitButton);
        TabLayoutButton.Margin = new Thickness(0, 0, 6, 4);
        SidebarSizeButton.Margin = new Thickness(0, 0, 6, 4);
        SplitButton.Margin = new Thickness(0, 0, 0, 4);
        tabLayoutWrap.Children.Add(TabLayoutButton);
        tabLayoutWrap.Children.Add(SidebarSizeButton);
        tabLayoutWrap.Children.Add(SplitButton);
        AddRow("Tabs", "closing", "Closing and switching", "\uE8BB", "\uE737",
            "Tab bar, sidebar & split view", "Switch between side/top tabs and wide/icon sidebar, or close the split view",
            tabLayoutWrap, wide: true, extraWords: "sidebar layout split view");

        var sleepBox = new StackPanel();
        DetachParent(IdleSleepMinutesSlider);
        DetachParent(IdleSleepMinutesLabel);
        sleepBox.Children.Add(IdleSleepMinutesSlider);
        sleepBox.Children.Add(IdleSleepMinutesLabel);
        AddRow("Tabs", "memory", "Memory", "\uE708", "\uE708",
            "Idle tab sleep delay", "Suspend inactive background tabs to save RAM",
            sleepBox, wide: true, extraWords: "sleep suspend memory ram");

        var discardBox = new StackPanel();
        DetachParent(DiscardMinutesSlider);
        DetachParent(DiscardMinutesLabel);
        discardBox.Children.Add(DiscardMinutesSlider);
        discardBox.Children.Add(DiscardMinutesLabel);
        AddRow("Tabs", "memory", "Memory", "\uE708", "\uE7B8",
            "Unload idle tabs from memory", "Dispose WebView2 after longer inactivity (0 = off)",
            discardBox, wide: true, extraWords: "discard unload memory ram");

        AddRow("Tabs", "memory", "Memory", "\uE708", "\uEC32",
            "Keep current site awake", "Prevent this site from sleeping while idle",
            KeepAwakeButton, extraWords: "keep awake sleep");

        // 5. BROWSING
        AddRow("Browsing", "search", "Searching", "\uE721", "\uE721",
            "Default search engine", "Used when typing queries in the address bar",
            DefaultSearchCombo, extraWords: "search engine ecosia google");
        AddRow("Browsing", "search", "Searching", "\uE721", "\uE774",
            "Custom search URL", "Use {0} for the query, e.g. https://search.brave.com/search?q={0}",
            CustomSearchUrlBox, advanced: true, extraWords: "custom search url");
        AddRow("Browsing", "links", "Links", "\uE71B", "\uE72E",
            "Always try HTTPS first", "Upgrades typed addresses to HTTPS automatically",
            TryHttpsFirstCheck, extraWords: "https security");
        AddRow("Browsing", "links", "Links", "\uE71B", "\uE72E",
            "HTTPS-only mode", "Warn before opening sites that use plain http://",
            HttpsOnlyCheck, extraWords: "https only secure http insecure warning");
        var pageWrap = new WrapPanel();
        DetachParent(PauseButton);
        DetachParent(DarkButton);
        DetachParent(ReaderButton);
        DetachParent(PickButton);
        PauseButton.Margin = new Thickness(0, 0, 6, 4);
        DarkButton.Margin = new Thickness(0, 0, 6, 4);
        ReaderButton.Margin = new Thickness(0, 0, 6, 4);
        PickButton.Margin = new Thickness(0, 0, 0, 4);
        pageWrap.Children.Add(PauseButton);
        pageWrap.Children.Add(DarkButton);
        pageWrap.Children.Add(ReaderButton);
        pageWrap.Children.Add(PickButton);
        AddRow("Browsing", "pages", "Pages", "\uE8A5", "\uE706",
            "Current page tools", "Pause ad blocking, toggle site dark mode, reader view, or hide elements",
            pageWrap, wide: true, extraWords: "reader dark mode hide element pause ads");
        AddRow("Browsing", "video", "Video", "\uE714", "\uE8A7",
            "Auto-float playing video (PiP)", "Floats playing video in picture-in-picture when you switch tabs",
            AutoFloatVideoCheck, extraWords: "pip video float");
        AddRow("Browsing", "css", "Your own style for a site", "\uE943", "\uE774",
            "Site host", "Domain to apply custom CSS to (e.g. wikipedia.org)",
            CssHostBox, extraWords: "css style host");
        if (cssEditorBorder != null && cssButtonsWrap != null)
        {
            var cssBox = new StackPanel();
            cssBox.Children.Add(cssEditorBorder);
            cssBox.Children.Add(cssButtonsWrap);
            AddRow("Browsing", "css", "Your own style for a site", "\uE943", "\uE943",
                "Custom CSS", "Applied automatically whenever you visit that host",
                cssBox, wide: true, extraWords: "css style editor");
        }
        CssSitesList.MaxHeight = 120;
        AddRow("Browsing", "css", "Your own style for a site", "\uE943", "\uE8FD",
            "Sites with custom CSS", "Click a site to edit or remove its stylesheet",
            CssSitesList, wide: true, extraWords: "css sites list");

        // 6. SPACES & PINS
        AddRow("Spaces & Pins", "spaces", "Spaces and profiles", "\uE81E", "\uE77B",
            "Isolate browsing profile per Space", "Separate cookies and storage per Space (uses more RAM; restart to apply)",
            IsolateSpacesCheck, more: "Shared profile keeps RAM lowest. Per-Space isolation separates logins and cookies.", extraWords: "space profile isolate");
        if (folderInputGrid != null)
        {
            AddRow("Spaces & Pins", "pins", "Pin folders & Infinite Folders", "\uE718", "\uE8B7",
                "Add folder or feed", "Name + feed address (RSS/Atom or a site address) makes an Infinite Folder that keeps filling itself. Type >infinite to read it",
                folderInputGrid, wide: true, extraWords: "pin folder rss atom feed infinite live");
        }
        FoldersList.MaxHeight = 120;
        AddRow("Spaces & Pins", "pins", "Pin folders & Infinite Folders", "\uE718", "\uE8F4",
            "Folders", "Double-click an Infinite Folder to read it. Select one and press Open, Refresh or Remove",
            FoldersList, wide: true, extraWords: "folders pins infinite live feeds");

        // 7. PASSWORDS (optional password-manager extension only; Lemnis never stores passwords)
        var keeperBtn = MakeDialogButton("Choose…");
        keeperBtn.Click += (_, _) => OpenSetupWizard(0, keeperOnly: true);
        AddRow("Passwords", "passwords", "Password manager", "\uE8D7", "\uE8D7",
            "Password manager extension", "Pick an extension (Bitwarden, Proton Pass, 1Password) to save and fill passwords — Lemnis does not store them itself",
            keeperBtn, extraWords: "password manager bitwarden proton 1password extension logins");
        AddRow("Passwords", "forms", "Filling in forms", "\uE961", "\uE8AC",
            "Autofill form details", "Lets the web engine suggest details you typed before",
            GeneralAutofillCheck, extraWords: "autofill forms");

        // 8. PRIVACY
        AddRow("Privacy", "blocking", "Blocking", "\uEA18", "\uEA18",
            "Prevent cross-site tracking", "Engine-level tracking protection. Ad blocking is separate (shield button or Ctrl+Shift+L)",
            PreventCrossSiteTrackingCheck, extraWords: "tracker privacy tracking protection cross site");
        AddRow("Privacy", "clear", "Clear", "\uE74D", "\uE74D",
            "Clear browsing history", "Removes your local visit history",
            ClearHistoryBtn, extraWords: "clear history privacy");
        var clearDataBtn = MakeDialogButton("Choose…");
        clearDataBtn.Click += (_, _) => OpenClearDataDialog();
        AddRow("Privacy", "clear", "Clear", "\uE74D", "\uE74D",
            "Clear browsing data", "History, cookies, cache and more, for a time range",
            clearDataBtn, extraWords: "clear cookies cache data privacy");
        var permsBtn = MakeDialogButton("Manage…");
        permsBtn.Click += async (_, _) => await ShowPermissionsPanelAsync();
        AddRow("Privacy", "permissions", "Site permissions", "\uE8D7", "\uE8D7",
            "Site permissions", "Camera, microphone, location and notifications you allowed or blocked",
            permsBtn, extraWords: "permissions camera microphone location notifications site");

        // 9. HISTORY
        AddRow("History", "history", "History & downloads", "\uE81C", "\uE7A7",
            "Reopen closed tab", "Restores the most recently closed tab (Ctrl+Shift+T)",
            ReopenClosedTabBtn, extraWords: "reopen closed tab");
        HistoryList.MaxHeight = 160;
        AddRow("History", "history", "History & downloads", "\uE81C", "\uE81C",
            "Recent history", "Double-click any visit to open it",
            HistoryList, wide: true, extraWords: "history recent visits");
        var historyExclusionsBox = new TextBox
        {
            Text = _settings.HistoryExcludedUrls,
            AcceptsReturn = true,
            MinHeight = 84,
            MaxHeight = 120,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        _settingsControlRefreshers.Add(() => historyExclusionsBox.Text = _settings.HistoryExcludedUrls);
        historyExclusionsBox.LostFocus += (_, _) =>
        {
            var urls = new List<string>();
            foreach (string line in historyExclusionsBox.Text.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None)
                         .Select(x => x.Trim()).Where(x => x.Length > 0))
            {
                string? normalized = NormalizeHistoryRule(line);
                if (normalized is null)
                {
                    ShowToast("Each line must be a full http:// or https:// URL, or a domain like example.com.");
                    return;
                }
                if (!urls.Contains(normalized, StringComparer.Ordinal)) urls.Add(normalized);
            }
            _settings.HistoryExcludedUrls = string.Join(Environment.NewLine, urls);
            historyExclusionsBox.Text = _settings.HistoryExcludedUrls;
            QueueSave();
        };
        AddRow("History", "history", "History & downloads", "\uE81C", "\uE81C",
            "URLs or domains to exclude from history", "One HTTP(S) URL or domain (e.g. example.com, covers subdomains) per line. New visits are excluded; fragments are ignored.",
            historyExclusionsBox, wide: true, extraWords: "exclude private omit ignore urls websites history tracking");
        DownloadsList.MaxHeight = 120;
        AddRow("History", "history", "History & downloads", "\uE81C", "\uE896",
            "Downloads", "Files downloaded in this profile",
            DownloadsList, wide: true, extraWords: "downloads files");

        // 10. EXTENSIONS
        var extBtn = MakeDialogButton("Manage extensions");
        extBtn.Click += (_, _) => OpenExtensionsWindow();
        AddRow("Extensions", "extensions", "Installed", "\uEA86", "\uEA86",
            "Chrome Web Store & Edge Add-ons", "Install, enable, or remove MV3 extensions",
            extBtn, extraWords: "extensions chrome web store edge addons ublock");

        // 11. KEYBOARD & MOUSE
        AddRow("Keyboard & Mouse", "mouse", "Mouse and trackpad", "\uE962", "\uE962",
            "Swipe between Spaces", "Use horizontal swipe or Shift+wheel to switch Spaces",
            HoldSwipeForHistoryCheck, extraWords: "swipe trackpad mouse spaces");
        AddRow("Keyboard & Mouse", "mouse", "Mouse and trackpad", "\uE962", "\uE962",
            "Swipe back and forward", "Swipe left or right on a page with two fingers (or touch) to go back or forward",
            SwipeNavigationCheck, extraWords: "swipe trackpad back forward history navigate gesture");
        AddRow("Tabs", "newtabs", "New tabs", "\uE710", "\uE7E8",
            "Continue where I left off", "Off: every start opens one new tab. On: reopen last session's tabs (they load when you open them)",
            ContinueCheck, extraWords: "startup restore session reopen tabs previous launch");
        AddRow("Keyboard & Mouse", "mouse", "Typing", "\uE962", "\uE962",
            "Check spelling", "Underline misspelled words in text boxes (Windows spell checker). Restart to apply",
            SpellCheckCheck, extraWords: "spell check spelling typo underline dictionary autocorrect");
        AddMoreSettingsRows();   // Settings rows are registered in MainWindow.MoreSettings.cs.
        var shortcutsGrid = new TextBlock
        {
            FontSize = 12,
            LineHeight = 22,
            Text = "Ctrl+L  Focus address bar          Ctrl+K / Ctrl+Shift+A  Tab search\n"
                 + "Ctrl+T  New tab                    Ctrl+W  Close tab\n"
                 + "Ctrl+Shift+T  Reopen closed tab    Ctrl+S  Toggle sidebar\n"
                 + "Ctrl+D  Pin / unpin tab            Ctrl+F  Find in page\n"
                 + "Ctrl+Y  History                    Ctrl+Shift+E  Extensions\n"
                 + "Ctrl+Shift+C  Copy address         Ctrl+Shift+R  Reading mode\n"
                 + "Ctrl+Shift+H  Hide element         Alt+Click  Peek at a link\n"
                 + "Ctrl+N  New window (drag a tab out of the window too)"
        };
        AddRow("Keyboard & Mouse", "shortcuts", "Shortcuts", "\uE765", "\uE765",
            "Keyboard shortcuts", "Built-in shortcuts for navigation, tabs, and tools",
            shortcutsGrid, wide: true, extraWords: "shortcuts keyboard hotkeys");

        // 12. CARD (membership card, MainWindow.Card.cs)
        AddCardSettingsRows();

        // 13. ABOUT
        var ver = typeof(MainWindow).Assembly.GetName().Version?.ToString(3) ?? "0.12.0";
        var diagBtn = MakeDialogButton("Check DRM, passkeys and memory");
        diagBtn.Click += async (_, _) => await RunDiagnosticsAsync();
        AddRow("About", "about", "About Lemnis", "\uE946", "\uE946",
            $"Lemnis {ver}", "Windows WPF + WebView2",
            diagBtn, extraWords: "about version diagnostics drm passkeys ram");
        AddDefaultBrowserSettingsRow();
        var autoUpdCheck = new CheckBox { IsChecked = _settings.AutoUpdate };
        _settingsControlRefreshers.Add(() => autoUpdCheck.IsChecked = _settings.AutoUpdate);
        autoUpdCheck.Checked += (_, _) => { _settings.AutoUpdate = true; QueueSave(); };
        autoUpdCheck.Unchecked += (_, _) => { _settings.AutoUpdate = false; QueueSave(); };
        AddRow("About", "updates", "Updates", "\uE777", "\uE895",
            "Check for updates automatically", "Looks for a newer version each time Lemnis opens and installs it when you close the app. Never restarts on its own",
            autoUpdCheck, extraWords: "update updates version signed");
        var feedBox = new TextBox { Text = _settings.UpdateFeedUrl };
        _settingsControlRefreshers.Add(() => feedBox.Text = _settings.UpdateFeedUrl);
        feedBox.LostFocus += (_, _) => { _settings.UpdateFeedUrl = feedBox.Text.Trim(); QueueSave(); };
        AddRow("About", "updates", "Updates", "\uE777", "\uE774",
            "Update feed address", "Optional HTTPS manifest override; leave empty to use Lemnis' built-in update feed",
            feedBox, advanced: true, extraWords: "update feed url");
        var updNowBtn = MakeDialogButton("Check for updates now");
        updNowBtn.Click += async (_, _) =>
        {
            updNowBtn.IsEnabled = false;
            updNowBtn.Content = "Checking...";
            try { await CheckForUpdateAsync(quiet: false); }
            finally
            {
                updNowBtn.Content = "Check for updates now";
                updNowBtn.IsEnabled = true;
            }
        };
        AddRow("About", "updates", "Updates", "\uE777", "\uE72C",
            "Check now", "Looks for a newer version right away",
            updNowBtn, extraWords: "update check now");
        AddRow("About", "developer", "Developer", "\uEC7A", "\uE777",
            "Reset all settings to defaults", "Restores default preferences",
            SettingsResetDefaultsButton, advanced: true, extraWords: "reset defaults");
    }

    private static FrameworkElement? DetachAndReturn(FrameworkElement? element)
    {
        if (element != null) DetachParent(element);
        return element;
    }

    private static DependencyObject? DetachParent(UIElement element)
    {
        var parent = LogicalTreeHelper.GetParent(element) ?? VisualTreeHelper.GetParent(element);
        if (parent is Panel p) p.Children.Remove(element);
        else if (parent is Decorator d) d.Child = null;
        else if (parent is ContentControl c) c.Content = null;
        return parent;
    }

    private static TextBlock MakeGlyph(string glyph, double size) => new()
    {
        Text = glyph,
        FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
        FontSize = size
    };

}

internal static class TextBlockSearchExtensions
{
    public static TextBlock WithSubtle(this TextBlock tb)
    {
        tb.SetResourceReference(TextBlock.ForegroundProperty, "SubtleBrush");
        return tb;
    }
}
